using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Claimants;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.LedgerKeys;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(120_000)]
public class SponsorshipOperationTests : OperationsTestBase
{
    [Test]
    public async Task Sponsorship_OfNewAccount_CoversItsReserveUntilRevoked()
    {
        var sponsor = await CreateFundedAccountAsync();
        var sponsored = KeyPair.Random();

        // An account with no XLM at all can only exist while another account sponsors its reserve.
        await SubmitAsync(sponsor, new[] { sponsored },
            new BeginSponsoringFutureReservesOperation(sponsored),
            new CreateAccountOperation(sponsored, "0"),
            new EndSponsoringFutureReservesOperation(sponsored));
        await ShouldSponsorAsync(sponsor, sponsored, 2, "an account entry counts as two reserves");

        // Revoking hands the reserve back to the account, which must be able to pay it by then.
        await SubmitAsync(sponsor,
            new PaymentOperation(sponsored, new AssetTypeNative(), "10"),
            new RevokeLedgerEntrySponsorshipOperation(LedgerKey.Account(sponsored)));
        await ShouldSponsorAsync(sponsor, sponsored, 0, "the account sponsorship was revoked");
    }

    [Test]
    public async Task Sponsorship_OfSubentries_IsRevokedOneByOne()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var sponsor = accounts[0];
        var sponsored = accounts[1];
        var asset = Asset.CreateNonNativeAsset("SPON", sponsor.AccountId);
        var extraSigner = KeyPair.Random();

        await SubmitAsync(sponsor, new[] { sponsored },
            new BeginSponsoringFutureReservesOperation(sponsored),
            new ChangeTrustOperation(asset, "1000", sponsored),
            new ManageDataOperation("sponsored", "yes", sponsored),
            new SetOptionsOperation(sponsored).SetSigner(extraSigner.AccountId, 1),
            new EndSponsoringFutureReservesOperation(sponsored));
        await ShouldSponsorAsync(sponsor, sponsored, 3, "a trustline, a data entry and a signer are sponsored");

        await SubmitAsync(sponsor,
            new RevokeLedgerEntrySponsorshipOperation(
                LedgerKey.Trustline(sponsored, TrustlineAsset.Create(asset))));
        await ShouldSponsorAsync(sponsor, sponsored, 2, "the trustline sponsorship was revoked");

        await SubmitAsync(sponsor,
            new RevokeLedgerEntrySponsorshipOperation(LedgerKey.Data(sponsored, "sponsored")));
        await ShouldSponsorAsync(sponsor, sponsored, 1, "the data entry sponsorship was revoked");

        await SubmitAsync(sponsor, new RevokeSignerSponsorshipOperation(sponsored, extraSigner.AccountId));
        await ShouldSponsorAsync(sponsor, sponsored, 0, "the signer sponsorship was revoked");
        (await LoadAccountAsync(sponsored)).SubentryCount.Should().Be(3, "revoking a sponsorship keeps the entries");
    }

    [Test]
    public async Task RevokeSponsorship_InsideSponsoringBlock_TransfersClaimableBalanceToNewSponsor()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var first = accounts[0];
        var second = accounts[1];
        var balanceId = await CreateClaimableBalanceAsync(
            first, new AssetTypeNative(), "5", new Claimant(first, new ClaimPredicateUnconditional()));

        await SubmitAsync(second, new[] { first },
            new BeginSponsoringFutureReservesOperation(first),
            new RevokeLedgerEntrySponsorshipOperation(LedgerKey.ClaimableBalance(balanceId), first),
            new EndSponsoringFutureReservesOperation(first));

        (await Server.ClaimableBalances.ClaimableBalance(balanceId)).Sponsor.Should().Be(second.AccountId);
    }

    private async Task ShouldSponsorAsync(KeyPair sponsor, KeyPair sponsored, int reserves, string because)
    {
        (await LoadAccountAsync(sponsored)).NumberSponsored.Should().Be(reserves, because);
        (await LoadAccountAsync(sponsor)).NumberSponsoring.Should().Be(reserves, because);
    }
}
