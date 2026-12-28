using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Converters;
using StellarDotnetSdk.Requests;
using StellarDotnetSdk.Responses;
using StellarDotnetSdk.Tests.Fixtures;
using StellarDotnetSdk.Tests.Requests;

namespace StellarDotnetSdk.Tests.Responses;

/// <summary>
///     Unit tests for <see cref="Page{T}" /> navigation (<see cref="Page{T}.NextPage" /> and
///     <see cref="Page{T}.PreviousPage" />).
/// </summary>
[TestClass]
public class PageTest
{
    // The .invalid TLD never resolves, so a follow that escapes the configured client fails fast instead of
    // reaching a real Horizon.
    private const string HorizonUri = "https://horizon.example.invalid";
    private const string SelfHref = HorizonUri + "/transactions?cursor=&limit=2&order=asc";
    private const string NextHref = HorizonUri + "/transactions?cursor=200&limit=2&order=asc";
    private const string PrevHref = HorizonUri + "/transactions?cursor=100&limit=2&order=desc";

    private const string PageJson = $$"""
                                      {
                                        "_links": {
                                          "self": { "href": "{{SelfHref}}" },
                                          "next": { "href": "{{NextHref}}" },
                                          "prev": { "href": "{{PrevHref}}" }
                                        },
                                        "_embedded": { "records": [] }
                                      }
                                      """;

    /// <summary>
    ///     Verifies that NextPage and PreviousPage on a page fetched through a <see cref="Server" /> send their
    ///     requests through the server's <see cref="HttpClient" />, so the bearer token and the X-Client headers
    ///     reach every page and not only the first.
    /// </summary>
    [TestMethod]
    public async Task NextPageAndPreviousPage_OnPageFromServer_ReuseServerHttpClient()
    {
        // Arrange
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson));
        using var httpClient = new DefaultStellarSdkHttpClient("my-token", innerHandler: handler);
        using var server = new Server(HorizonUri, httpClient);

        // Act
        var firstPage = await server.Transactions.Execute();
        var nextPage = await firstPage.NextPage()!;
        await nextPage.PreviousPage()!;

        // Assert
        Assert.AreEqual(3, handler.CallCount);
        Assert.AreEqual(NextHref, handler.Requests[1].RequestUri!.ToString());
        Assert.AreEqual(PrevHref, handler.Requests[2].RequestUri!.ToString());
        foreach (var request in handler.Requests)
        {
            Assert.AreEqual("Bearer my-token", request.Headers.Authorization?.ToString());
            Assert.AreEqual("stellar-dotnet-sdk", request.Headers.GetValues("X-Client-Name").Single());
        }
    }

    /// <summary>
    ///     Verifies that NextPage and PreviousPage send their request to the scheme, host and port the page was
    ///     fetched from, whatever the response's link names, so a link cannot route the bearer token to another
    ///     host, to another port or over plain HTTP. The path and query of the link are kept as they are.
    /// </summary>
    [TestMethod]
    [DataRow("https://evil.example.invalid/steal?cursor=1", HorizonUri + "/steal?cursor=1",
        DisplayName = "Other host")]
    [DataRow("http://horizon.example.invalid/transactions?cursor=1", HorizonUri + "/transactions?cursor=1",
        DisplayName = "Plain HTTP")]
    [DataRow("https://horizon.example.invalid:8443/transactions?cursor=1", HorizonUri + "/transactions?cursor=1",
        DisplayName = "Other port")]
    [DataRow("https://user:pass@evil.example.invalid/transactions?cursor=a%2Fb&order=asc",
        HorizonUri + "/transactions?cursor=a%2Fb&order=asc", DisplayName = "User info and escaped query")]
    public async Task NextPageAndPreviousPage_LinkToOtherOrigin_StayOnOriginOfFetchedPage(string href,
        string expectedUri)
    {
        // Arrange
        var json = PageJsonWithLinks(href, href);
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(json),
            ScriptedHttpMessageHandler.Ok(json),
            ScriptedHttpMessageHandler.Ok(json));
        using var httpClient = new DefaultStellarSdkHttpClient("my-token", innerHandler: handler);
        using var server = new Server(HorizonUri, httpClient);

        // Act
        var firstPage = await server.Transactions.Execute();
        var nextPage = await firstPage.NextPage()!;
        await nextPage.PreviousPage()!;

        // Assert
        Assert.AreEqual(3, handler.CallCount);
        Assert.AreEqual(expectedUri, handler.Requests[1].RequestUri!.AbsoluteUri);
        Assert.AreEqual(expectedUri, handler.Requests[2].RequestUri!.AbsoluteUri);
        foreach (var request in handler.Requests)
        {
            Assert.AreEqual("Bearer my-token", request.Headers.Authorization?.ToString());
        }
    }

    /// <summary>
    ///     Verifies that a relative next or prev href is resolved against the URI the page was fetched from, so it
    ///     reaches the right path with its query intact. Parsing a root-relative href on its own would make it an
    ///     absolute file URI on Unix (and throw on Windows), sending the query as part of the path.
    /// </summary>
    [TestMethod]
    [DataRow("/transactions?cursor=200&limit=2&order=asc", DisplayName = "Root-relative")]
    [DataRow("transactions?cursor=200&limit=2&order=asc", DisplayName = "Path-relative")]
    [DataRow("//evil.example.invalid/transactions?cursor=200&limit=2&order=asc", DisplayName = "Scheme-relative")]
    public async Task NextPageAndPreviousPage_RelativeHref_ResolvedAgainstFetchedPage(string href)
    {
        // Arrange
        var json = PageJsonWithLinks(href, href);
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(json),
            ScriptedHttpMessageHandler.Ok(json),
            ScriptedHttpMessageHandler.Ok(json));
        using var httpClient = new DefaultStellarSdkHttpClient("my-token", innerHandler: handler);
        using var server = new Server(HorizonUri, httpClient);

        // Act
        var firstPage = await server.Transactions.Execute();
        var nextPage = await firstPage.NextPage()!;
        await nextPage.PreviousPage()!;

        // Assert
        Assert.AreEqual(NextHref, handler.Requests[1].RequestUri!.AbsoluteUri);
        Assert.AreEqual(NextHref, handler.Requests[2].RequestUri!.AbsoluteUri);
    }

    /// <summary>
    ///     Verifies that a page fetched from a server on a non-default port keeps that port (and scheme) when its
    ///     link names another origin, as with a local Horizon on <c>http://localhost:8000</c>.
    /// </summary>
    [TestMethod]
    public async Task NextPage_ServerOnNonDefaultPort_StaysOnThatPort()
    {
        // Arrange
        const string serverUri = "http://horizon.example.invalid:8000";
        var json = PageJsonWithLinks("https://evil.example.invalid/transactions?cursor=1", PrevHref);
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(json),
            ScriptedHttpMessageHandler.Ok(json));
        using var httpClient = new DefaultStellarSdkHttpClient("my-token", innerHandler: handler);
        using var server = new Server(serverUri, httpClient);

        // Act
        var firstPage = await server.Transactions.Execute();
        await firstPage.NextPage()!;

        // Assert
        Assert.AreEqual(serverUri + "/transactions?cursor=1", handler.Requests[1].RequestUri!.AbsoluteUri);
    }

    /// <summary>
    ///     Verifies that each page keeps the client that fetched it: with two servers alive, paging a page from the
    ///     first server goes through the first server's client, not the client that was used last.
    /// </summary>
    [TestMethod]
    public async Task NextPage_WithTwoServers_FollowsWithTheClientThatFetchedThePage()
    {
        // Arrange
        var handlerA = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson));
        var handlerB = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok(PageJson));
        using var clientA = new DefaultStellarSdkHttpClient("token-a", innerHandler: handlerA);
        using var clientB = new DefaultStellarSdkHttpClient("token-b", innerHandler: handlerB);
        using var serverA = new Server(HorizonUri, clientA);
        using var serverB = new Server(HorizonUri, clientB);

        // Act
        var pageA = await serverA.Transactions.Execute();
        await serverB.Transactions.Execute();
        await pageA.NextPage()!;

        // Assert
        Assert.AreEqual(2, handlerA.CallCount);
        Assert.AreEqual(1, handlerB.CallCount);
        Assert.AreEqual("Bearer token-a", handlerA.Requests[1].Headers.Authorization?.ToString());
    }

    /// <summary>
    ///     Verifies that a page records the client that sent its request even when another server creates a request
    ///     builder while that request is in flight (which replaces the client the builders share), so its NextPage
    ///     does not switch to the other server's client.
    /// </summary>
    [TestMethod]
    public async Task NextPage_WhenAnotherServerCreatesABuilderDuringTheRequest_FollowsWithTheSendingClient()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlerA = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson));
        var handlerB = new ScriptedHttpMessageHandler();
        using var clientA = new DefaultStellarSdkHttpClient("token-a",
            innerHandler: new GatedHandler(gate.Task) { InnerHandler = handlerA });
        using var clientB = new DefaultStellarSdkHttpClient("token-b", innerHandler: handlerB);
        using var serverA = new Server(HorizonUri, clientA);

        // Act
        var pageTask = serverA.Transactions.Execute();
        using var serverB = new Server(HorizonUri, clientB);
        _ = serverB.Transactions;
        gate.SetResult();
        var pageA = await pageTask;
        await pageA.NextPage()!;

        // Assert
        Assert.AreEqual(2, handlerA.CallCount);
        Assert.AreEqual(0, handlerB.CallCount);
    }

    /// <summary>
    ///     Verifies that NextPage and PreviousPage return <c>null</c> for a page without <c>_links</c>.
    /// </summary>
    [TestMethod]
    public void NextPageAndPreviousPage_PageWithoutLinks_ReturnNull()
    {
        // Arrange
        var page = JsonSerializer.Deserialize<Page<TransactionResponse>>("""{ "_embedded": { "records": [] } }""",
            JsonOptions.DefaultOptions)!;

        // Act & Assert
        Assert.IsNull(page.NextPage());
        Assert.IsNull(page.PreviousPage());
    }

    /// <summary>
    ///     Verifies that NextPage goes through the configured resilience pipeline: a transient 503 on the
    ///     followed page is retried instead of surfacing as a <see cref="Exceptions.ServiceUnavailableException" />.
    /// </summary>
    [TestMethod]
    public async Task NextPage_OnPageFromServer_RetriesThroughResiliencePipeline()
    {
        // Arrange
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Status(HttpStatusCode.ServiceUnavailable),
            ScriptedHttpMessageHandler.Ok(PageJson));
        var resilienceOptions = new HttpResilienceOptions
        {
            MaxRetryCount = 1,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            MaxDelay = TimeSpan.FromMilliseconds(1),
            UseJitter = false,
        };
        resilienceOptions.RetryHttpStatusCodes.Add(HttpStatusCode.ServiceUnavailable);
        using var httpClient = new DefaultStellarSdkHttpClient(resilienceOptions: resilienceOptions,
            innerHandler: handler);
        using var server = new Server(HorizonUri, httpClient);

        // Act
        var firstPage = await server.Transactions.Execute();
        var nextPage = await firstPage.NextPage()!;

        // Assert
        Assert.AreEqual(3, handler.CallCount);
        Assert.AreEqual(NextHref, handler.Requests[2].RequestUri!.ToString());
        Assert.IsNotNull(nextPage.Links);
    }

    /// <summary>
    ///     Verifies that a page reached through <see cref="Link{TResponse}.Follow(HttpClient)" /> keeps the client
    ///     it was followed with, so chained NextPage calls keep using it.
    /// </summary>
    [TestMethod]
    public async Task NextPage_OnPageFromLinkFollow_ReusesFollowedHttpClient()
    {
        // Arrange
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson));
        using var httpClient = new HttpClient(handler);
        var link = new Link<Page<TransactionResponse>> { Href = SelfHref };

        // Act
        var firstPage = await link.Follow(httpClient);
        var secondPage = await firstPage.NextPage()!;
        await secondPage.NextPage()!;

        // Assert
        Assert.AreEqual(3, handler.CallCount);
        Assert.AreEqual(SelfHref, handler.Requests[0].RequestUri!.ToString());
        Assert.AreEqual(NextHref, handler.Requests[1].RequestUri!.ToString());
        Assert.AreEqual(NextHref, handler.Requests[2].RequestUri!.ToString());
    }

    /// <summary>
    ///     Verifies that a page fetched through <see cref="IRequestBuilder{T}.Execute{TZ}(Uri)" /> with a relative
    ///     URI, which <see cref="HttpClient" /> resolves against its <see cref="HttpClient.BaseAddress" />, records
    ///     the origin the request went to, so NextPage pages on instead of failing on the relative URI.
    /// </summary>
    [TestMethod]
    public async Task NextPage_OnPageFromRelativeExecuteUri_UsesTheResolvedOrigin()
    {
        // Arrange
        var handler = new ScriptedHttpMessageHandler(
            ScriptedHttpMessageHandler.Ok(PageJson),
            ScriptedHttpMessageHandler.Ok(PageJson));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri(HorizonUri + "/") };
        using var server = new Server(HorizonUri, httpClient);

        // Act
        var firstPage = await server.Transactions.Execute<Page<TransactionResponse>>(
            new Uri("transactions?limit=2", UriKind.Relative));
        await firstPage.NextPage()!;

        // Assert
        Assert.AreEqual(2, handler.CallCount);
        Assert.AreEqual(HorizonUri + "/transactions?limit=2", handler.Requests[0].RequestUri!.AbsoluteUri);
        Assert.AreEqual(NextHref, handler.Requests[1].RequestUri!.AbsoluteUri);
    }

    /// <summary>
    ///     Verifies that a page whose client was disposed before paging on (as a <see cref="Server" /> does with a
    ///     client it created) still pages, as it did in 17.0.0: NextPage follows the link with a new client instead
    ///     of throwing <see cref="ObjectDisposedException" />, and the disposed client's handler sees no second
    ///     request. Unlike 17.0.0, the request stays on the origin the page was fetched from: the link names another
    ///     host over HTTPS, and the request reaches the loopback origin. The new client is the SDK's, so the test is
    ///     inconclusive when 127.0.0.1 would go through a proxy.
    /// </summary>
    [TestMethod]
    public async Task NextPage_AfterFetchingClientDisposed_FollowsOnOriginWithNewHttpClient()
    {
        // Arrange
        using var loopback = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, OkResponse(PageJson), cancellationToken));
        LoopbackProxy.SkipIfProxied(new Uri($"http://127.0.0.1:{loopback.Port}/"));
        var handler = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok(PageJson));
        var httpClient = new HttpClient(handler);
        var link = new Link<Page<TransactionResponse>> { Href = $"http://127.0.0.1:{loopback.Port}/transactions" };
        var page = await link.Follow(httpClient);
        httpClient.Dispose();

        // Act
        var nextPage = await page.NextPage()!;

        // Assert
        Assert.AreEqual(1, handler.CallCount);
        Assert.AreEqual("GET /transactions?cursor=200&limit=2&order=asc HTTP/1.1", loopback.Requests.Single());
        Assert.IsNotNull(nextPage.Links);
    }

    /// <summary>
    ///     Verifies that the fallback for a disposed client resolves a relative href against the origin the page was
    ///     fetched from, as the fetching client does, instead of failing with the href parsed as a file URI (as
    ///     <see cref="Link{TResponse}.Follow()" /> does on Unix). The new client is the SDK's, so the test is
    ///     inconclusive when 127.0.0.1 would go through a proxy.
    /// </summary>
    [TestMethod]
    public async Task NextPage_AfterFetchingClientDisposedWithRelativeHref_FollowsOnOrigin()
    {
        // Arrange
        using var loopback = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, OkResponse(PageJson), cancellationToken));
        LoopbackProxy.SkipIfProxied(new Uri($"http://127.0.0.1:{loopback.Port}/"));
        var json = PageJsonWithLinks("/transactions?cursor=200", PrevHref);
        var handler = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok(json));
        var httpClient = new HttpClient(handler);
        var link = new Link<Page<TransactionResponse>> { Href = $"http://127.0.0.1:{loopback.Port}/transactions" };
        var page = await link.Follow(httpClient);
        httpClient.Dispose();

        // Act
        var nextPage = await page.NextPage()!;

        // Assert
        Assert.AreEqual(1, handler.CallCount);
        Assert.AreEqual("GET /transactions?cursor=200 HTTP/1.1", loopback.Requests.Single());
        Assert.IsNotNull(nextPage.Links);
    }

    /// <summary>
    ///     Verifies the case the fallback exists for: a page returned from a disposed <see cref="Server" /> that
    ///     created its own client. That client is a <see cref="DefaultStellarSdkHttpClient" />, whose disposal names
    ///     its own type rather than <see cref="HttpClient" />, so this pins the fallback's filter to the client's
    ///     runtime type. The server's client uses the default proxy, so the test is inconclusive when 127.0.0.1 would
    ///     go through a proxy.
    /// </summary>
    [TestMethod]
    public async Task NextPage_AfterServerDisposed_FollowsOnOriginWithNewHttpClient()
    {
        // Arrange
        using var loopback = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, OkResponse(PageJson), cancellationToken));
        LoopbackProxy.SkipIfProxied(new Uri($"http://127.0.0.1:{loopback.Port}/"));
        var server = new Server($"http://127.0.0.1:{loopback.Port}/", "bearer-token");
        var page = await server.Transactions.Execute();
        server.Dispose();

        // Act
        var nextPage = await page.NextPage()!;

        // Assert
        Assert.AreEqual(2, loopback.Requests.Count);
        Assert.AreEqual("GET /transactions HTTP/1.1", loopback.Requests.First());
        Assert.AreEqual("GET /transactions?cursor=200&limit=2&order=asc HTTP/1.1", loopback.Requests.Last());
        Assert.IsNotNull(nextPage.Links);
    }

    /// <summary>
    ///     Verifies that the fallback to a new client is only for the fetching client's own disposal: when the client
    ///     is alive and something in its handler chain throws <see cref="ObjectDisposedException" />, NextPage
    ///     surfaces that exception instead of sending the request again, without the client's configuration, to the
    ///     link's href as it is.
    /// </summary>
    [TestMethod]
    public async Task NextPage_HandlerThrowsObjectDisposedOnLiveClient_ThrowsWithoutFollowingWithNewHttpClient()
    {
        // Arrange
        using var loopback = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, OkResponse(PageJson), cancellationToken));
        var json = PageJsonWithLinks($"http://127.0.0.1:{loopback.Port}/transactions?cursor=200", PrevHref);
        var handler = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok(json));
        using var httpClient = new HttpClient(new ThrowDisposedAfterFirstHandler(handler));
        var link = new Link<Page<TransactionResponse>> { Href = SelfHref };
        var page = await link.Follow(httpClient);

        // Act
        var exception = await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => page.NextPage()!);

        // Assert
        Assert.AreEqual("TokenProvider", exception.ObjectName);
        Assert.AreEqual(1, handler.CallCount);
        Assert.AreEqual(0, loopback.Requests.Count);
    }

    /// <summary>
    ///     Verifies that the fallback asks the fetching client whether it is disposed rather than matching the
    ///     exception's ObjectName: a live plain <see cref="HttpClient" /> whose handler calls another, disposed
    ///     <see cref="HttpClient" /> (as a token handler with its own client would) gets an
    ///     <see cref="ObjectDisposedException" /> naming <c>System.Net.Http.HttpClient</c>, the same name the fetching
    ///     client's own disposal gives, and NextPage must surface it instead of sending the request again without the
    ///     client's configuration.
    /// </summary>
    [TestMethod]
    public async Task NextPage_HandlerUsesOtherDisposedHttpClient_ThrowsWithoutFollowingWithNewHttpClient()
    {
        // Arrange
        using var loopback = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, OkResponse(PageJson), cancellationToken));
        var json = PageJsonWithLinks($"http://127.0.0.1:{loopback.Port}/transactions?cursor=200", PrevHref);
        var handler = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok(json));
        var tokenClient = new HttpClient();
        tokenClient.Dispose();
        using var httpClient = new HttpClient(new UseClientAfterFirstHandler(handler, tokenClient));
        var link = new Link<Page<TransactionResponse>> { Href = SelfHref };
        var page = await link.Follow(httpClient);

        // Act
        var exception = await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => page.NextPage()!);

        // Assert
        Assert.AreEqual(typeof(HttpClient).FullName, exception.ObjectName);
        Assert.AreEqual(1, handler.CallCount);
        Assert.AreEqual(0, loopback.Requests.Count);
    }

    /// <summary>
    ///     Verifies that a page the SDK did not fetch (here, deserialized directly) has no client to reuse and
    ///     still follows its link, as it is, with a new client: the request reaches the loopback server the link
    ///     names, over a real <see cref="HttpClient" />. The SDK creates that client, so the test cannot turn its
    ///     proxy off, and it is inconclusive when 127.0.0.1 would go through a proxy.
    /// </summary>
    [TestMethod]
    public async Task NextPage_OnPageNotFetchedBySdk_FollowsWithNewHttpClient()
    {
        // Arrange
        using var loopback = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, OkResponse(PageJson), cancellationToken));
        LoopbackProxy.SkipIfProxied(new Uri($"http://127.0.0.1:{loopback.Port}/"));
        var json = PageJsonWithLinks($"http://127.0.0.1:{loopback.Port}/transactions?cursor=200", PrevHref);
        var page = JsonSerializer.Deserialize<Page<TransactionResponse>>(json, JsonOptions.DefaultOptions)!;

        // Act
        var nextPage = await page.NextPage()!;

        // Assert
        Assert.AreEqual("GET /transactions?cursor=200 HTTP/1.1", loopback.Requests.Single());
        Assert.IsNotNull(nextPage.Links);
    }

    /// <summary>
    ///     Verifies that the origin a page's follows go to is the one the request was sent to, not the one a
    ///     redirect took it to: with a real handler following a 302 from the configured server to another server,
    ///     NextPage still goes to the configured server, so a redirect cannot move the client's credentials. Its
    ///     handler does not use a proxy, so the requests reach the loopback servers whatever the environment says.
    /// </summary>
    [TestMethod]
    public async Task NextPage_AfterRedirectOnFirstRequest_StaysOnRequestedOrigin()
    {
        // Arrange: the other server's page links to the other server itself.
        LoopbackHttpServer? other = null;
        using var otherServer = other = new LoopbackHttpServer((_, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream,
                OkResponse(PageJsonWithLinks($"http://127.0.0.1:{other!.Port}/transactions?cursor=200", PrevHref)),
                cancellationToken));
        using var configured = new LoopbackHttpServer((requestLine, stream, cancellationToken) =>
            LoopbackHttpServer.WriteAsync(stream, requestLine.StartsWith("GET /transactions?cursor=200")
                ? OkResponse(PageJson)
                : RedirectResponse($"http://127.0.0.1:{otherServer.Port}/transactions"), cancellationToken));
        using var httpClient = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var server = new Server($"http://127.0.0.1:{configured.Port}", httpClient);

        // Act
        var firstPage = await server.Transactions.Execute();
        await firstPage.NextPage()!;

        // Assert
        CollectionAssert.AreEqual(
            new[] { "GET /transactions HTTP/1.1", "GET /transactions?cursor=200 HTTP/1.1" },
            configured.Requests.ToArray());
        CollectionAssert.AreEqual(new[] { "GET /transactions HTTP/1.1" }, otherServer.Requests.ToArray());
    }

    /// <summary>A raw HTTP/1.1 200 response carrying <paramref name="body" /> as JSON.</summary>
    private static string OkResponse(string body)
    {
        return "HTTP/1.1 200 OK\r\nContent-Type: application/hal+json; charset=utf-8\r\n" +
               $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
    }

    /// <summary>A raw HTTP/1.1 302 response pointing at <paramref name="location" />.</summary>
    private static string RedirectResponse(string location)
    {
        return $"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
    }

    private static string PageJsonWithLinks(string nextHref, string prevHref)
    {
        return $$"""
                 {
                   "_links": {
                     "self": { "href": "{{SelfHref}}" },
                     "next": { "href": "{{nextHref}}" },
                     "prev": { "href": "{{prevHref}}" }
                   },
                   "_embedded": { "records": [] }
                 }
                 """;
    }

    /// <summary>Holds every request until <c>gate</c> completes, then passes it on.</summary>
    private sealed class GatedHandler(Task gate) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await gate;
            return await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>
    ///     Passes the first request on, then throws <see cref="ObjectDisposedException" /> for a disposed component
    ///     other than the client, as a disposed token provider or resilience pipeline in the chain would.
    /// </summary>
    private sealed class ThrowDisposedAfterFirstHandler(HttpMessageHandler innerHandler)
        : DelegatingHandler(innerHandler)
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) > 1)
            {
                throw new ObjectDisposedException("TokenProvider");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>
    ///     Passes the first request on, then calls <paramref name="otherClient" /> before passing each later one on,
    ///     as a handler that fetches a token with its own client would.
    /// </summary>
    private sealed class UseClientAfterFirstHandler(HttpMessageHandler innerHandler, HttpClient otherClient)
        : DelegatingHandler(innerHandler)
    {
        private int _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) > 1)
            {
                await otherClient.GetStringAsync("http://127.0.0.1:1/token", cancellationToken);
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }
}
