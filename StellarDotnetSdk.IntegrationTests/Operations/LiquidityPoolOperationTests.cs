using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.LiquidityPool;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(120_000)]
public class LiquidityPoolOperationTests : OperationsTestBase
{
    [Test]
    public async Task LiquidityPool_DepositThenWithdraw_MovesReservesAndShares()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var provider = accounts[1];
        var asset = Asset.CreateNonNativeAsset("POOL", issuer.AccountId);
        var poolShare = new LiquidityPoolShareChangeTrustAsset(
            new AssetTypeNative(), asset, LiquidityPoolParameters.Fee);
        var poolId = poolShare.GetLiquidityPoolId();
        await SubmitAsync(issuer, new[] { provider },
            new ChangeTrustOperation(asset, "1000", provider),
            new ChangeTrustOperation(poolShare, sourceAccount: provider),
            new PaymentOperation(provider, asset, "500"));

        // The first deposit sets the price: 100 XLM and 400 POOL, so sqrt(100 * 400) = 200 shares.
        await SubmitAsync(provider, new LiquidityPoolDepositOperation(
            poolId, "100", "400", Price.FromString("0.25"), Price.FromString("0.25")));
        await ShouldHoldAsync(poolId, provider, 100m, 400m, 200m);

        // A quarter of the shares returns a quarter of each reserve.
        await SubmitAsync(provider, new LiquidityPoolWithdrawOperation(poolId, "50", "25", "100"));
        await ShouldHoldAsync(poolId, provider, 75m, 300m, 150m);

        (await AssetBalanceAsync(provider, asset)).Should().Be(200m);
    }

    private async Task ShouldHoldAsync(LiquidityPoolId poolId, KeyPair provider, decimal native, decimal asset,
        decimal shares)
    {
        var pool = await Server.LiquidityPools.LiquidityPool(poolId);
        pool.Reserves.Select(r => decimal.Parse(r.Amount, CultureInfo.InvariantCulture)).Should().Equal(native, asset);
        decimal.Parse(pool.TotalShares, CultureInfo.InvariantCulture).Should().Be(shares);

        var account = await LoadAccountAsync(provider);
        var held = account.Balances.Single(b => b.LiquidityPoolId != null);
        held.LiquidityPoolId.Should().Be(poolId.ToString());
        decimal.Parse(held.BalanceString, CultureInfo.InvariantCulture).Should().Be(shares);
    }
}
