using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Requests.SorobanRpc;
using StellarDotnetSdk.Responses.SorobanRpc;
using StellarDotnetSdk.Transactions;

namespace StellarDotnetSdk.IntegrationTests.Soroban;

/// <summary>The read-only Stellar RPC methods that the contract flow in <see cref="SorobanRpcFlowTests" /> skips.</summary>
[TestFixture]
[CancelAfter(180_000)]
public class RpcQueryTests : SorobanIntegrationTestBase
{
    [Test]
    public async Task GetTransactions_FromTheTransactionsLedger_FindsItAcrossPages()
    {
        var source = await CreateFundedAccountAsync();
        var account = await GetRpcAccountWithRetryAsync(source.AccountId);
        var tx = new TransactionBuilder(account)
            .AddOperation(new PaymentOperation(source, new AssetTypeNative(), "1"))
            .Build();
        tx.Sign(source);
        var sent = await SendAndPollAsync(tx);
        var hash = Convert.ToHexString(tx.Hash()).ToLowerInvariant();

        // Pages of two, so that finding a transaction in a busy ledger also exercises the cursor.
        TransactionInfo? found = null;
        string? cursor = null;
        for (var page = 0; page < 100 && found == null; page++)
        {
            var request = new GetTransactionsRequest
            {
                StartLedger = cursor == null ? sent.Ledger : null,
                Pagination = new PaginationOptions { Limit = 2, Cursor = cursor },
            };
            var response = await WithTransientRetryAsync(() => Rpc.GetTransactions(request), "getTransactions");
            response.LatestLedger.Should().BeGreaterThanOrEqualTo(sent.Ledger!.Value);
            response.OldestLedger.Should().BeInRange(1, response.LatestLedger);
            response.LatestLedgerCloseTimestamp.Should().BeGreaterThan(response.OldestLedgerCloseTimestamp);
            response.Transactions.Should().NotBeNullOrEmpty().And.HaveCountLessThanOrEqualTo(2);
            response.Cursor.Should().NotBeNullOrEmpty().And.NotBe(cursor, "each page should advance");
            found = response.Transactions!.SingleOrDefault(t => t.TxHash == hash);
            if (response.Transactions!.Any(t => t.Ledger > sent.Ledger))
            {
                break;
            }
            cursor = response.Cursor;
        }

        found.Should().NotBeNull("the transaction is in the ledger the query started from");
        found!.Status.Should().Be(TransactionInfo.TransactionStatus.SUCCESS);
        found.Ledger.Should().Be(sent.Ledger);
        found.ApplicationOrder.Should().BeGreaterThan(0);
        found.FeeBump.Should().BeFalse();
        found.EnvelopeXdr.Should().Be(tx.ToEnvelopeXdrBase64());
        found.TransactionMeta.Should().NotBeNull();
    }

    [Test]
    public async Task GetLedgers_WithCursor_ContinuesAfterThePreviousPage()
    {
        var latest = await WithTransientRetryAsync(() => Rpc.GetLatestLedger(), "getLatestLedger");
        var start = latest.Sequence - 10;

        var first = await WithTransientRetryAsync(() => Rpc.GetLedgers(new GetLedgersRequest
        {
            StartLedger = start,
            Pagination = new PaginationOptions { Limit = 2 },
        }), "getLedgers");
        var second = await WithTransientRetryAsync(() => Rpc.GetLedgers(new GetLedgersRequest
        {
            Pagination = new PaginationOptions { Limit = 2, Cursor = first.Cursor },
        }), "getLedgers with a cursor");

        first.Ledgers!.Concat(second.Ledgers!).Select(l => l.Sequence)
            .Should().Equal(start, start + 1, start + 2, start + 3);
        first.LatestLedgerCloseTime.Should().BeGreaterThan(first.OldestLedgerCloseTime);
    }

    [Test]
    public async Task GetVersionInfo_DescribesTheServer()
    {
        var info = await WithTransientRetryAsync(() => Rpc.GetVersionInfo(), "getVersionInfo");

        info.Version.Should().NotBeNullOrWhiteSpace();
        info.CommitHash.Should().NotBeNullOrWhiteSpace();
        info.BuildTimeStamp.Should().NotBeNullOrWhiteSpace();
        info.CaptiveCoreVersion.Should().NotBeNullOrWhiteSpace();
        var latest = await WithTransientRetryAsync(() => Rpc.GetLatestLedger(), "getLatestLedger");
        info.ProtocolVersion.Should().BeGreaterThanOrEqualTo(latest.ProtocolVersion,
            "the server must support the protocol the network runs");
    }

    [Test]
    public async Task GetFeeStats_ReturnsOrderedDistributions()
    {
        var stats = await WithTransientRetryAsync(() => Rpc.GetFeeStats(), "getFeeStats");

        stats.LatestLedger.Should().BeGreaterThan(0);
        ShouldBeOrdered(stats.InclusionFee);
        ShouldBeOrdered(stats.SorobanInclusionFee);
    }

    private static void ShouldBeOrdered(InclusionFee? fee)
    {
        fee.Should().NotBeNull();
        fee!.LedgerCount.Should().BeGreaterThan(0);
        ulong.Parse(fee.TransactionCount, CultureInfo.InvariantCulture);
        var distribution = new[]
        {
            fee.Min, fee.P10, fee.P20, fee.P30, fee.P40, fee.P50, fee.P60, fee.P70, fee.P80, fee.P90, fee.P95,
            fee.P99, fee.Max,
        }.Select(v => ulong.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        distribution.Should().BeInAscendingOrder();
        ulong.Parse(fee.Mode, CultureInfo.InvariantCulture)
            .Should().BeInRange(distribution.First(), distribution.Last());
    }
}
