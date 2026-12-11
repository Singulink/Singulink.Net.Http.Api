using System.IO.Compression;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Singulink.Net.Http.Api.Client;
using Singulink.Net.Http.Api.Service.Uploads;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Write requests with an idempotency key: the first runs, and the requests with the same requester and key after it get its response.
/// </summary>
[PrefixTestClass]
public sealed class IdempotencyKeyTests
{
    private const string KeyHeader = "Idempotency-Key";
    private const string CallerHeader = UploadTestHost.CallerHeader;

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken CancellationToken => TestContext.CancellationToken;

    [TestMethod]
    public async Task Repeat_AfterTheResponse_GetsTheResponse_WithoutRunningTheEndpoint()
    {
        int runs = 0;

        await using var host = await StartAsync(app => app.MapPost("/notes", (SavedNote note) => {
            int id = Interlocked.Increment(ref runs);
            return Results.Created($"/notes/{id}", note with { Id = id });
        }));

        using var first = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        runs.ShouldBe(1);
        copy.StatusCode.ShouldBe(HttpStatusCode.Created);
        copy.Headers.Location.ShouldBe(first.Headers.Location);
        copy.Content.Headers.ContentType.ShouldBe(first.Content.Headers.ContentType);
        (await copy.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));

        // Another requester's key, another key, and no key run.
        using var otherRequester = await SendAsync(host, "/notes", "k1", "bob", new SavedNote(0, "Hello"));
        using var otherKey = await SendAsync(host, "/notes", "k2", "ann", new SavedNote(0, "Hello"));
        using var noKey = await SendAsync(host, "/notes", null, "ann", new SavedNote(0, "Hello"));

        runs.ShouldBe(4);
    }

    [TestMethod]
    public async Task Repeat_WhileTheFirstRuns_WaitsForItsResponse()
    {
        int runs = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = await StartAsync(app => app.MapPost("/notes", async (SavedNote note) => {
            int id = Interlocked.Increment(ref runs);
            entered.TrySetResult();
            await release.Task;
            return note with { Id = id };
        }));

        var first = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        var copy = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await Task.Delay(300, CancellationToken);
        copy.IsCompleted.ShouldBeFalse();

        release.SetResult();

        using var firstResponse = await first;
        using var copyResponse = await copy;

        runs.ShouldBe(1);
        (await copyResponse.Content.ReadFromJsonAsync<SavedNote>(CancellationToken)).ShouldBe(new SavedNote(1, "Hello"));
    }

    [TestMethod]
    public async Task RepeatsSentAtTheSameTime_RunTheEndpointOnce_AndAllGetItsResponse()
    {
        int runs = 0;

        await using var host = await StartAsync(app => app.MapPost("/notes", async (SavedNote note) => {
            int id = Interlocked.Increment(ref runs);
            await Task.Delay(100);
            return note with { Id = id };
        }));

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"))));

        try
        {
            runs.ShouldBe(1);

            foreach (var response in responses)
                (await response.Content.ReadFromJsonAsync<SavedNote>(CancellationToken)).ShouldBe(new SavedNote(1, "Hello"));
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }

    [TestMethod]
    public async Task Repeat_ThatWaitsWhileTheFirstFails_Runs()
    {
        int runs = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var copyWaits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The first request claims the key without a read, so the first read is the copy's, which finds the claim and waits.
        var store = new InterceptingShortLivedStore(new SharedShortLivedStore(TimeProvider.System)) {
            After = (operation, _) => {
                if (operation is "Get")
                    copyWaits.TrySetResult();
            },
        };

        await using var host = await StartAsync(
            app => app.MapPost("/notes", async (SavedNote note) => {
                int id = Interlocked.Increment(ref runs);

                if (id is 1)
                {
                    entered.TrySetResult();
                    await release.Task;
                    throw new ServiceUnavailableApiException("Failed.");
                }

                return note with { Id = id };
            }),
            configureServices: services => services.AddKeyedSingleton<IShortLivedStore>(ShortLivedStoreKeys.IdempotencyKeys, store));

        var first = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        var copy = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await copyWaits.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        copy.IsCompleted.ShouldBeFalse();

        release.SetResult();

        using var firstResponse = await first;
        using var copyResponse = await copy.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        firstResponse.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await copyResponse.Content.ReadFromJsonAsync<SavedNote>(CancellationToken)).ShouldBe(new SavedNote(2, "Hello"));
        runs.ShouldBe(2);
    }

    [TestMethod]
    public async Task Repeat_ThatWaitsLongerThanTheWaitTimeout_FailsAsInProgress()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = await StartAsync(
            app => app.MapPost("/notes", async (SavedNote note) => {
                entered.TrySetResult();
                await release.Task;
                return note;
            }),
            options => options.WaitTimeout = TimeSpan.FromMilliseconds(300));

        var first = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        await UploadTestHost.ShouldBeErrorAsync(copy, HttpStatusCode.Conflict, ApiErrorCodes.IdempotencyKeyInProgress);
        copy.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(1));

        release.SetResult();
        using var firstResponse = await first;
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [TestMethod]
    [DataRow(0, DisplayName = "Unexpected exception")]
    [DataRow(401)]
    [DataRow(403)]
    [DataRow(412)]
    [DataRow(429)]
    [DataRow(500)]
    [DataRow(503)]
    public async Task FirstThatFails_IsNotRemembered_SoARepeatRuns(int status)
    {
        int runs = 0;

        await using var host = await StartAsync(app => app.MapPost("/notes", (SavedNote note) => {
            if (Interlocked.Increment(ref runs) is 1)
                throw status is 0 ? new InvalidOperationException("Failed.") : new ApiException((HttpStatusCode)status, "Failed.");

            return note;
        }));

        using var first = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        first.StatusCode.ShouldBe(status is 0 ? HttpStatusCode.InternalServerError : (HttpStatusCode)status);
        copy.StatusCode.ShouldBe(HttpStatusCode.OK);
        runs.ShouldBe(2);
    }

    [TestMethod]
    [DataRow(400)]
    [DataRow(404)]
    [DataRow(409)]
    [DataRow(422)]
    public async Task FirstThatFailsWithAResponseAboutTheRequest_IsRemembered(int status)
    {
        int runs = 0;

        await using var host = await StartAsync(app => app.MapPost("/notes", (SavedNote note) => {
            Interlocked.Increment(ref runs);
            throw new ApiException((HttpStatusCode)status, "Not this note.") { ErrorCode = "note-refused" };
        }));

        using var first = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        await UploadTestHost.ShouldBeErrorAsync(copy, (HttpStatusCode)status, "note-refused");
        runs.ShouldBe(1);
    }

    [TestMethod]
    public async Task SameKey_WithAnotherBodyOrPath_IsRefusedAsAMismatch()
    {
        int runs = 0;

        await using var host = await StartAsync(app => {
            app.MapPost("/notes", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs) });
            app.MapPost("/drafts", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs) });
        });

        using var first = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        using var otherBody = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Bye"));
        using var otherPath = await SendAsync(host, "/drafts", "k1", "ann", new SavedNote(0, "Hello"));
        using var otherQuery = await SendAsync(host, "/notes?draft=true", "k1", "ann", new SavedNote(0, "Hello"));

        await UploadTestHost.ShouldBeErrorAsync(otherBody, HttpStatusCode.UnprocessableContent, ApiErrorCodes.IdempotencyKeyMismatch);
        await UploadTestHost.ShouldBeErrorAsync(otherPath, HttpStatusCode.UnprocessableContent, ApiErrorCodes.IdempotencyKeyMismatch);
        await UploadTestHost.ShouldBeErrorAsync(otherQuery, HttpStatusCode.UnprocessableContent, ApiErrorCodes.IdempotencyKeyMismatch);
        runs.ShouldBe(1);
    }

    [TestMethod]
    [DataRow("\"\"")]
    [DataRow("\"unterminated")]
    [DataRow("\"bad\\escape\"")]
    [DataRow("two words")]
    [DataRow("\"" + "x" + "\"" + "x")]
    public async Task InvalidKey_IsRefused(string value)
    {
        await using var host = await StartAsync(app => app.MapPost("/notes", (SavedNote note) => note));

        using var response = await SendAsync(host, "/notes", value, "ann", new SavedNote(0, "Hello"));

        await UploadTestHost.ShouldBeErrorAsync(response, HttpStatusCode.BadRequest, ApiErrorCodes.IdempotencyKeyInvalid);
    }

    [TestMethod]
    public async Task KeysOfEveryValidForm_AreTold_ApartAndMatchedAgain()
    {
        int runs = 0;
        await using var host = await StartAsync(app => app.MapPost("/notes", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs) }));
        string longest = "\"" + new string('k', 255) + "\"";

        foreach (string key in new[] { "plain-token", "\"quoted key\"", "\"with \\\"quote\\\" and \\\\\"", longest, "\"plain-token\"" })
        {
            using var response = await SendAsync(host, "/notes", key, "ann", new SavedNote(0, "Hello"));
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // The quoted and unquoted forms of a key are the same key.
        runs.ShouldBe(4);

        using var tooLong = await SendAsync(host, "/notes", "\"" + new string('k', 256) + "\"", "ann", new SavedNote(0, "Hello"));
        await UploadTestHost.ShouldBeErrorAsync(tooLong, HttpStatusCode.BadRequest, ApiErrorCodes.IdempotencyKeyInvalid);
    }

    [TestMethod]
    public async Task ResponseLargerThanTheLimit_IsGivenOnce_AndRepeatsAreRefused()
    {
        int runs = 0;

        await using var host = await StartAsync(
            app => app.MapPost("/notes", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs), Text = new string('x', 2000) }),
            options => options.MaxResponseSize = 1000);

        using var first = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        (await first.Content.ReadFromJsonAsync<SavedNote>(CancellationToken)).ShouldNotBeNull().Text.Length.ShouldBe(2000);
        await UploadTestHost.ShouldBeErrorAsync(copy, HttpStatusCode.Conflict, ApiErrorCodes.IdempotencyKeyResponseTooLarge);
        runs.ShouldBe(1);
    }

    [TestMethod]
    [DataRow(100, DisplayName = "No room for the claim")]
    [DataRow(2000, DisplayName = "No room for the response")]
    public async Task StoreThatRefusesAWrite_LetsTheRequestsRun_AndLogsAWarningOnce(int storeSize)
    {
        int runs = 0;

        await using var host = await StartAsync(
            app => app.MapPost("/notes", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs), Text = new string('x', 4000) }),
            configureServices: services => services.Configure<MemoryShortLivedStoreOptions>(ShortLivedStoreKeys.IdempotencyKeys, options => {
                options.WhenFull = MemoryShortLivedStoreFullMode.Refuse;
                options.MaxSize = storeSize;
            }));

        using var first = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        copy.StatusCode.ShouldBe(HttpStatusCode.OK);
        runs.ShouldBe(2);
        host.WarningLogs.Where(l => l.Category == typeof(IdempotencyKeyMiddleware).FullName).ShouldHaveSingleItem().Exception
            .ShouldBeOfType<ServiceUnavailableApiException>().ErrorCode.ShouldBe(ApiErrorCodes.ShortLivedStoreFull);
    }

    [TestMethod]
    public async Task StreamingEndpoints_AndEndpointsLeftOut_RunEveryTime()
    {
        int runs = 0;

        await using var host = await StartAsync(app => {
            app.MapPost("/stream", (SavedNote note) => StreamAsync(note));
            app.MapPost("/left-out", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs) }).DisableIdempotencyKeys();
            app.MapPost("/attributed", [DisableIdempotencyKeys] (SavedNote note) => note with { Id = Interlocked.Increment(ref runs) });
        });

        async IAsyncEnumerable<SavedNote> StreamAsync(SavedNote note)
        {
            await Task.Yield();
            yield return note with { Id = Interlocked.Increment(ref runs) };
        }

        foreach (string path in new[] { "/stream", "/left-out", "/attributed" })
        {
            for (int i = 0; i < 2; i++)
            {
                using var response = await SendAsync(host, path, "k-" + path, "ann", new SavedNote(0, "Hello"));
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
            }
        }

        runs.ShouldBe(6);
    }

    [TestMethod]
    public async Task SessionsUser_IsTheRequester_AndRequestsWithoutASessionRunEveryTime()
    {
        int runs = 0;

        await using var host = await UploadTestHost.StartAsync(
            app => {
                app.MapPost("/notes", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs) });
                app.MapChunkedUpload("/files", (UploadedFile file) => new Note("done"));
            },
            configureServices: services => services.AddIdempotencyKeys<TestSessionToken>(),
            use: app => app.UseIdempotencyKeys());

        async Task SendAsUserAsync(int? userId)
        {
            using var request = host.CreateRequest(HttpMethod.Post, "/notes", userId);
            request.Headers.Add(KeyHeader, "\"k1\"");
            request.Content = JsonContent.Create(new SavedNote(0, "Hello"));

            using var response = await host.Client.SendAsync(request, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await SendAsUserAsync(1);
        await SendAsUserAsync(1);
        runs.ShouldBe(1);

        await SendAsUserAsync(2);
        runs.ShouldBe(2);

        await SendAsUserAsync(null);
        await SendAsUserAsync(null);
        runs.ShouldBe(4);

        var uploadEndpoints = host.Web.Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/files", StringComparison.Ordinal) is true);
        uploadEndpoints.Count().ShouldBe(6);
        uploadEndpoints.ShouldAllBe(e => e.Metadata.GetMetadata<DisableIdempotencyKeysAttribute>() != null);
    }

    [TestMethod]
    public async Task SignInResponse_IsNotRemembered_AndCookiesAreNeverGivenAgain()
    {
        int signIns = 0;
        int preferences = 0;

        await using var host = await UploadTestHost.StartAsync(
            app => {
                app.MapPost("/sign-in", async (HttpContext context) => {
                    var token = new TestSessionToken(100 + Interlocked.Increment(ref signIns), 1, Stamp: 1);
                    await context.GetRequiredSessionContext<TestSessionToken>().SignInAsync(persistent: true, _ => Task.FromResult(token));
                    return Results.Ok();
                });

                app.MapPost("/preference", (HttpContext context) => {
                    Interlocked.Increment(ref preferences);
                    context.Response.Cookies.Append("theme", "dark");
                });
            },
            configureServices: services => services.AddIdempotencyKeys<TestSessionToken>(),
            use: app => app.UseIdempotencyKeys());

        async Task<HttpResponseMessage> SendAsync(string path)
        {
            using var request = host.CreateRequest(HttpMethod.Post, path);
            request.Headers.Add(KeyHeader, "\"k-" + path + "\"");

            var response = await host.Client.SendAsync(request, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);

            return response;
        }

        using var signIn = await SendAsync("/sign-in");
        using var signInCopy = await SendAsync("/sign-in");

        signIns.ShouldBe(2);
        signInCopy.Headers.GetValues("Set-Cookie").ShouldNotBe(signIn.Headers.GetValues("Set-Cookie"));

        using var preference = await SendAsync("/preference");
        using var preferenceCopy = await SendAsync("/preference");

        preferences.ShouldBe(1);
        preference.Headers.Contains("Set-Cookie").ShouldBeTrue();
        preferenceCopy.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    [TestMethod]
    public async Task ClaimThatARepeatTookOver_IsNotReleasedByTheRunThatLostIt()
    {
        int runs = 0;
        int reads = 0;
        string? claimKey = null;
        var laterWaits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new SharedShortLivedStore(TimeProvider.System);

        // The claims are made without a read, so the reads are the release of the first run, which finds the copy's claim, and the later copy's, which
        // finds it and waits.
        var store = new InterceptingShortLivedStore(inner) {
            After = (operation, key) => {
                claimKey ??= operation is "TryAdd" ? key : null;

                if (operation is "Get" && Interlocked.Increment(ref reads) is 2)
                    laterWaits.TrySetResult();
            },
        };
        TaskCompletionSource[] entered = [new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously)];
        TaskCompletionSource[] release = [new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously)];

        await using var host = await StartAsync(
            app => app.MapPost("/notes", async (SavedNote note) => {
                int id = Interlocked.Increment(ref runs);
                entered[id - 1].TrySetResult();
                await release[id - 1].Task;

                return id is 1 ? throw new ServiceUnavailableApiException("Failed.") : note with { Id = id };
            }),
            configureServices: services => services.AddKeyedSingleton<IShortLivedStore>(ShortLivedStoreKeys.IdempotencyKeys, store));

        var first = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await entered[0].Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        // The first run's claim expires while it runs, and a copy claims the key and runs.
        await inner.RemoveAsync(claimKey.ShouldNotBeNull(), CancellationToken);
        var copy = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await entered[1].Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        release[0].SetResult();
        using var firstResponse = await first;
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        // The copy's claim holds, so a later copy waits for the copy's response.
        var later = SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));
        await laterWaits.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        later.IsCompleted.ShouldBeFalse();

        release[1].SetResult();
        using var copyResponse = await copy;
        using var laterResponse = await later.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        runs.ShouldBe(2);
        (await laterResponse.Content.ReadFromJsonAsync<SavedNote>(CancellationToken)).ShouldBe(new SavedNote(2, "Hello"));
    }

    [TestMethod]
    public async Task Startup_WithoutUseIdempotencyKeys_Fails()
    {
        var ex = await Should.ThrowAsync<InvalidOperationException>(() => TestWebHost.StartAsync(
            app => app.MapPost("/notes", (SavedNote note) => note),
            configureServices: services => services.AddIdempotencyKeys<TestSessionToken>(options => options.RequesterResolver = ResolveCallerAsync)));

        ex.Message.ShouldContain("UseIdempotencyKeys");
    }

    [TestMethod]
    public async Task Startup_WithoutSessionHandlingOrARequesterResolver_Fails()
    {
        var ex = await Should.ThrowAsync<InvalidOperationException>(() => TestWebHost.StartAsync(
            app => app.MapPost("/notes", (SavedNote note) => note),
            configureServices: services => services.AddIdempotencyKeys<TestSessionToken>(),
            use: app => app.UseIdempotencyKeys()));

        ex.Message.ShouldContain("AddHttpSessionHandling");
    }

    [TestMethod]
    public async Task ClientThatSendsTheOperationAgain_AfterTheConnectionDropped_GetsTheResponseOfTheFirstRun()
    {
        int runs = 0;

        await using var host = await StartAsync(
            app => app.MapPost("/notes", (SavedNote note, HttpContext context) => {
                // The service saves the note, but the connection drops before the response reaches the client.
                if (Interlocked.Increment(ref runs) is 1)
                    context.Abort();

                return note with { Id = runs };
            }),
            kestrel: true);

        var client = new NoteClient(host);
        var keys = new IdempotencyKeys();

        await Should.ThrowAsync<HttpRequestException>(() => keys.RunAsync(() => client.AddAsync(new SavedNote(0, "Hello"))));
        var note = await keys.RunAsync(() => client.AddAsync(new SavedNote(0, "Hello")));

        note.ShouldBe(new SavedNote(1, "Hello"));
        runs.ShouldBe(1);

        // Sent again outside of the run, the request has a new key and runs again.
        (await client.AddAsync(new SavedNote(0, "Hello"))).Id.ShouldBe(2);
    }

    [TestMethod]
    public async Task ResponseWrittenAfterTheClientIsGone_IsRememberedWhole()
    {
        int runs = 0;
        string text = new('x', 40_000);

        await using var host = await StartAsync(
            app => app.MapPost("/notes", async (SavedNote note, HttpContext context) => {
                if (Interlocked.Increment(ref runs) is 1)
                    await AbortAndWaitAsync(context);

                return note with { Id = runs, Text = text };
            }),
            kestrel: true);

        await Should.ThrowAsync<HttpRequestException>(() => SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello")));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        (await copy.Content.ReadFromJsonAsync<SavedNote>(CancellationToken)).ShouldBe(new SavedNote(1, text));
        runs.ShouldBe(1);
    }

    [TestMethod]
    public async Task StreamResponseWrittenAfterTheClientIsGone_IsRememberedWholeOrNotAtAll()
    {
        int runs = 0;
        byte[] content = Enumerable.Range(0, 40_000).Select(i => (byte)i).ToArray();

        await using var host = await StartAsync(
            app => app.MapPost("/files", async (SavedNote note, HttpContext context) => {
                if (Interlocked.Increment(ref runs) is 1)
                    await AbortAndWaitAsync(context);

                return Results.Stream(new MemoryStream(content), "application/octet-stream");
            }),
            kestrel: true);

        await Should.ThrowAsync<HttpRequestException>(() => SendAsync(host, "/files", "k1", "ann", new SavedNote(0, "Hello")));
        using var copy = await SendAsync(host, "/files", "k1", "ann", new SavedNote(0, "Hello"));

        copy.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await copy.Content.ReadAsByteArrayAsync(CancellationToken)).ShouldBe(content);

        // The cut response was not remembered, so the copy ran.
        runs.ShouldBe(2);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "Compression before the middleware")]
    [DataRow(false, DisplayName = "Compression between the middleware and the endpoint")]
    public async Task CompressedResponse_IsGivenAgainCompressed_AndDecodesToTheFirstResponse(bool compressesFirst)
    {
        int runs = 0;

        await using var host = await StartAsync(
            app => app.MapPost("/notes", (SavedNote note) => note with { Id = Interlocked.Increment(ref runs), Text = new string('x', 2000) }),
            configureServices: services => services.AddResponseCompression(),
            kestrel: true,
            use: app => {
                if (compressesFirst)
                    app.UseResponseCompression();

                app.UseIdempotencyKeys();

                if (!compressesFirst)
                    app.UseResponseCompression();
            });

        // The test decodes the body itself, since a client that decompresses it removes the Content-Encoding header that shows it arrived compressed.
        async Task<(string? Encoding, string Body)> SendAcceptingGzipAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/notes") { Content = JsonContent.Create(new SavedNote(0, "Hello")) };
            request.Headers.Add(CallerHeader, "ann");
            request.Headers.TryAddWithoutValidation(KeyHeader, "\"k1\"");
            request.Headers.AcceptEncoding.ParseAdd("gzip");

            using var response = await host.Client.SendAsync(request, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);

            string? encoding = response.Content.Headers.ContentEncoding.SingleOrDefault();
            var body = await response.Content.ReadAsStreamAsync(CancellationToken);
            using var reader = new StreamReader(encoding is "gzip" ? new GZipStream(body, CompressionMode.Decompress) : body);

            return (encoding, await reader.ReadToEndAsync(CancellationToken));
        }

        var first = await SendAcceptingGzipAsync();
        var copy = await SendAcceptingGzipAsync();

        runs.ShouldBe(1);
        first.Encoding.ShouldBe("gzip");
        copy.Encoding.ShouldBe("gzip");
        copy.Body.ShouldBe(first.Body);
    }

    [TestMethod]
    public async Task FirstThatFailsAfterTheClientIsGone_IsNotRemembered_SoARepeatRuns()
    {
        int runs = 0;

        await using var host = await StartAsync(
            app => app.MapPost("/notes", async (SavedNote note, HttpContext context) => {
                if (Interlocked.Increment(ref runs) is 1)
                    await AbortAndWaitAsync(context);

                throw new ConflictApiException("The note is taken.") { ErrorCode = "note-taken" };
            }),
            kestrel: true);

        await Should.ThrowAsync<HttpRequestException>(() => SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello")));
        using var copy = await SendAsync(host, "/notes", "k1", "ann", new SavedNote(0, "Hello"));

        await UploadTestHost.ShouldBeErrorAsync(copy, HttpStatusCode.Conflict, "note-taken");
        runs.ShouldBe(2);
    }

    // Aborts the request and waits until the abort has reached its cancellation token, which Kestrel cancels on the thread pool rather than inline.
    private static async Task AbortAndWaitAsync(HttpContext context)
    {
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (context.RequestAborted.Register(() => aborted.TrySetResult()))
        {
            context.Abort();
            await aborted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static ValueTask<string?> ResolveCallerAsync(HttpContext context) =>
        ValueTask.FromResult(context.Request.Headers[CallerHeader].ToString() is { Length: > 0 } caller ? caller : null);

    private static Task<TestWebHost> StartAsync(
        Action<WebApplication> map,
        Action<IdempotencyKeyOptions>? configure = null,
        Action<IServiceCollection>? configureServices = null,
        bool kestrel = false,
        Action<WebApplication>? use = null)
    {
        return TestWebHost.StartAsync(
            map,
            configureServices: services => {
                services.AddApiExceptionHandler();
                services.AddIdempotencyKeys<TestSessionToken>(options => {
                    options.RequesterResolver = ResolveCallerAsync;
                    configure?.Invoke(options);
                });

                configureServices?.Invoke(services);
            },
            kestrel: kestrel,
            use: use ?? (app => app.UseIdempotencyKeys()));
    }

    private Task<HttpResponseMessage> SendAsync(TestWebHost host, string path, string? key, string caller, SavedNote note)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(note) };
        request.Headers.Add(CallerHeader, caller);

        if (key is not null)
            request.Headers.TryAddWithoutValidation(KeyHeader, key);

        return host.Client.SendAsync(request, CancellationToken);
    }

    public sealed record SavedNote(int Id, string Text);

    private sealed class NoteClient(TestWebHost host) : ApiClientBase()
    {
        public Task<SavedNote> AddAsync(SavedNote note)
        {
            var request = CreateRequest(HttpMethod.Post, "notes");
            request.Headers.Add(CallerHeader, "ann");

            return SendAsync<SavedNote>(request, note);
        }

        protected override Uri GetBaseAddress() => host.Client.BaseAddress!;
    }
}
