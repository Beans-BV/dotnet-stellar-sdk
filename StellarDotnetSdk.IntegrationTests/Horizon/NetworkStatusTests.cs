using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Exceptions;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Responses;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

/// <summary>
///     Horizon's network-status endpoints, <c>/fee_stats</c> and <c>/health</c>. Values move with Testnet
///     traffic, so the tests check invariants rather than numbers.
/// </summary>
[TestFixture]
[CancelAfter(30_000)]
public class NetworkStatusTests : IntegrationTestBase
{
    [Test]
    public async Task FeeStats_Percentiles_AreOrderedAndAtLeastTheBaseFee()
    {
        var stats = await Server.FeeStats.Execute();

        stats.LastLedger.Should().BePositive();
        stats.LastLedgerBaseFee.Should().BePositive();
        ShouldBeOrderedDistribution(stats.FeeCharged, stats.LastLedgerBaseFee);
        ShouldBeOrderedDistribution(stats.MaxFee, stats.LastLedgerBaseFee);
    }

    private static void ShouldBeOrderedDistribution(FeeStatsResponse.FeeStatsResponseData data, long baseFee)
    {
        // Every transaction pays at least the base fee, and percentiles never decrease.
        data.Min.Should().BeGreaterThanOrEqualTo(baseFee);
        data.Mode.Should().BeInRange(data.Min, data.Max);
        new[]
        {
            data.Min, data.P10, data.P20, data.P30, data.P40, data.P50, data.P60, data.P70, data.P80, data.P90,
            data.P95, data.P99, data.Max,
        }.Should().BeInAscendingOrder();
    }

    [Test]
    public async Task Health_OnTestnet_ReportsHealthy()
    {
        try
        {
            var health = await Server.Health.Execute();

            health.DatabaseConnected.Should().BeTrue();
            health.CoreUp.Should().BeTrue();
            health.CoreSynced.Should().BeTrue();
        }
        catch (ServiceUnavailableException ex)
        {
            // Horizon answers /health with 503 while it is degraded: an outage, not an SDK regression.
            Assert.Inconclusive($"Horizon reports itself unhealthy: {ex.Message}");
        }
    }
}