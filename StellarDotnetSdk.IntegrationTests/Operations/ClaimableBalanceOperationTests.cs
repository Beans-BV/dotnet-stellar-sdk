using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Claimants;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Responses.Results;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(90_000)]
public class ClaimableBalanceOperationTests : OperationsTestBase
{
    [Test]
    public async Task ClaimableBalance_CreateThenClaim_DeliversTheAsset()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var claimant = accounts[1];
        var asset = Asset.CreateNonNativeAsset("CLAIM", issuer.AccountId);

        // Claimable now: (within an hour) AND NOT (within zero seconds of creation).
        var predicate = new ClaimPredicateAnd(
            new ClaimPredicateBeforeRelativeTime(3600L),
            new ClaimPredicateNot(new ClaimPredicateBeforeRelativeTime(0L)));
        var balanceId = await CreateClaimableBalanceAsync(issuer, asset, "42.5", new Claimant(claimant, predicate));

        var balance = await Server.ClaimableBalances.ClaimableBalance(balanceId);
        decimal.Parse(balance.Amount, CultureInfo.InvariantCulture).Should().Be(42.5m);
        balance.Claimants.Single().Predicate.ToClaimPredicate().Should().BeOfType<ClaimPredicateAnd>();

        // Only the claim needs a trustline; creating the balance did not.
        await SubmitAsync(claimant,
            new ChangeTrustOperation(asset, "1000"),
            new ClaimClaimableBalanceOperation(balanceId));

        (await AssetBalanceAsync(claimant, asset)).Should().Be(42.5m);
        await ClaimableBalanceShouldBeGoneAsync(balanceId, "a claimed balance is removed");
    }

    [Test]
    public async Task ClaimableBalance_IdFromTheTransactionResult_CanBeLookedUpInHorizon()
    {
        var creator = await CreateFundedAccountAsync();
        var created = await SubmitAsync(creator, new CreateClaimableBalanceOperation(
            new AssetTypeNative(), "5", new[] { new Claimant(creator, new ClaimPredicateUnconditional()) }));
        var balanceId = OperationResultAt<CreateClaimableBalanceSuccess>(created, 0).BalanceId;

        var balance = await Server.ClaimableBalances.ClaimableBalance(balanceId);

        balance.Id.Should().BeEquivalentTo(balanceId, "the SDK returns uppercase hex and Horizon lowercase");
        balance.Sponsor.Should().Be(creator.AccountId);
    }
}
