using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Requests;
using StellarDotnetSdk.Responses;
using StellarDotnetSdk.Responses.Results;
using StellarDotnetSdk.Transactions;
using Claimant = StellarDotnetSdk.Claimants.Claimant;

namespace StellarDotnetSdk.IntegrationTests.Infrastructure;

/// <summary>
///     Base for classic-operation integration tests. Adds a submit-and-assert helper on top of
///     <see cref="IntegrationTestBase" /> so fixtures don't repeat the
///     load-account → build → sign → submit → assert cycle, plus a shared orderbook scaffold
///     used by the path-payment and DEX query fixtures.
/// </summary>
public abstract class OperationsTestBase : IntegrationTestBase
{
    /// <summary>
    ///     Loads <paramref name="source" />'s current account, builds a transaction from
    ///     <paramref name="operations" />, signs it with <paramref name="source" />, submits it,
    ///     asserts success, and returns the response. A transient Horizon error while submitting is reported
    ///     <see cref="Assert.Inconclusive(string)" />; a rejected transaction stays a failure.
    /// </summary>
    protected Task<SubmitTransactionResponse> SubmitAsync(KeyPair source, params Operation[] operations)
    {
        return SubmitAsync(source, Array.Empty<KeyPair>(), operations);
    }

    /// <summary>
    ///     As <see cref="SubmitAsync(KeyPair, Operation[])" />, also signing with
    ///     <paramref name="additionalSigners" />, for transactions whose operations have other source accounts.
    /// </summary>
    protected async Task<SubmitTransactionResponse> SubmitAsync(KeyPair source, KeyPair[] additionalSigners,
        params Operation[] operations)
    {
        var response = await SubmitExpectingAnyOutcomeAsync(source, additionalSigners, operations);
        response.IsSuccess.Should().BeTrue("transaction should be accepted by Testnet");
        return response;
    }

    /// <summary>
    ///     Builds, signs and submits like <see cref="SubmitAsync(KeyPair, KeyPair[], Operation[])" />, but returns the
    ///     response without asserting success, for tests that expect the network to reject the transaction.
    /// </summary>
    protected async Task<SubmitTransactionResponse> SubmitExpectingAnyOutcomeAsync(KeyPair source,
        KeyPair[] additionalSigners, params Operation[] operations)
    {
        var sourceAccount = await LoadAccountAsync(source);
        var builder = new TransactionBuilder(sourceAccount);
        foreach (var operation in operations)
        {
            builder.AddOperation(operation);
        }

        var tx = builder.Build();
        tx.Sign(source);
        foreach (var signer in additionalSigners)
        {
            tx.Sign(signer);
        }

        SubmitTransactionResponse? response = null;
        try
        {
            response = await Server.SubmitTransaction(tx);
        }
        catch (Exception ex) when (IsTransientBackendError(ex))
        {
            Assert.Inconclusive(
                $"Horizon did not complete the transaction submission (outage or congestion, not an SDK " +
                $"regression). {ex.GetType().Name}: {ex.Message}");
        }

        response.Should().NotBeNull();
        return response!;
    }

    /// <summary>The result of the operation at <paramref name="index" /> in a successful transaction.</summary>
    protected static T OperationResultAt<T>(SubmitTransactionResponse response, int index) where T : OperationResult
    {
        return response.Result.Should().BeOfType<TransactionResultSuccess>().Subject
            .Results[index].Should().BeOfType<T>().Subject;
    }

    /// <summary>How much of <paramref name="asset" /> (native or issued) <paramref name="holder" /> has.</summary>
    protected async Task<decimal> AssetBalanceAsync(KeyPair holder, Asset asset)
    {
        var account = await LoadAccountAsync(holder);
        return decimal.Parse(account.Balances.Single(b => asset.Equals(b.Asset)).BalanceString,
            CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Creates a claimable balance from <paramref name="creator" /> and returns its id as Horizon lists it.
    ///     <paramref name="creator" /> must sponsor no other balance.
    /// </summary>
    protected async Task<string> CreateClaimableBalanceAsync(KeyPair creator, Asset asset, string amount,
        Claimant claimant)
    {
        await SubmitAsync(creator, new CreateClaimableBalanceOperation(asset, amount, new[] { claimant }));
        var page = await Server.ClaimableBalances.ForSponsor(creator).Execute();
        return page.Records.Should().ContainSingle().Subject.Id;
    }

    /// <summary>Asserts that Horizon answers 404 for a claimable balance that used to exist.</summary>
    protected async Task ClaimableBalanceShouldBeGoneAsync(string balanceId, string because)
    {
        var load = () => Server.ClaimableBalances.ClaimableBalance(balanceId);
        (await load.Should().ThrowAsync<HttpResponseException>(because)).Which.StatusCode.Should().Be(404);
    }

    /// <summary>
    ///     Provisions an XLM→asset market on a fresh issuer: a market maker trusts the asset, receives
    ///     1000 of it, and rests a sell offer (selling the asset for native XLM at 1:1). A sender paying
    ///     XLM can then deliver the asset to any destination that trusts it. Returns the issued asset, the
    ///     market maker and the id of the resting sell offer, for tests that query the market afterwards.
    /// </summary>
    protected async Task<XlmToAssetMarket> SetUpXlmToAssetMarketAsync()
    {
        // The issuer and market maker are independent; fund them concurrently to halve setup latency.
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var marketMaker = accounts[1];
        var asset = Asset.CreateNonNativeAsset("PATH", issuer.AccountId);

        await SubmitAsync(marketMaker, new ChangeTrustOperation(asset, "1000000"));
        await SubmitAsync(issuer, new PaymentOperation(marketMaker, asset, "1000"));
        var offer = await SubmitAsync(marketMaker,
            new ManageSellOfferOperation(asset, new AssetTypeNative(), "1000", "1", 0));

        var offerId = offer.GetOfferIdFromResult(0);
        offerId.Should().NotBeNull("the sell offer should rest on the book");
        return new XlmToAssetMarket(asset, marketMaker, offerId!.Value);
    }

    /// <summary>
    ///     An XLM→asset market: <see cref="MarketMaker" /> rests offer <see cref="OfferId" />, selling 1000
    ///     <see cref="Asset" /> for native XLM at 1:1.
    /// </summary>
    protected sealed record XlmToAssetMarket(Asset Asset, KeyPair MarketMaker, long OfferId);
}