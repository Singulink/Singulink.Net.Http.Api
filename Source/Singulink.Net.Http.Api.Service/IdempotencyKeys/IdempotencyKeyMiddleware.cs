using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Passes a write request with an <c>Idempotency-Key</c> header to its endpoint once for its requester and key, and answers the later requests with the same
/// requester and key with the first one's response.
/// </summary>
/// <remarks>
/// <para>
/// The first request claims the requester's key in the <see cref="IShortLivedStore"/> of <see cref="ShortLivedStoreKeys.IdempotencyKeys"/> with
/// <see cref="IShortLivedStore.TryAddAsync"/>, runs, and replaces the claim with its response, or removes it if the response is not one to remember. A
/// repeat that finds the claim checks the store every 100 milliseconds until it finds the response, finds nothing and claims the key itself, or stops
/// waiting.
/// </para>
/// <para>
/// The middleware sits after CORS, so that the responses it gives carry the CORS headers, and so after the app's exception middleware. It runs the rest
/// of the pipeline of a request it protects through an <see cref="ApiExceptionMiddleware"/> of its own, so that the API errors of the endpoint are
/// responses it can remember.
/// </para>
/// </remarks>
internal sealed partial class IdempotencyKeyMiddleware
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan InProgressRetryAfter = TimeSpan.FromSeconds(1);

    private static readonly string[] ReplayedHeaders = [
        HeaderNames.ContentType,
        HeaderNames.ContentEncoding,
        HeaderNames.ContentLanguage,
        HeaderNames.ContentDisposition,
        HeaderNames.Location,
        HeaderNames.ETag,
        HeaderNames.LastModified,
    ];

    // The key in HttpContext.Items under which the endpoint of a protected request records that it failed.
    private static readonly object EndpointFailedKey = new();

    private readonly RequestDelegate _next;
    private readonly RequestDelegate _protectedNext;
    private readonly IdempotencyKeyOptions _options;
    private readonly Func<HttpContext, ValueTask<string?>> _resolveRequester;
    private readonly IShortLivedStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly HttpApiMetrics? _metrics;

    private long _nextWarningTicks;
    private long _nextReleaseWarningTicks;
    private int _hasWarnedOfNoEndpoint;

    public IdempotencyKeyMiddleware(RequestDelegate next, IServiceProvider services)
    {
        _next = next;
        _protectedNext = new ApiExceptionMiddleware(context => RunEndpointAsync(context, next)).InvokeAsync;

        _options = services.GetRequiredService<IOptions<IdempotencyKeyOptions>>().Value;
        _options.Freeze();

        if (_options.RequesterResolver is { } resolver)
        {
            _resolveRequester = resolver;
        }
        else
        {
            var session = services.GetRequiredService<IdempotencyKeySession>();
            session.EnsureSessionHandling(services);
            _resolveRequester = session.GetUserIdAsync;
        }

        _store = services.GetRequiredKeyedService<IShortLivedStore>(ShortLivedStoreKeys.IdempotencyKeys);
        _timeProvider = services.GetRequiredService<TimeProvider>();
        _logger = services.GetRequiredService<ILogger<IdempotencyKeyMiddleware>>();
        _metrics = HttpApiMetrics.Get(services);
    }

    public Task InvokeAsync(HttpContext context)
    {
        if (!IsWrite(context.Request.Method) || !context.Request.Headers.TryGetValue(IdempotencyKeyHeader.Name, out var values))
            return _next(context);

        if (context.GetEndpoint() is not { } endpoint)
        {
            if (Interlocked.Exchange(ref _hasWarnedOfNoEndpoint, 1) is 0)
                LogNoEndpoint();

            return _next(context);
        }

        // Endpoints that answer with a stream of records have the attribute too (see StreamingResponseEndpointDataSource).
        if (endpoint.Metadata.GetMetadata<DisableIdempotencyKeysAttribute>() is not null)
            return _next(context);

        return InvokeWithKeyAsync(context, values);
    }

    private static bool IsWrite(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    // Runs the endpoint of a protected request inside the middleware's ApiExceptionMiddleware, and records that it failed: a failure that the exception
    // middleware resolves to an API error while the client is gone ends the request without a response, which is not one to remember.
    private static async Task RunEndpointAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch
        {
            context.Items[EndpointFailedKey] = true;
            throw;
        }
    }

    // Whether the endpoint ended without finishing its response because the client is gone: it failed, and the exception middleware wrote no API error for
    // the failure, or it left an empty error response (a body that is too large, a content type it doesn't accept) that the exception middleware didn't
    // fill in. Read before the response is completed, which starts it.
    private static bool IsUnfinished(HttpContext context) =>
        context.RequestAborted.IsCancellationRequested &&
        (context.Items.ContainsKey(EndpointFailedKey) || BadRequestMapping.FromEmptyResponse(context) is not null);

    // Responses about the request are remembered. Responses about the caller's or the server's situation at the time are not, so that a repeat isn't stuck
    // with them: authentication (401, 407), access (403), timing (408, 425, 429), preconditions such as the user ID precondition (412, 428), misdirection
    // (421), header size (431) and server errors.
    private static bool IsRemembered(int status) =>
        status is >= 200 and < 500 and not (401 or 403 or 407 or 408 or 412 or 421 or 425 or 428 or 429 or 431);

    private static async Task<string> GetFingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{request.Method}\n{request.PathBase}{request.Path}\n{request.QueryString}\n"));

        byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);

        try
        {
            int read;

            while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
                hash.AppendData(buffer, 0, read);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        request.Body.Position = 0;
        return Convert.ToBase64String(hash.GetHashAndReset());
    }

    // The key is the last line: it has no line break.
    private static string GetStoreKey(string requester, string key) => ShortLivedKeys.IdempotencyKey + ShortLivedId.Hash($"{requester}\n{key}");

    private static string Serialize(IdempotencyKeyEntry entry) => JsonSerializer.Serialize(entry, IdempotencyKeyJsonContext.Default.IdempotencyKeyEntry);

    private static IdempotencyKeyEntry? Deserialize(string? value) =>
        value is null ? null : JsonSerializer.Deserialize(value, IdempotencyKeyJsonContext.Default.IdempotencyKeyEntry);

    // The Content-Encoding is the one of the kept bytes, without the encoding of a response compression that comes before this middleware.
    private static Dictionary<string, string[]> GetReplayedHeaders(HttpResponse response, StringValues contentEncoding)
    {
        Dictionary<string, string[]> headers = [];

        foreach (string name in ReplayedHeaders)
        {
            var values = name == HeaderNames.ContentEncoding ? contentEncoding : response.Headers[name];

            if (values.Count > 0)
                headers[name] = values.ToArray()!;
        }

        return headers;
    }

    private async Task InvokeWithKeyAsync(HttpContext context, StringValues values)
    {
        if (values.Count is not 1 || !IdempotencyKeyHeader.TryParse(values.ToString(), out string? key))
        {
            await context.Response.WriteApiErrorAsync(new BadRequestApiException(
                $"The '{IdempotencyKeyHeader.Name}' header must be a single idempotency key of 1 to {IdempotencyKeyHeader.MaxKeyLength} printable ASCII " +
                "characters, in double quotes.") { ErrorCode = ApiErrorCodes.IdempotencyKeyInvalid });

            return;
        }

        string? requester;

        try
        {
            requester = await _resolveRequester(context);
        }
        catch (ApiException)
        {
            // The endpoint reports it, such as a session whose origin is blocked.
            await _next(context);
            return;
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            ReportUnprotected(ex);
            await _next(context);
            return;
        }

        if (string.IsNullOrEmpty(requester))
        {
            await _next(context);
            return;
        }

        // A body that can't be read fails here as it would in the endpoint, through the app's exception middleware.
        context.Request.EnableBuffering();
        string fingerprint = await GetFingerprintAsync(context.Request, context.RequestAborted);

        string storeKey = GetStoreKey(requester, key);
        string run = Guid.NewGuid().ToString("N");
        string claim = Serialize(new() { State = IdempotencyKeyEntryState.Running, Fingerprint = fingerprint, Run = run });
        long startTimestamp = _timeProvider.GetTimestamp();
        bool hasWaited = false;

        while (true)
        {
            IdempotencyKeyEntry? entry;

            try
            {
                // The request claims the key at once. Once it waits, it reads first and claims only a key that is free: one store call per poll rather
                // than a failing claim and a read.
                entry = hasWaited ? Deserialize(await _store.GetAsync(storeKey, context.RequestAborted)) : null;

                if (entry is null)
                {
                    if (await _store.TryAddAsync(storeKey, claim, _options.Lifetime, context.RequestAborted))
                        break;

                    entry = Deserialize(await _store.GetAsync(storeKey, context.RequestAborted));
                }
            }
            catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
            {
                ReportUnprotected(ex);
                await _next(context);
                return;
            }

            // Removed or expired since the claim failed: claim it again.
            if (entry is null)
                continue;

            if (entry.Fingerprint != fingerprint)
            {
                await RejectAsync(context, "mismatch", new ValidationApiException(
                    "The idempotency key of the request was used for another request: one with another method, path, query or body.") {
                    ErrorCode = ApiErrorCodes.IdempotencyKeyMismatch,
                });

                return;
            }

            if (entry.State is IdempotencyKeyEntryState.Response)
            {
                await ReplayAsync(context, entry);
                return;
            }

            if (entry.State is IdempotencyKeyEntryState.TooLarge)
            {
                await RejectAsync(context, "response_too_large", new ConflictApiException(
                    "The first request with the request's idempotency key finished, but its response was too large to be kept, so it can't be given again.") {
                    ErrorCode = ApiErrorCodes.IdempotencyKeyResponseTooLarge,
                });

                return;
            }

            if (_timeProvider.GetElapsedTime(startTimestamp) >= _options.WaitTimeout)
            {
                await RejectAsync(context, "in_progress", new ConflictApiException(
                    "The first request with the request's idempotency key is still running.") {
                    ErrorCode = ApiErrorCodes.IdempotencyKeyInProgress,
                    RetryAfter = InProgressRetryAfter,
                });

                return;
            }

            if (!hasWaited)
            {
                hasWaited = true;
                _metrics?.IdempotencyWaited();
            }

            await Task.Delay(PollInterval, _timeProvider, context.RequestAborted);
        }

        await RunAsync(context, storeKey, run, fingerprint);
    }

    private async Task RunAsync(HttpContext context, string storeKey, string run, string fingerprint)
    {
        var bodyFeature = context.Features.GetRequiredFeature<IHttpResponseBodyFeature>();
        var capture = new IdempotencyKeyCaptureStream(bodyFeature.Stream, _options.MaxResponseSize, context.Response.Headers, context.RequestAborted);
        var captureFeature = new StreamResponseBodyFeature(capture, bodyFeature);
        context.Features.Set<IHttpResponseBodyFeature>(captureFeature);
        bool isUnfinished;

        try
        {
            await _protectedNext(context);
            isUnfinished = IsUnfinished(context);
            await captureFeature.CompleteAsync();
        }
        catch
        {
            await ReleaseAsync(storeKey, run);
            throw;
        }
        finally
        {
            context.Features.Set(bodyFeature);
        }

        var response = context.Response;
        int status = response.StatusCode;

        // A response that the endpoint didn't finish is not one to give again, such as a file whose copy stopped when the client went away. A sign-in's or
        // sign-out's response is not remembered: its session cookie must not be kept or given again.
        if (isUnfinished ||
            (response.ContentLength is { } contentLength && contentLength != capture.WrittenLength) ||
            !IsRemembered(status) ||
            response.Headers.ContainsKey(SessionHeaders.Change))
        {
            await ReleaseAsync(storeKey, run);
            return;
        }

        var remembered = capture.IsOverLimit
            ? new IdempotencyKeyEntry { State = IdempotencyKeyEntryState.TooLarge, Fingerprint = fingerprint, Status = status }
            : new IdempotencyKeyEntry {
                State = IdempotencyKeyEntryState.Response,
                Fingerprint = fingerprint,
                Status = status,
                Headers = GetReplayedHeaders(response, capture.ContentEncoding),
                Body = capture.GetCopy(),
            };

        try
        {
            await _store.SetAsync(storeKey, Serialize(remembered), _options.Lifetime, CancellationToken.None);
        }
        catch (Exception ex)
        {
            ReportUnprotected(ex);
            await ReleaseAsync(storeKey, run);
        }
    }

    private async Task ReplayAsync(HttpContext context, IdempotencyKeyEntry entry)
    {
        var response = context.Response;
        response.StatusCode = entry.Status;

        if (entry.Headers is { } headers)
        {
            foreach (var (name, values) in headers)
                response.Headers[name] = values;
        }

        _metrics?.IdempotencyReplayed();

        if (entry.Body is { Length: > 0 } body)
        {
            response.ContentLength = body.Length;
            await response.Body.WriteAsync(body, context.RequestAborted);
        }
    }

    private async Task RejectAsync(HttpContext context, string reason, ApiException exception)
    {
        _metrics?.IdempotencyRejected(reason);
        await context.Response.WriteApiErrorAsync(exception);
    }

    // Removes the claim if it is still this run's, so that a request with the key that waits for it runs. A claim that the store evicted and another
    // request took in the meantime is that request's. The read and the removal are two operations, since the store has no removal that compares the
    // value: a claim that expires or is evicted and is taken by another request between them is removed all the same, and requests with the key then run
    // alongside that request.
    private async Task ReleaseAsync(string storeKey, string run)
    {
        try
        {
            if (Deserialize(await _store.GetAsync(storeKey, CancellationToken.None)) is { State: IdempotencyKeyEntryState.Running } entry && entry.Run == run)
                await _store.RemoveAsync(storeKey, CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (IsWarningDue(ref _nextReleaseWarningTicks))
                LogReleaseFailed(ex, _options.Lifetime);
        }
    }

    private void ReportUnprotected(Exception exception)
    {
        _metrics?.IdempotencyUnprotected();

        if (IsWarningDue(ref _nextWarningTicks))
            LogUnprotected(exception);
    }

    // Whether a warning that is logged at most once a minute is due, and if so, when the next one is.
    private bool IsWarningDue(ref long nextWarningTicks)
    {
        long nowTicks = _timeProvider.GetUtcNow().UtcTicks;
        long nextTicks = Volatile.Read(ref nextWarningTicks);

        return nowTicks >= nextTicks && Interlocked.CompareExchange(ref nextWarningTicks, nowTicks + TimeSpan.TicksPerMinute, nextTicks) == nextTicks;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A request with an idempotency key reached its endpoint without the key's protection, or its response was not remembered, because the " +
            "short-lived store of idempotency keys or the requester resolver failed, so the endpoint can run again for a request with the same key. This is " +
            "logged at most once a minute.")]
    private partial void LogUnprotected(Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The claim of a request's idempotency key could not be released because the short-lived store of idempotency keys failed. If the store " +
            "still holds the claim, requests with the same key wait for it and fail with idempotency-key-in-progress until it expires, within {Lifetime}. " +
            "This is logged at most once a minute.")]
    private partial void LogReleaseFailed(Exception exception, TimeSpan lifetime);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A write request with an idempotency key had no endpoint when it reached UseIdempotencyKeys(). Either it matches no endpoint, or " +
            "UseIdempotencyKeys() comes before UseRouting(), which leaves every request without the key's protection: call it after UseRouting(). " +
            "This is logged once.")]
    private partial void LogNoEndpoint();
}
