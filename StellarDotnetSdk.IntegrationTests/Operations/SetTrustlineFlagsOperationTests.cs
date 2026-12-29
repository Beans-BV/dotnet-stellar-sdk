using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Responses;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(90_000)]
public class SetTrustlineFlagsOperationTests : OperationsTestBase
{
    // TrustLineFlags in the network's XDR.
    private const uint Authorized = 1;
    private const uint AuthorizedToMaintainLiabilities = 2;

    [Test]
    public async Task SetTrustlineFlags_AuthorizesDowngradesAndRevokes()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var holder = accounts[1];
        var asset = Asset.CreateNonNativeAsset("AUTH", issuer.AccountId);
        // AUTH_REQUIRED | AUTH_REVOCABLE: new trustlines start unauthorized.
        await SubmitAsync(issuer, new[] { holder },
            new SetOptionsOperation().SetSetFlags(1 | 2),
            new ChangeTrustOperation(asset, "1000", holder));
        (await TrustlineAsync(holder)).IsAuthorized.Should().NotBe(true);

        await SubmitAsync(issuer, new SetTrustlineFlagsOperation(asset, holder, Authorized, 0));
        (await TrustlineAsync(holder)).IsAuthorized.Should().BeTrue();

        await SubmitAsync(issuer,
            new SetTrustlineFlagsOperation(asset, holder, AuthorizedToMaintainLiabilities, Authorized));
        var downgraded = await TrustlineAsync(holder);
        downgraded.IsAuthorized.Should().NotBe(true);
        downgraded.IsAuthorizedToMaintainLiabilities.Should().BeTrue();

        await SubmitAsync(issuer, new SetTrustlineFlagsOperation(asset, holder, 0, AuthorizedToMaintainLiabilities));
        var revoked = await TrustlineAsync(holder);
        revoked.IsAuthorized.Should().NotBe(true);
        revoked.IsAuthorizedToMaintainLiabilities.Should().NotBe(true);
    }

    private async Task<Balance> TrustlineAsync(KeyPair holder)
    {
        return (await LoadAccountAsync(holder)).Balances.Single(b => b.AssetCode == "AUTH");
    }
}
