namespace Singulink.Net.Http.Api.Client;

/// <summary>
/// The idempotency keys that the client sends with write requests, and the keys that <see cref="IdempotencyKeys"/> gives the requests of an operation that
/// runs again.
/// </summary>
[PrefixTestClass]
public sealed class IdempotencyKeyTests
{
    private const string Header = "Idempotency-Key";

    [TestMethod]
    public async Task WriteRequestsToTheService_GetANewKeyEach_AndOtherRequestsNone()
    {
        var (client, sent) = CreateClient();

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, new HttpMethod("PATCH"), HttpMethod.Delete, HttpMethod.Post })
            await client.SendRequestAsync(new HttpRequestMessage(method, client.GetUrl("notes")));

        await client.SendRequestAsync(new HttpRequestMessage(HttpMethod.Get, client.GetUrl("notes")));
        await client.SendRequestAsync(new HttpRequestMessage(HttpMethod.Post, "https://other.example.com/notes"));

        var keys = sent.Take(5).Select(s => s.Key.ShouldNotBeNull()).ToList();
        keys.ShouldAllBe(k => k.Length == 38 && k.StartsWith("\"", StringComparison.Ordinal) && k.EndsWith("\"", StringComparison.Ordinal));
        keys.Distinct().Count().ShouldBe(5);
        sent.Skip(5).ShouldAllBe(s => s.Key == null);
    }

    [TestMethod]
    public async Task ClientThatDoesNotSendKeys_SendsNone_InARunEither_AndAChildClientSendsThemAsItsParentDoes()
    {
        var (client, sent) = CreateClient(sendsKeys: false);
        var keys = new IdempotencyKeys();

        await SendAsync(client, HttpMethod.Post, "notes");
        await keys.RunAsync(() => SendAsync(client, HttpMethod.Post, "notes"));
        await SendAsync(new TestApiClient(client), HttpMethod.Post, "notes");

        sent.Count.ShouldBe(3);
        sent.ShouldAllBe(s => s.Key == null);

        client.SendsKeys = true;
        await keys.RunAsync(() => SendAsync(new TestApiClient(client), HttpMethod.Post, "notes"));

        sent[^1].Key.ShouldNotBeNull();
    }

    [TestMethod]
    public async Task RequestWithAKeyOfItsOwn_KeepsIt()
    {
        var (client, sent) = CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, client.GetUrl("notes"));
        request.Headers.Add(Header, "\"mine\"");

        await new IdempotencyKeys().RunAsync(() => client.SendRequestAsync(request));

        sent.ShouldHaveSingleItem().Key.ShouldBe("\"mine\"");
    }

    [TestMethod]
    public async Task Run_GivesItsRequestsTheKeysOfTheEarlierRuns_ByMethodUrlAndOrder()
    {
        var (client, sent) = CreateClient();
        var keys = new IdempotencyKeys();

        async Task<int> OperationAsync(int extraPosts)
        {
            await SendAsync(client, HttpMethod.Post, "notes");
            await SendAsync(client, HttpMethod.Post, "notes");
            await SendAsync(client, HttpMethod.Put, "notes");
            await SendAsync(client, HttpMethod.Post, "items");

            for (int i = 0; i < extraPosts; i++)
                await SendAsync(client, HttpMethod.Post, "notes");

            return 42;
        }

        await keys.RunAsync(() => OperationAsync(0));
        (await keys.RunAsync(() => OperationAsync(1))).ShouldBe(42);
        await new IdempotencyKeys().RunAsync(() => OperationAsync(0));
        await OperationAsync(0);

        var first = Keys(sent, 0, 4);
        var again = Keys(sent, 4, 5);

        first.Distinct().Count().ShouldBe(4);
        again.Take(4).ShouldBe(first);
        first.ShouldNotContain(again[4]);

        // Another instance, and no run at all.
        Keys(sent, 9, 8).Distinct().Count().ShouldBe(8);
        Keys(sent, 9, 8).Intersect(first).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task RunWithinARun_OfTheSameInstance_GoesOnCounting_AndOfAnotherInstance_HasKeysOfItsOwn()
    {
        var (client, sent) = CreateClient();
        var keys = new IdempotencyKeys();
        var otherKeys = new IdempotencyKeys();

        async Task OperationAsync()
        {
            await SendAsync(client, HttpMethod.Post, "notes");
            await keys.RunAsync(() => SendAsync(client, HttpMethod.Post, "notes"));
            await otherKeys.RunAsync(() => SendAsync(client, HttpMethod.Post, "notes"));
            await SendAsync(client, HttpMethod.Post, "notes");
        }

        await keys.RunAsync(OperationAsync);
        await keys.RunAsync(OperationAsync);

        var first = Keys(sent, 0, 4);
        first.Distinct().Count().ShouldBe(4);
        Keys(sent, 4, 4).ShouldBe(first);
    }

    [TestMethod]
    public async Task RequestsSentAtTheSameTime_InARun_GetTheKeysOfTheEarlierRun()
    {
        var (client, sent) = CreateClient();
        var keys = new IdempotencyKeys();

        Task OperationAsync() => Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => SendAsync(client, HttpMethod.Post, "notes"))));

        await keys.RunAsync(OperationAsync);
        await keys.RunAsync(OperationAsync);

        var first = Keys(sent, 0, 4);
        first.Distinct().Count().ShouldBe(4);
        Keys(sent, 4, 4).ShouldBe(first, ignoreOrder: true);
    }

    [TestMethod]
    public async Task OperationRunAgain_AfterItsResponseWasLost_SendsTheSameKey()
    {
        int attempts = 0;
        List<string?> sentKeys = [];

        var client = new TestApiClient(new FakeHttpMessageHandler(request => {
            lock (sentKeys)
                sentKeys.Add(request.Headers.TryGetValues(Header, out var values) ? values.Single() : null);

            return Interlocked.Increment(ref attempts) is 1
                ? throw new HttpRequestException("The connection was reset.")
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        })) { SendsKeys = true };

        var keys = new IdempotencyKeys();

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await keys.RunAsync(() => SendAsync(client, HttpMethod.Post, "notes"));
                break;
            }
            catch (HttpRequestException) when (attempt is 1)
            {
            }
        }

        sentKeys.Count.ShouldBe(2);
        sentKeys[1].ShouldNotBeNull().ShouldBe(sentKeys[0]);
    }

    private static (TestApiClient Client, List<(string Method, string Url, string? Key)> Sent) CreateClient(bool? sendsKeys = true)
    {
        List<(string Method, string Url, string? Key)> sent = [];

        var client = new TestApiClient(new FakeHttpMessageHandler(request => {
            lock (sent)
            {
                string? key = request.Headers.TryGetValues(Header, out var values) ? values.Single() : null;
                sent.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, key));
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        })) { SendsKeys = sendsKeys };

        return (client, sent);
    }

    private static Task SendAsync(TestApiClient client, HttpMethod method, string path) =>
        client.SendRequestAsync(new HttpRequestMessage(method, new Uri(TestApiClient.DefaultBaseAddress, path)));

    private static List<string> Keys(List<(string Method, string Url, string? Key)> sent, int skip, int take) =>
        [.. sent.Skip(skip).Take(take).Select(s => s.Key.ShouldNotBeNull())];
}
