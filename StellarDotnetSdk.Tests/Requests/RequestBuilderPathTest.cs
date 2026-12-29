using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Exceptions;

namespace StellarDotnetSdk.Tests.Requests;

/// <summary>
///     Unit tests for how <see cref="StellarDotnetSdk.Requests.RequestBuilder{T}" /> puts ids into the URL path.
/// </summary>
[TestClass]
public class RequestBuilderPathTest
{
    private const string AccountId = "GAAZI4TCR3TY5OJHCTJC2A4QSY6CJWJH5IAJTGKIN2ER7LBNVKOCCWN7";

    private static readonly Dictionary<string, Func<Server, string, Task>> Lookups = new()
    {
        ["accounts/{0}"] = (server, id) => server.Accounts.Account(id),
        ["accounts/{0}/data/key"] = (server, id) => server.Accounts.AccountData(id, "key"),
        [$"accounts/{AccountId}/data/{{0}}"] = (server, id) => server.Accounts.AccountData(AccountId, id),
        ["claimable_balances/{0}"] = (server, id) => server.ClaimableBalances.ClaimableBalance(id),
        ["liquidity_pools/{0}"] = (server, id) => server.LiquidityPools.LiquidityPool(id),
        ["offers/{0}"] = (server, id) => server.Offers.Offer(id),
        ["transactions/{0}"] = (server, id) => server.Transactions.Transaction(id),
    };

    /// <summary>
    ///     Verifies that every single-resource lookup rejects an id that cannot be a path segment and sends no request.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    [DataRow(".")]
    [DataRow("..")]
    public async Task Lookup_WithIdThatIsNoPathSegment_ThrowsWithoutSendingRequest(string? id)
    {
        foreach (var (path, lookup) in Lookups)
        {
            // Arrange
            var handler = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok("null"));
            using var httpClient = new HttpClient(handler);
            using var server = new Server("https://horizon.example", httpClient);

            // Act & Assert
            await Assert.ThrowsExceptionAsync<ArgumentException>(() => lookup(server, id!), path);
            Assert.AreEqual(0, handler.CallCount, path);
        }
    }

    /// <summary>
    ///     Verifies that every single-resource lookup keeps an id with reserved characters in one path segment.
    /// </summary>
    [TestMethod]
    [DataRow("1/../../x", "1%2F..%2F..%2Fx")]
    [DataRow("../accounts", "..%2Faccounts")]
    [DataRow("a?b#c", "a%3Fb%23c")]
    [DataRow("a b", "a%20b")]
    [DataRow("100%", "100%25")]
    [DataRow("a%2Fb", "a%252Fb")]
    [DataRow("é", "%C3%A9")]
    [DataRow("config.memo_required", "config.memo_required")]
    public async Task Lookup_WithReservedCharacters_SendsOneEscapedSegment(string id, string expected)
    {
        foreach (var (path, lookup) in Lookups)
        {
            // Arrange
            var handler = new ScriptedHttpMessageHandler(ScriptedHttpMessageHandler.Ok("null"));
            using var httpClient = new HttpClient(handler);
            using var server = new Server("https://horizon.example/base", httpClient);

            // Act
            await Assert.ThrowsExceptionAsync<ClientProtocolException>(() => lookup(server, id), path);

            // Assert
            Assert.AreEqual(
                "https://horizon.example/base/" + string.Format(path, expected),
                handler.Requests[0].RequestUri!.AbsoluteUri);
        }
    }

    /// <summary>
    ///     Verifies that a filter by id also keeps the id in one path segment.
    /// </summary>
    [TestMethod]
    public void ForLiquidityPool_WithReservedCharacters_BuildsOneEscapedSegment()
    {
        // Arrange
        using var server = new Server("https://horizon.example");

        // Act
        var uri = server.Transactions.ForLiquidityPool("../accounts").Limit(5).BuildUri();

        // Assert
        Assert.AreEqual("https://horizon.example/liquidity_pools/..%2Faccounts/transactions?limit=5", uri.AbsoluteUri);
    }

    /// <summary>
    ///     Verifies that a rejected id leaves the builder as it was.
    /// </summary>
    [TestMethod]
    public void ForLiquidityPool_WithEmptyId_ThrowsAndKeepsBuilderUsable()
    {
        // Arrange
        using var server = new Server("https://horizon.example");
        var builder = server.Transactions;

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => builder.ForLiquidityPool(""));
        Assert.AreEqual("https://horizon.example/transactions", builder.BuildUri().AbsoluteUri);
        Assert.AreEqual(
            "https://horizon.example/liquidity_pools/abc/transactions",
            builder.ForLiquidityPool("abc").BuildUri().AbsoluteUri);
    }
}
