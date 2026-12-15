using System;
using System.Globalization;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

/// <summary>
///     Read-only DEX endpoints: offers, order book, trades, trade aggregations and strict-send/receive
///     paths. All of them query one market provisioned once per fixture, so the issued asset is unique to
///     this run and the assertions can be exact about it without depending on other Testnet traffic.
/// </summary>
[TestFixture]
[CancelAfter(120_000)]
public class DexQueryTests : OperationsTestBase
{
    [OneTimeSetUp]
    public async Task ProvisionMarketAsync()
    {
        // The taker doesn't depend on the market, so fund it while the market is set up.
        var taker = CreateFundedAccountAsync();
        _market = await SetUpXlmToAssetMarketAsync();
        _taker = await taker;

        // The taker buys 10 of the asset with XLM, crossing the maker's 1:1 offer: one trade, and the
        // maker's offer keeps resting with 990 left. Ops apply in order, so the trustline comes first.
        var buy = await SubmitAsync(_taker,
            new ChangeTrustOperation(_market.Asset, "1000000"),
            new ManageBuyOfferOperation(new AssetTypeNative(), _market.Asset, "10", "1", 0));
        _tradeLedger = buy.Ledger!.Value;
    }

    private XlmToAssetMarket _market = null!;
    private KeyPair _taker = null!;
    private long _tradeLedger;

    private string OfferId => _market.OfferId.ToString(CultureInfo.InvariantCulture);

    private static decimal Dec(string amount)
    {
        return decimal.Parse(amount, CultureInfo.InvariantCulture);
    }

    [Test]
    public async Task Offers_ById_ReturnsRestingOfferAfterPartialFill()
    {
        var offer = await Server.Offers.Offer(OfferId);

        offer.Seller.Should().Be(_market.MarketMaker.AccountId);
        offer.Selling.Should().Be(_market.Asset);
        offer.Buying.Should().Be(new AssetTypeNative());
        Dec(offer.Amount).Should().Be(990m, "the taker bought 10 of the 1000 on offer");
        offer.LastModifiedLedger.Should().BeGreaterThan(0);
    }

    [Test]
    public async Task Offers_FilteredBySellerAndAssets_ReturnOnlyTheMakersOffer()
    {
        var bySeller = await Server.Offers.WithSeller(_market.MarketMaker.AccountId).Execute();
        bySeller.Records.Should().ContainSingle().Which.Id.Should().Be(OfferId);

        // Nobody else sells this run's asset, so the asset-pair filter narrows to the same single offer.
        var byPair = await Server.Offers
            .WithSellingAsset(_market.Asset)
            .WithBuyingAsset(new AssetTypeNative())
            .Execute();
        byPair.Records.Should().ContainSingle()
            .Which.Seller.Should().Be(_market.MarketMaker.AccountId);

        // The selling asset alone already narrows to one offer, so show that the buying filter applies too.
        var byOtherPair = await Server.Offers
            .WithSellingAsset(_market.Asset)
            .WithBuyingAsset(Asset.CreateNonNativeAsset("OTHER", _market.MarketMaker.AccountId))
            .Execute();
        byOtherPair.Records.Should().BeEmpty("the maker's offer buys XLM");
    }

    [Test]
    public async Task OrderBook_ForAssetPair_ShowsRestingAskAndNoBids()
    {
        // Base = the asset being sold by asks; counter = what it is priced in.
        var book = await Server.OrderBook
            .SellingAsset(_market.Asset)
            .BuyingAsset(new AssetTypeNative())
            .Execute();

        book.OrderBookBase.Should().Be(_market.Asset);
        book.Counter.Should().Be(new AssetTypeNative());
        var ask = book.Asks.Should().ContainSingle().Subject;
        Dec(ask.Amount).Should().Be(990m);
        Dec(ask.Price).Should().Be(1m);
        book.Bids.Should().BeEmpty("the taker's buy offer filled completely and did not rest");
    }

    [Test]
    public async Task Trades_ForAccountAndOffer_ReturnTheCrossingTrade()
    {
        var byTaker = await Server.Trades.ForAccount(_taker.AccountId).Execute();
        var trade = byTaker.Records.Should().ContainSingle().Subject;

        trade.TradeType.Should().Be("orderbook");
        new[] { trade.BaseOfferId, trade.CounterOfferId }.Should().Contain(OfferId);
        new[] { trade.BaseAsset, trade.CounterAsset }.Should()
            .BeEquivalentTo(new Asset[] { _market.Asset, new AssetTypeNative() });
        // 10 of the asset traded at 1:1, so both legs are 10 whichever side Horizon picks as base.
        Dec(trade.BaseAmount).Should().Be(10m);
        Dec(trade.CounterAmount).Should().Be(10m);
        trade.LedgerCloseTime.Should().BeAfter(DateTimeOffset.UtcNow.AddHours(-1));

        var byOffer = await Server.Trades.ForOffer(OfferId).Execute();
        byOffer.Records.Should().ContainSingle().Which.Id.Should().Be(trade.Id);
    }

    [Test]
    public async Task Trades_ForAssetPair_ReturnTheCrossingTrade()
    {
        var trades = await Server.Trades
            .BaseAsset(_market.Asset)
            .CounterAsset(new AssetTypeNative())
            .Execute();

        var trade = trades.Records.Should().ContainSingle().Subject;
        trade.BaseAsset.Should().Be(_market.Asset);
        trade.CounterAsset.Should().Be(new AssetTypeNative());
        trade.BaseIsSeller.Should().BeTrue("the maker's resting offer sold the base asset");
    }

    [Test]
    public async Task TradeAggregations_OneMinuteBuckets_AggregateTheTrade()
    {
        // The ledger close time of the trade, floored to a whole minute, so the bucket is well defined.
        var ledger = await Server.Ledgers.Ledger(_tradeLedger);
        var closedAt = ledger.ClosedAt.ToUnixTimeMilliseconds();
        const long minute = 60_000;
        var start = closedAt / minute * minute;

        var aggregations = await Server.TradeAggregations
            .BaseAsset(_market.Asset)
            .CounterAsset(new AssetTypeNative())
            .StartTime(start - 10 * minute)
            .EndTime(start + 10 * minute)
            .Resolution(minute)
            .Execute();

        var bucket = aggregations.Records.Should().ContainSingle().Subject;
        long.Parse(bucket.Timestamp, CultureInfo.InvariantCulture).Should().Be(start);
        bucket.TradeCount.Should().Be("1");
        Dec(bucket.BaseVolume).Should().Be(10m);
        Dec(bucket.CounterVolume).Should().Be(10m);
        foreach (var price in new[] { bucket.Avg, bucket.High, bucket.Low, bucket.Open, bucket.Close })
        {
            Dec(price).Should().Be(1m);
        }
    }

    [Test]
    public async Task PathStrictSend_FromXlm_FindsDirectPathToAsset()
    {
        var paths = await Server.PathStrictSend
            .SourceAsset(new AssetTypeNative())
            .SourceAmount("5")
            .DestinationAssets(new Asset[] { _market.Asset })
            .Execute();

        var path = paths.Records.Should().ContainSingle().Subject;
        path.SourceAsset.Should().Be(new AssetTypeNative());
        Dec(path.SourceAmount).Should().Be(5m);
        path.DestinationAsset.Should().Be(_market.Asset);
        Dec(path.DestinationAmount).Should().Be(5m, "the only liquidity is the 1:1 offer");
        path.Path.Should().BeEmpty("XLM and the asset trade directly, with no intermediate hop");
    }

    [Test]
    public async Task PathStrictReceive_ToAsset_FindsDirectPathFromXlm()
    {
        var paths = await Server.PathStrictReceive
            .SourceAssets(new Asset[] { new AssetTypeNative() })
            .DestinationAsset(_market.Asset)
            .DestinationAmount("5")
            .Execute();

        var path = paths.Records.Should().ContainSingle().Subject;
        path.SourceAsset.Should().Be(new AssetTypeNative());
        Dec(path.SourceAmount).Should().Be(5m, "the only liquidity is the 1:1 offer");
        path.DestinationAsset.Should().Be(_market.Asset);
        Dec(path.DestinationAmount).Should().Be(5m);
        path.Path.Should().BeEmpty();
    }

    [Test]
    public async Task PathStrictReceive_BeyondAvailableLiquidity_ReturnsNoPath()
    {
        // Only 990 of the asset is on offer, so 5000 cannot be delivered from XLM.
        var paths = await Server.PathStrictReceive
            .SourceAssets(new Asset[] { new AssetTypeNative() })
            .DestinationAsset(_market.Asset)
            .DestinationAmount("5000")
            .Execute();

        paths.Records.Should().BeEmpty();
    }
}