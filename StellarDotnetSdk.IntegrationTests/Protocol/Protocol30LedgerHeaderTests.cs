using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Requests.SorobanRpc;
using StellarDotnetSdk.Xdr;

namespace StellarDotnetSdk.IntegrationTests.Protocol;

/// <summary>
///     Decodes live Testnet ledger headers with the Protocol 30 XDR. Since the Protocol 30 upgrade every
///     header's <c>scpValue</c> uses one of the CAP-88 millisecond arms (<c>STELLAR_VALUE_SIGNED_MS</c> or
///     <c>STELLAR_VALUE_EMPTY_TX_SET_MS</c>), which the 16.x XDR could not decode at all. The strongest
///     round-trip check available is the ledger hash: it is the SHA-256 of the header's XDR, so re-encoding
///     a decoded header must reproduce the bytes the network hashed.
/// </summary>
[TestFixture]
[CancelAfter(60_000)]
public class Protocol30LedgerHeaderTests : SorobanIntegrationTestBase
{
    private const int Protocol30 = 30;

    private static byte[] Encode<T>(T value, Action<XdrDataOutputStream, T> encode)
    {
        var stream = new XdrDataOutputStream();
        encode(stream, value);
        return stream.ToArray();
    }

    private static string Hex(byte[] bytes)
    {
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    ///     Checks the CAP-88 millisecond close time on a decoded header and returns the close time in seconds.
    ///     Reports the test inconclusive if the network has not reached Protocol 30 yet (e.g. right after a
    ///     Testnet reset, or a provider lagging behind).
    /// </summary>
    private static ulong ShouldHaveMillisecondCloseTime(LedgerHeader header)
    {
        if (header.LedgerVersion.InnerValue < Protocol30)
        {
            Assert.Inconclusive(
                $"Ledger {header.LedgerSeq.InnerValue} is on protocol {header.LedgerVersion.InnerValue}; " +
                "the Protocol 30 checks need a Protocol 30+ network.");
        }

        var ext = header.ScpValue.Ext;
        var closeTime = header.ScpValue.CloseTime.InnerValue.InnerValue;
        ulong closeTimeMs;
        switch (ext.Discriminant.InnerValue)
        {
            case StellarValueType.StellarValueTypeEnum.STELLAR_VALUE_SIGNED_MS:
                closeTimeMs = ext.SignedMsValue.CloseTimeMs.InnerValue.InnerValue;
                ext.SignedMsValue.LcValueSignature.Signature.InnerValue.Should().HaveCount(64);
                break;
            case StellarValueType.StellarValueTypeEnum.STELLAR_VALUE_EMPTY_TX_SET_MS:
                closeTimeMs = ext.ProposedMsValue.CloseTimeMs.InnerValue.InnerValue;
                break;
            default:
                Assert.Fail($"A Protocol 30 ledger header should use a CAP-88 millisecond scpValue arm, got " +
                            $"{ext.Discriminant.InnerValue}.");
                return 0;
        }

        closeTime.Should().Be(closeTimeMs / 1000, "CAP-88: closeTime == closeTimeMs / 1000");
        return closeTime;
    }

    /// <summary>
    ///     Decodes a bare <see cref="LedgerHeader" />, checks it re-encodes to the same bytes and that those
    ///     bytes hash to <paramref name="hash" />, and checks its sequence and protocol version.
    /// </summary>
    private static LedgerHeader ShouldDecodeBareHeader(string headerXdr, string hash, long sequence,
        long protocolVersion)
    {
        var bytes = Convert.FromBase64String(headerXdr);
        var header = LedgerHeader.Decode(new XdrDataInputStream(bytes));

        Encode(header, LedgerHeader.Encode).Should().Equal(bytes, "decode → encode must be lossless");
        Hex(Util.Hash(bytes)).Should().Be(hash, "the ledger hash is the SHA-256 of the header XDR");
        header.LedgerSeq.InnerValue.Should().Be((uint)sequence);
        header.LedgerVersion.InnerValue.Should().Be((uint)protocolVersion);
        return header;
    }

    [Test]
    public async Task HorizonHeaderXdr_LatestLedger_DecodesAndReEncodesToTheHashedBytes()
    {
        var ledger = await GetLatestLedgerAsync();
        var header = ShouldDecodeBareHeader(ledger.HeaderXdr, ledger.Hash, ledger.Sequence, ledger.ProtocolVersion);

        Hex(header.PreviousLedgerHash.InnerValue).Should().Be(ledger.PrevHash);
        header.BaseFee.InnerValue.Should().Be((uint)ledger.BaseFeeInStroops);
        header.BaseReserve.InnerValue.Should().Be((uint)ledger.BaseReserveInStroops);

        var closeTime = ShouldHaveMillisecondCloseTime(header);
        ((long)closeTime).Should().Be(ledger.ClosedAt.ToUnixTimeSeconds());
    }

    [Test]
    public async Task RpcGetLedgers_RecentLedgers_DecodeAndRoundTripHeadersAndMetadata()
    {
        var latest = await Rpc.GetLatestLedger();
        var response = await Rpc.GetLedgers(new GetLedgersRequest
        {
            StartLedger = latest.Sequence - 5,
            Pagination = new PaginationOptions { Limit = 3 },
        });

        response.LatestLedger.Should().BeGreaterThanOrEqualTo(latest.Sequence);
        response.OldestLedger.Should().BeLessThanOrEqualTo(latest.Sequence - 5);
        response.Cursor.Should().NotBeNullOrEmpty();
        response.Ledgers.Should().NotBeNull().And.HaveCount(3);
        var ledgers = response.Ledgers!;
        ledgers.Select(l => l.Sequence).Should().Equal(latest.Sequence - 5, latest.Sequence - 4,
            latest.Sequence - 3);

        LedgerHeaderHistoryEntry? previous = null;
        foreach (var ledger in ledgers)
        {
            // RPC's headerXdr is a LedgerHeaderHistoryEntry: the hash, then the header it hashes.
            var entryBytes = Convert.FromBase64String(ledger.HeaderXdr!);
            var entry = LedgerHeaderHistoryEntry.Decode(new XdrDataInputStream(entryBytes));
            Encode(entry, LedgerHeaderHistoryEntry.Encode).Should().Equal(entryBytes);

            var headerBytes = Encode(entry.Header, LedgerHeader.Encode);
            Hex(entry.Hash.InnerValue).Should().Be(ledger.Hash);
            Hex(Util.Hash(headerBytes)).Should().Be(ledger.Hash,
                "re-encoding the decoded header must reproduce the bytes the network hashed");
            entry.Header.LedgerSeq.InnerValue.Should().Be((uint)ledger.Sequence);
            if (previous != null)
            {
                entry.Header.PreviousLedgerHash.InnerValue.Should().Equal(previous.Hash.InnerValue);
            }

            var closeTime = ShouldHaveMillisecondCloseTime(entry.Header);
            closeTime.ToString(CultureInfo.InvariantCulture).Should().Be(ledger.LedgerCloseTime);

            // The close meta embeds the same header and must survive a round trip too.
            var metaBytes = Convert.FromBase64String(ledger.MetadataXdr!);
            var meta = LedgerCloseMeta.Decode(new XdrDataInputStream(metaBytes));
            Encode(meta, LedgerCloseMeta.Encode).Should().Equal(metaBytes);

            previous = entry;
        }
    }

    [Test]
    public async Task RpcGetLatestLedger_HeaderXdr_DecodesAndMatchesItsHash()
    {
        var latest = await Rpc.GetLatestLedger();
        latest.HeaderXdr.Should().NotBeNullOrEmpty();

        // Unlike getLedgers, getLatestLedger returns the bare LedgerHeader.
        var header = ShouldDecodeBareHeader(latest.HeaderXdr!, latest.Id, latest.Sequence, latest.ProtocolVersion);
        var closeTime = ShouldHaveMillisecondCloseTime(header);
        ((long)closeTime).Should().Be(latest.CloseTime);
    }
}