using System.Globalization;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Claimants;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

/// <summary>
///     Queries one native claimable balance, created once per fixture by a fresh sponsor for a fresh
///     claimant, through every <c>/claimable_balances</c> filter.
/// </summary>
[TestFixture]
[CancelAfter(90_000)]
public class ClaimableBalancesRequestBuilderTests : OperationsTestBase
{
    [OneTimeSetUp]
    public async Task ProvisionClaimableBalanceAsync()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        _sponsor = accounts[0];
        _claimant = accounts[1];

        await SubmitAsync(_sponsor, new CreateClaimableBalanceOperation(
            new AssetTypeNative(),
            "12.5",
            new[] { new Claimant(_claimant, new ClaimPredicateUnconditional()) }));
    }

    private KeyPair _sponsor = null!;
    private KeyPair _claimant = null!;

    [Test]
    public async Task ClaimableBalances_ForClaimantAndById_ReturnTheSameBalance()
    {
        var byClaimant = await Server.ClaimableBalances.ForClaimant(_claimant).Execute();
        var listed = byClaimant.Records.Should().ContainSingle().Subject;

        listed.Asset.Should().Be("native");
        decimal.Parse(listed.Amount, CultureInfo.InvariantCulture).Should().Be(12.5m);
        listed.Sponsor.Should().Be(_sponsor.AccountId, "the creator sponsors the entry's reserve");
        listed.Claimants.Should().ContainSingle().Which.Destination.Should().Be(_claimant.AccountId);
        listed.LastModifiedLedger.Should().BeGreaterThan(0);

        // Fetch by the id Horizon listed, which must be the same entry.
        var fetched = await Server.ClaimableBalances.ClaimableBalance(listed.Id);
        fetched.Id.Should().Be(listed.Id);
        fetched.Amount.Should().Be(listed.Amount);
        fetched.Claimants[0].Predicate.ToClaimPredicate().Should().BeOfType<ClaimPredicateUnconditional>();
    }

    [Test]
    public async Task ClaimableBalances_ForSponsorAndAsset_ContainTheBalance()
    {
        var bySponsor = await Server.ClaimableBalances.ForSponsor(_sponsor).Execute();
        var balance = bySponsor.Records.Should().ContainSingle().Subject;

        // Testnet has many native balances; narrow by sponsor too and expect exactly ours.
        var byAsset = await Server.ClaimableBalances
            .ForAsset(new AssetTypeNative())
            .ForSponsor(_sponsor)
            .Execute();
        byAsset.Records.Should().ContainSingle().Which.Id.Should().Be(balance.Id);

        // The sponsor alone already narrows to one balance, so show that the asset filter applies too.
        var byOtherAsset = await Server.ClaimableBalances
            .ForAsset(Asset.CreateNonNativeAsset("OTHER", _sponsor.AccountId))
            .ForSponsor(_sponsor)
            .Execute();
        byOtherAsset.Records.Should().BeEmpty("the sponsor's only balance is native");
    }
}