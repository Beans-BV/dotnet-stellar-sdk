using System;
using System.Globalization;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Requests;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

[TestFixture]
[CancelAfter(30_000)]
public class LedgersRequestBuilderTests : IntegrationTestBase
{
    [Test]
    public async Task Ledgers_LatestTwo_AreChainedByHash()
    {
        var page = await Server.Ledgers.Order(OrderDirection.DESC).Limit(2).Execute();

        page.Records.Should().HaveCount(2);
        var newer = page.Records[0];
        var older = page.Records[1];
        newer.Sequence.Should().Be(older.Sequence + 1);
        newer.PrevHash.Should().Be(older.Hash, "each ledger commits to its predecessor's hash");
        newer.ClosedAt.Should().BeOnOrAfter(older.ClosedAt);
        newer.ClosedAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-5),
            "Testnet closes a ledger every few seconds");
        newer.ProtocolVersion.Should().BeGreaterThanOrEqualTo(20);
    }

    [Test]
    public async Task Ledger_BySequence_MatchesTheListedLedger()
    {
        var latest = await GetLatestLedgerAsync();

        var ledger = await Server.Ledgers.Ledger(latest.Sequence);

        ledger.Sequence.Should().Be(latest.Sequence);
        ledger.Hash.Should().Be(latest.Hash);
        ledger.Id.Should().Be(latest.Hash, "Horizon uses the ledger hash as its id");
        ledger.PagingToken.Should().Be((latest.Sequence << 32).ToString(CultureInfo.InvariantCulture));
        ledger.SuccessfulTransactionCount.Should().BeGreaterThanOrEqualTo(0);
        ledger.FailedTransactionCount.Should().BeGreaterThanOrEqualTo(0);
        ledger.OperationCount.Should().BeGreaterThanOrEqualTo(0);
        ledger.TxSetOperationCount.Should().BeGreaterThanOrEqualTo(ledger.OperationCount,
            "the tx set also counts operations of failed transactions");
        decimal.Parse(ledger.TotalCoins, CultureInfo.InvariantCulture).Should().BePositive();
        ledger.BaseFeeInStroops.Should().BePositive();
        ledger.BaseReserveInStroops.Should().BePositive();
        ledger.MaxTxSetSize.Should().BePositive();
        ledger.HeaderXdr.Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task Ledgers_PagedAscendingFromCursor_ContinueTheSequence()
    {
        var latest = await GetLatestLedgerAsync();
        // A ledger's paging token is its sequence shifted into the high 32 bits (pinned by
        // Ledger_BySequence), and paging resumes just after the cursor's ledger.
        var cursor = ((latest.Sequence - 10) << 32).ToString(CultureInfo.InvariantCulture);
        var first = await Server.Ledgers.Cursor(cursor).Order(OrderDirection.ASC).Limit(3).Execute();
        first.Records.Should().HaveCount(3);
        first.Records[0].Sequence.Should().Be(latest.Sequence - 9);

        var next = await first.NextPage()!;
        next.Records.Should().NotBeEmpty();
        next.Records[0].Sequence.Should().Be(first.Records[2].Sequence + 1);
        next.Records[0].PrevHash.Should().Be(first.Records[2].Hash);
    }
}