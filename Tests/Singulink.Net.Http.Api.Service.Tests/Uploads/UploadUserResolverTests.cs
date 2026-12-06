using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Singulink.Net.Http.Api.DataContracts;
using Singulink.Net.Http.Api.Service.Uploads;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Upload endpoints whose uploads belong to the user that their <see cref="ChunkedUploadEndpointOptions.UserIdResolver"/> gets instead of the session's
/// user: callers without a session, the function's refusals, the users the uploads are found for, the limits of those users, and the checks of the
/// request's origin and user ID precondition.
/// </summary>
[PrefixTestClass]
public sealed class UploadUserResolverTests
{
    // The endpoint without the function, at UploadTestHost.Path, and the one with it.
    private const string Pattern = "/folders/{folderId}/files";
    private const string SharedPattern = "/shares/{shareId}/files";
    private const string SharedPath = "/shares/7/files";

    [TestMethod]
    public async Task EndpointWithResolver_TakesCallersWithoutASession_AndKeepsTheirUploadsUnderTheResolvedId()
    {
        byte[] file = UploadTestHost.CreateFile(1000);
        await using var host = await StartAsync();
        var store = host.Services.GetRequiredService<IUploadStore>();

        var session = await host.CreateUploadAsync("a.bin", file.Length, path: SharedPath, userId: null, caller: "a");
        (await store.GetAsync("caller:a", session.Id)).ShouldNotBeNull();

        await host.PutChunksAsync(session, file, SharedPath, userId: null, caller: "a");
        (await host.GetStatusAsync(session, SharedPath, userId: null, caller: "a")).MissingChunks.ShouldBeEmpty();

        var lines = await host.CompleteAndReadAsync(session, SharedPath, userId: null, caller: "a");
        lines.ShouldBe(["""{"item":{"text":"a.bin"}}""", """{"end":true}"""]);
        (await host.GetStatusAsync(session, SharedPath, userId: null, caller: "a")).State.ShouldBe(UploadState.Completed);

        var cancelled = await host.CreateUploadAsync("b.bin", 10, path: SharedPath, userId: null, caller: "a");

        using (var abort = await host.AbortAsync(cancelled, SharedPath, userId: null, caller: "a"))
            abort.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await store.GetAsync("caller:a", cancelled.Id)).ShouldBeNull();

        var directRequest = host.CreateDirectRequest(new ByteArrayContent(file), "c.bin", path: SharedPath, userId: null, caller: "a");
        using var direct = await host.Client.SendAsync(directRequest);
        direct.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await UploadTestHost.ReadLinesAsync(direct)).ShouldBe(["""{"ping":true}""", """{"item":{"text":"c.bin"}}""", """{"end":true}"""]);

        string location = direct.Headers.Location.ShouldNotBeNull().OriginalString;
        (await store.GetAsync("caller:a", location[(location.LastIndexOf('/') + 1)..])).ShouldNotBeNull();
    }

    [TestMethod]
    public async Task ResolverThatRefusesARequest_FailsEveryRequestOfTheEndpointWithItsError_AlsoOneWithASession()
    {
        byte[] file = UploadTestHost.CreateFile(10);
        await using var host = await StartAsync();
        var session = await host.CreateUploadAsync("a.bin", file.Length, path: SharedPath, userId: null, caller: "a");

        // The signed-in user's requests have no caller header, and the endpoint doesn't take the user of their session.
        HttpResponseMessage[] responses = [
            await host.SendCreateAsync(new { fileName = "b.bin", length = 10 }, SharedPath),
            await host.PutChunkAsync(session, file, 0, SharedPath),
            await host.GetStatusResponseAsync(session, SharedPath),
            await host.CompleteAsync(session, SharedPath),
            await host.AbortAsync(session, SharedPath),
            await host.Client.SendAsync(host.CreateDirectRequest(new ByteArrayContent(file), path: SharedPath)),
        ];

        foreach (var response in responses)
        {
            using (response)
                await UploadTestHost.ShouldBeErrorAsync(response, HttpStatusCode.Unauthorized, "caller-required");
        }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(null)]
    public async Task ResolverThatReturnsNoId_FailsTheRequest(string? id)
    {
        await using var host = await StartAsync(resolver: _ => ValueTask.FromResult(id!));

        using var response = await host.SendCreateAsync(new { fileName = "a.bin", length = 10 }, SharedPath, userId: null, caller: "a");
        await UploadTestHost.ShouldBeErrorAsync(response, HttpStatusCode.InternalServerError, null);
    }

    [TestMethod]
    public async Task UploadOfAResolvedUser_IsNotFoundByAnotherCaller_NorBySessionOfAUserWithTheSameIdOnTheOtherEndpoint()
    {
        byte[] file = UploadTestHost.CreateFile(10);

        // The caller's ID as it is, so that caller 1 has the ID of the session's user 1.
        await using var host = await StartAsync(resolver: context => ValueTask.FromResult(context.Request.Headers[UploadTestHost.CallerHeader].ToString()));
        var callerUpload = await host.CreateUploadAsync("a.bin", file.Length, path: SharedPath, userId: null, caller: "1");
        var sessionUpload = await host.CreateUploadAsync("b.bin", file.Length);

        // Another caller, the session's user on the endpoint without the function, and caller 1 on the endpoint where the session's user has the upload.
        (int? UserId, string? Caller, string Path, UploadSession Upload)[] attempts = [
            (null, "2", SharedPath, callerUpload),
            (1, null, UploadTestHost.Path, callerUpload),
            (null, "1", SharedPath, sessionUpload),
        ];

        foreach (var (userId, caller, path, upload) in attempts)
        {
            using (var chunk = await host.PutChunkAsync(upload, file, 0, path, userId, caller))
                await UploadTestHost.ShouldBeErrorAsync(chunk, HttpStatusCode.NotFound, UploadErrorCodes.NotFound);

            using (var status = await host.GetStatusResponseAsync(upload, path, userId, caller))
                await UploadTestHost.ShouldBeErrorAsync(status, HttpStatusCode.NotFound, UploadErrorCodes.NotFound);

            using (var completion = await host.CompleteAsync(upload, path, userId, caller: caller))
                await UploadTestHost.ShouldBeErrorAsync(completion, HttpStatusCode.NotFound, UploadErrorCodes.NotFound);

            // A cancellation of an upload that the caller doesn't have is not an error, and leaves the upload as it is.
            using (var abort = await host.AbortAsync(upload, path, userId, caller))
                abort.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await host.GetStatusAsync(callerUpload, SharedPath, userId: null, caller: "1")).State.ShouldBe(UploadState.Receiving);
        (await host.GetStatusAsync(sessionUpload)).State.ShouldBe(UploadState.Receiving);
    }

    [TestMethod]
    public async Task LimitsOfOpenUploads_ApplyToEachResolvedId_WhichTheProviderGets()
    {
        var provider = new LimitsProvider { ["caller:a"] = new UploadLimits { MaxUploadsPerUser = 1 }, ["caller:b"] = null };

        await using var host = await StartAsync(
            options => options.MaxUploadsPerUser = 2, services => services.AddSingleton<IUploadLimitsProvider>(provider));

        await host.CreateUploadAsync("a1", 10, path: SharedPath, userId: null, caller: "a");

        using (var overA = await host.SendCreateAsync(new { fileName = "a2", length = 10 }, SharedPath, userId: null, caller: "a"))
            await UploadTestHost.ShouldBeErrorAsync(overA, HttpStatusCode.TooManyRequests, UploadErrorCodes.LimitReached);

        await host.CreateUploadAsync("b1", 10, path: SharedPath, userId: null, caller: "b");
        await host.CreateUploadAsync("b2", 10, path: SharedPath, userId: null, caller: "b");

        using (var overB = await host.SendCreateAsync(new { fileName = "b3", length = 10 }, SharedPath, userId: null, caller: "b"))
            await UploadTestHost.ShouldBeErrorAsync(overB, HttpStatusCode.TooManyRequests, UploadErrorCodes.LimitReached);

        provider.Calls.ShouldBe(["caller:a", "caller:a", "caller:b", "caller:b", "caller:b"]);
    }

    [TestMethod]
    public async Task EndpointWithoutResolver_StillRequiresASession()
    {
        await using var host = await StartAsync();

        using var response = await host.SendCreateAsync(new { fileName = "a.bin", length = 10 }, userId: null, caller: "a");
        await UploadTestHost.ShouldBeErrorAsync(response, HttpStatusCode.Unauthorized, ApiErrorCodes.SignInRequired);
    }

    [TestMethod]
    [DataRow("https://evil.test", HttpStatusCode.Forbidden)]
    [DataRow("https://example.com", HttpStatusCode.Created)]
    [DataRow(null, HttpStatusCode.Created)]
    public async Task OriginOfARequest_IsCheckedOnAnEndpointWithResolver_AsOnOneWithout(string? origin, HttpStatusCode expected)
    {
        await using var host = await StartAsync();

        HttpRequestMessage[] requests = [
            host.CreateRequest(HttpMethod.Post, $"{UploadTestHost.Path}/uploads"),
            host.CreateRequest(HttpMethod.Post, $"{SharedPath}/uploads", userId: null, caller: "a"),
        ];

        foreach (var request in requests)
        {
            using (request)
            {
                request.Content = JsonContent.Create(new { fileName = "a.bin", length = 10 }, options: UploadTestHost.JsonOptions);

                if (origin is not null)
                    request.Headers.Add("Origin", origin);

                using var response = await host.Client.SendAsync(request);

                if (expected is HttpStatusCode.Forbidden)
                    await UploadTestHost.ShouldBeErrorAsync(response, expected, ApiErrorCodes.OriginBlocked);
                else
                    response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
            }
        }
    }

    [TestMethod]
    [DataRow("1", HttpStatusCode.Created)]
    [DataRow("2", HttpStatusCode.PreconditionFailed)]
    [DataRow(null, HttpStatusCode.PreconditionRequired)]
    public async Task SignedInRequestWithACaller_BelongsToTheCaller_WhateverItsUserIdPreconditionIs(string? precondition, HttpStatusCode sessionEndpointStatus)
    {
        await using var host = await StartAsync();
        var store = host.Services.GetRequiredService<IUploadStore>();

        // The same request, with the session of user 1, the caller header and the precondition, fails on the endpoint without the function as the
        // precondition requires, and the endpoint with the function takes the caller.
        using (var onSessionEndpoint = await SendCreateAsync(UploadTestHost.Path))
            onSessionEndpoint.StatusCode.ShouldBe(sessionEndpointStatus, await onSessionEndpoint.Content.ReadAsStringAsync());

        using var response = await SendCreateAsync(SharedPath);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        var session = (await response.Content.ReadFromJsonAsync<UploadSession>(UploadTestHost.JsonOptions)).ShouldNotBeNull();
        (await store.GetAsync("caller:a", session.Id)).ShouldNotBeNull();
        (await store.GetAsync("1", session.Id)).ShouldBeNull();

        Task<HttpResponseMessage> SendCreateAsync(string path)
        {
            var request = host.CreateRequest(HttpMethod.Post, $"{path}/uploads", userId: 1, caller: "a");
            request.RequestUri = new Uri($"{path}/uploads{(precondition is null ? null : $"?if-userId={precondition}")}", UriKind.Relative);
            request.Content = JsonContent.Create(new { fileName = "a.bin", length = 10 }, options: UploadTestHost.JsonOptions);

            return host.Client.SendAsync(request);
        }
    }

    /// <summary>
    /// Starts a host with an endpoint that takes the session's user, at <see cref="UploadTestHost.Path"/>, and one whose function gets the user, at
    /// <see cref="SharedPath"/>: the specified one, or <see cref="UploadTestHost.ResolveCallerAsync"/>.
    /// </summary>
    private static Task<UploadTestHost> StartAsync(
        Action<ChunkedUploadOptions>? configure = null,
        Action<IServiceCollection>? configureServices = null,
        Func<HttpContext, ValueTask<string>>? resolver = null)
    {
        return UploadTestHost.StartAsync(
            app => {
                app.MapChunkedUpload(Pattern, Handle);
                app.MapChunkedUpload(SharedPattern, Handle, upload => upload.UserIdResolver = resolver ?? UploadTestHost.ResolveCallerAsync);
            },
            configure,
            configureServices: configureServices);
    }

    private static Note Handle(UploadedFile file) => new(file.FileName);
}
