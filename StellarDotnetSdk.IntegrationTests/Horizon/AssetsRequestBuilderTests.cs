using System.Globalization;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

[TestFixture]
[CancelAfter(90_000)]
public class AssetsRequestBuilderTests : OperationsTestBase
{
    [Test]
    public async Task Assets_ByCodeAndIssuer_ReturnsHolderStatistics()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var holder = accounts[1];
        var asset = Asset.CreateNonNativeAsset("ASSETS", issuer.AccountId);

        await SubmitAsync(holder, new ChangeTrustOperation(asset, "1000"));
        await SubmitAsync(issuer, new PaymentOperation(holder, asset, "250"));

        var page = await Server.Assets
            .AssetCode("ASSETS")
            .AssetIssuer(issuer.AccountId)
            .Execute();

        // The issuer is fresh, so this asset and every number about it belongs to this test.
        var record = page.Records.Should().ContainSingle().Subject;
        record.Asset.Should().Be(asset);
        record.AssetType.Should().Be("credit_alphanum12");
        record.AssetCode.Should().Be("ASSETS");
        record.AssetIssuer.Should().Be(issuer.AccountId);
        record.Accounts.Authorized.Should().Be(1);
        record.Accounts.Unauthorized.Should().Be(0);
        decimal.Parse(record.Balances.Authorized, CultureInfo.InvariantCulture).Should().Be(250m);
        record.NumClaimableBalances.Should().Be(0);
        record.NumLiquidityPools.Should().Be(0);
        record.Flags.AuthRequired.Should().BeFalse();
        record.PagingToken.Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task Assets_ByCode_PaginatesAcrossIssuers()
    {
        // Common Testnet code: many issuers have it, which is all this test needs (shape, not values).
        var firstPage = await Server.Assets.AssetCode("USDC").Limit(2).Execute();

        if (firstPage.Records.Count < 2)
        {
            Assert.Inconclusive("Fewer than two USDC issuers on Testnet right now; cannot exercise paging.");
        }
        firstPage.Records.Should().OnlyContain(a => a.AssetCode == "USDC" && a.AssetIssuer != null);

        var nextPage = await firstPage.NextPage()!;
        if (nextPage.Records.Count == 0)
        {
            Assert.Inconclusive("Only two USDC issuers on Testnet right now; there is no second page to check.");
        }
        nextPage.Records.Should().OnlyContain(a => a.AssetCode == "USDC");
        nextPage.Records.Should().NotContain(a => a.PagingToken == firstPage.Records[0].PagingToken ||
                                                  a.PagingToken == firstPage.Records[1].PagingToken);
    }
}