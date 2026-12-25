using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.LiquidityPool;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Responses.Effects;
using LiquidityPoolType = StellarDotnetSdk.Xdr.LiquidityPoolType;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

/// <summary>
///     Queries one native/asset constant-product pool created once per fixture. A pool exists on-chain
///     as soon as an account holds a pool-share trustline for it, so no deposit is needed.
/// </summary>
[TestFixture]
[CancelAfter(90_000)]
public class LiquidityPoolsRequestBuilderTests : OperationsTestBase
{
    [OneTimeSetUp]
    public async Task ProvisionPoolAsync()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var issuer = accounts[0];
        var holder = accounts[1];
        _asset = Asset.CreateNonNativeAsset("POOL", issuer.AccountId);

        // Native sorts before every credit asset, so it is asset A.
        var poolShare = new LiquidityPoolShareChangeTrustAsset(
            new AssetTypeNative(), _asset, LiquidityPoolParameters.Fee);
        _poolId = poolShare.GetLiquidityPoolId();

        // A pool-share trustline needs a trustline to each non-native reserve asset first.
        await SubmitAsync(holder,
            new ChangeTrustOperation(_asset, "1000"),
            new ChangeTrustOperation(poolShare));
    }

    private Asset _asset = null!;
    private LiquidityPoolId _poolId = null!;

    [Test]
    public async Task LiquidityPool_ById_ReturnsEmptyConstantProductPool()
    {
        var pool = await Server.LiquidityPools.LiquidityPool(_poolId);

        pool.Id.Should().Be(_poolId, "Horizon's pool id must match the id the SDK derives from the parameters");
        pool.Type.Should().Be(LiquidityPoolType.LiquidityPoolTypeEnum.LIQUIDITY_POOL_CONSTANT_PRODUCT);
        pool.FeeBp.Should().Be(LiquidityPoolParameters.Fee);
        pool.TotalTrustlines.Should().Be("1");
        decimal.Parse(pool.TotalShares, CultureInfo.InvariantCulture).Should().Be(0m);
        pool.Reserves.Select(r => r.Asset).Should().Equal(new AssetTypeNative(), _asset);
        pool.Reserves.Should().OnlyContain(r => decimal.Parse(r.Amount, CultureInfo.InvariantCulture) == 0m);
        pool.LastModifiedLedger.Should().BeGreaterThan(0);
    }

    [Test]
    public async Task LiquidityPools_ForReserves_FindsThePool()
    {
        var page = await Server.LiquidityPools
            .ForReserves(new AssetTypeNative().CanonicalName(), _asset.CanonicalName())
            .Execute();

        // The asset's issuer is fresh, so this is the only pool holding it.
        page.Records.Should().ContainSingle().Which.Id.Should().Be(_poolId);
    }

    [Test]
    public async Task Effects_ForLiquidityPool_IncludePoolCreation()
    {
        var effects = await Server.Effects.ForLiquidityPool(_poolId).Execute();

        effects.Records.Should().ContainSingle(e => e is LiquidityPoolCreatedEffectResponse);
    }
}