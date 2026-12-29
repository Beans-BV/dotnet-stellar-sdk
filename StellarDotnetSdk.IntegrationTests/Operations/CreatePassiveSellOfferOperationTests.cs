using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(120_000)]
public class CreatePassiveSellOfferOperationTests : OperationsTestBase
{
    [Test]
    public async Task CreatePassiveSellOffer_AtEqualPrice_RestsWithoutCrossing()
    {
        // The passive seller doesn't depend on the market, so fund it while the market is set up.
        var funding = CreateFundedAccountAsync();
        // The market maker sells 1000 PATH for XLM at 1:1.
        var market = await SetUpXlmToAssetMarketAsync();
        var passiveSeller = await funding;
        var native = new AssetTypeNative();

        // The mirror offer at the same price. A regular offer would trade immediately; a passive one must not.
        await SubmitAsync(passiveSeller,
            new ChangeTrustOperation(market.Asset, "1000"),
            new CreatePassiveSellOfferOperation(native, market.Asset, "25", "1"));

        var offers = await Server.Offers.ForAccount(passiveSeller.AccountId).Execute();
        var offer = offers.Records.Should().ContainSingle().Subject;
        offer.Selling.Should().Be(native);
        offer.Buying.Should().Be(market.Asset);
        decimal.Parse(offer.Amount, CultureInfo.InvariantCulture).Should().Be(25m, "nothing should have traded");
        decimal.Parse(offer.Price, CultureInfo.InvariantCulture).Should().Be(1m);

        var makerOffers = await Server.Offers.ForAccount(market.MarketMaker.AccountId).Execute();
        decimal.Parse(makerOffers.Records.Single().Amount, CultureInfo.InvariantCulture).Should().Be(1000m);
    }
}
