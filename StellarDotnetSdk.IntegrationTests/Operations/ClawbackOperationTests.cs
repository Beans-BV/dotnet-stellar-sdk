using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Claimants;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(120_000)]
public class ClawbackOperationTests : OperationsTestBase
{
    [Test]
    public async Task Clawback_BurnsPartOfTheHoldersBalance()
    {
        var (issuer, holder, asset) = await IssueClawbackEnabledAssetAsync();

        await SubmitAsync(issuer, new ClawbackOperation(asset, "40", holder));

        (await AssetBalanceAsync(holder, asset)).Should().Be(60m);
    }

    [Test]
    public async Task ClawbackClaimableBalance_RemovesTheBalance()
    {
        var (issuer, holder, asset) = await IssueClawbackEnabledAssetAsync();
        var balanceId = await CreateClaimableBalanceAsync(
            holder, asset, "30", new Claimant(holder, new ClaimPredicateUnconditional()));

        await SubmitAsync(issuer, new ClawbackClaimableBalanceOperation(balanceId));

        await ClaimableBalanceShouldBeGoneAsync(balanceId, "the balance was clawed back");
        (await AssetBalanceAsync(holder, asset)).Should().Be(70m, "the clawed back amount is burned, not returned");
    }

    /// <summary>Issues 100 CLAW to a fresh holder, from an issuer that enabled clawback first.</summary>
    private async Task<(KeyPair Issuer, KeyPair Holder, Asset Asset)> IssueClawbackEnabledAssetAsync()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var holder = accounts[1];
        var asset = Asset.CreateNonNativeAsset("CLAW", issuer.AccountId);

        // AUTH_REVOCABLE | AUTH_CLAWBACK_ENABLED. Only trustlines created afterwards can be clawed back from.
        await SubmitAsync(issuer, new[] { holder },
            new SetOptionsOperation().SetSetFlags(2 | 8),
            new ChangeTrustOperation(asset, "1000", holder),
            new PaymentOperation(holder, asset, "100"));
        return (issuer, holder, asset);
    }
}
