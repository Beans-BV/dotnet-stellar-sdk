using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Transactions;
using xdrSDK = StellarDotnetSdk.Xdr;
using FormatException = StellarDotnetSdk.Exceptions.FormatException;

namespace StellarDotnetSdk.Tests.Transactions;

/// <summary>
///     Unit tests for <see cref="TransactionPreconditions" /> class.
/// </summary>
[TestClass]
public class TransactionPreconditionsTest
{
    /// <summary>
    ///     Verifies that TransactionPreconditions.FromXdr correctly converts PreconditionsV2 XDR to TransactionPreconditions
    ///     with all properties.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithPreconditionsV2_ConvertsCorrectly()
    {
        // Arrange
        var preconditions = new xdrSDK.Preconditions
        {
            Discriminant = xdrSDK.PreconditionType.Create(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2),
            V2 = new xdrSDK.PreconditionsV2
            {
                ExtraSigners = [],
                MinSeqAge = new xdrSDK.Duration(new xdrSDK.Uint64(2L)),
                LedgerBounds = new xdrSDK.LedgerBounds
                {
                    MinLedger = new xdrSDK.Uint32(1),
                    MaxLedger = new xdrSDK.Uint32(2),
                },
                MinSeqNum = new xdrSDK.SequenceNumber(new xdrSDK.Int64(4L)),
                MinSeqLedgerGap = new xdrSDK.Uint32(0),
            },
        };

        var stream = new xdrSDK.XdrDataOutputStream();
        xdrSDK.Preconditions.Encode(stream, preconditions);
        preconditions = xdrSDK.Preconditions.Decode(new xdrSDK.XdrDataInputStream(stream.ToArray()));

        // Act
        var transactionPreconditions = TransactionPreconditions.FromXdr(preconditions);

        // Assert
        Assert.IsNotNull(transactionPreconditions);
        Assert.AreEqual(transactionPreconditions.MinSequenceAge, 2UL);
        Assert.IsNotNull(transactionPreconditions.LedgerBounds);
        Assert.AreEqual(transactionPreconditions.LedgerBounds.MinLedger, 1U);
        Assert.AreEqual(transactionPreconditions.LedgerBounds.MaxLedger, 2U);
        Assert.AreEqual(transactionPreconditions.MinSequenceNumber, 4L);
        Assert.AreEqual(transactionPreconditions.MinSequenceLedgerGap, 0U);
    }

    /// <summary>
    ///     Verifies that <c>PRECOND_V2</c> preconditions with only time bounds set re-encode as <c>PRECOND_V2</c>, not
    ///     <c>PRECOND_TIME</c>, so a decoded transaction keeps its bytes and hash.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithV2PreconditionsContainingOnlyTimeBounds_RoundTripsToV2()
    {
        // Arrange
        const ulong minTime = 1UL;
        const ulong maxTime = 2UL;
        var original = new xdrSDK.Preconditions
        {
            Discriminant = xdrSDK.PreconditionType.Create(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2),
            V2 = new xdrSDK.PreconditionsV2
            {
                TimeBounds = new xdrSDK.TimeBounds
                {
                    MinTime = new xdrSDK.TimePoint(new xdrSDK.Uint64(minTime)),
                    MaxTime = new xdrSDK.TimePoint(new xdrSDK.Uint64(maxTime)),
                },
                MinSeqLedgerGap = new xdrSDK.Uint32(0),
                MinSeqAge = new xdrSDK.Duration(new xdrSDK.Uint64(0L)),
                ExtraSigners = [],
            },
        };
        var originalBytes = Encode(original);

        // Act
        var transactionPreconditions = TransactionPreconditions.FromXdr(Decode(originalBytes));

        // Assert
        Assert.IsNotNull(transactionPreconditions);
        Assert.AreEqual(new TimeBounds(1L, 2L), transactionPreconditions.TimeBounds);
        Assert.IsFalse(transactionPreconditions.HasV2(), "No V2 field is set, so HasV2 must stay false.");

        var reencoded = transactionPreconditions.ToXdr();
        Assert.AreEqual(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2, reencoded.Discriminant.InnerValue);
        Assert.IsNull(reencoded.TimeBounds);
        CollectionAssert.AreEqual(originalBytes, Encode(reencoded));
    }

    /// <summary>
    ///     Verifies that <c>PRECOND_V2</c> preconditions with every field at its default value, time bounds included,
    ///     re-encode as <c>PRECOND_V2</c>, not <c>PRECOND_NONE</c>.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithAllDefaultV2Preconditions_RoundTripsToV2()
    {
        // Arrange
        var original = new xdrSDK.Preconditions
        {
            Discriminant = xdrSDK.PreconditionType.Create(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2),
            V2 = new xdrSDK.PreconditionsV2
            {
                MinSeqLedgerGap = new xdrSDK.Uint32(0),
                MinSeqAge = new xdrSDK.Duration(new xdrSDK.Uint64(0L)),
                ExtraSigners = [],
            },
        };
        var originalBytes = Encode(original);

        // Act
        var transactionPreconditions = TransactionPreconditions.FromXdr(Decode(originalBytes));

        // Assert
        Assert.IsNotNull(transactionPreconditions);
        Assert.IsNull(transactionPreconditions.TimeBounds);
        Assert.IsFalse(transactionPreconditions.HasV2(), "No V2 field is set, so HasV2 must stay false.");
        CollectionAssert.AreEqual(originalBytes, Encode(transactionPreconditions.ToXdr()));
    }

    /// <summary>
    ///     Verifies that preconditions decoded from <c>PRECOND_V2</c> keep that arm after their time bounds are changed,
    ///     and encode the new time bounds.
    /// </summary>
    [TestMethod]
    public void ToXdr_WithDecodedV2PreconditionsAndChangedTimeBounds_StaysV2()
    {
        // Arrange
        var original = new xdrSDK.Preconditions
        {
            Discriminant = xdrSDK.PreconditionType.Create(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2),
            V2 = new xdrSDK.PreconditionsV2
            {
                MinSeqLedgerGap = new xdrSDK.Uint32(0),
                MinSeqAge = new xdrSDK.Duration(new xdrSDK.Uint64(0L)),
                ExtraSigners = [],
            },
        };
        var transactionPreconditions = TransactionPreconditions.FromXdr(Decode(Encode(original)));
        Assert.IsNotNull(transactionPreconditions);

        // Act
        transactionPreconditions.TimeBounds = new TimeBounds(5L, 6L);
        var reencoded = transactionPreconditions.ToXdr();

        // Assert
        Assert.AreEqual(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2, reencoded.Discriminant.InnerValue);
        Assert.IsNotNull(reencoded.V2.TimeBounds);
        Assert.AreEqual(5UL, reencoded.V2.TimeBounds.MinTime.InnerValue.InnerValue);
        Assert.AreEqual(6UL, reencoded.V2.TimeBounds.MaxTime.InnerValue.InnerValue);
    }

    /// <summary>
    ///     Verifies that preconditions created in code with only time bounds set still encode as <c>PRECOND_TIME</c>.
    /// </summary>
    [TestMethod]
    public void ToXdr_WithCreatedPreconditionsContainingOnlyTimeBounds_EncodesAsTime()
    {
        // Arrange
        var transactionPreconditions = new TransactionPreconditions { TimeBounds = new TimeBounds(1L, 2L) };

        // Act
        var xdr = transactionPreconditions.ToXdr();

        // Assert
        Assert.IsFalse(transactionPreconditions.HasV2());
        Assert.AreEqual(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_TIME, xdr.Discriminant.InnerValue);
    }

    /// <summary>
    ///     Verifies that <c>PRECOND_TIME</c> preconditions re-encode as <c>PRECOND_TIME</c>.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithTimePreconditions_RoundTripsToTime()
    {
        // Arrange
        var original = new xdrSDK.Preconditions
        {
            Discriminant = xdrSDK.PreconditionType.Create(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_TIME),
            TimeBounds = new xdrSDK.TimeBounds
            {
                MinTime = new xdrSDK.TimePoint(new xdrSDK.Uint64(1UL)),
                MaxTime = new xdrSDK.TimePoint(new xdrSDK.Uint64(2UL)),
            },
        };
        var originalBytes = Encode(original);

        // Act
        var transactionPreconditions = TransactionPreconditions.FromXdr(Decode(originalBytes));

        // Assert
        Assert.IsNotNull(transactionPreconditions);
        Assert.IsFalse(transactionPreconditions.HasV2());
        CollectionAssert.AreEqual(originalBytes, Encode(transactionPreconditions.ToXdr()));
    }

    /// <summary>
    ///     Verifies that TransactionPreconditions.ToXdr correctly converts to PreconditionsV2 XDR with time bounds, min
    ///     sequence number, and extra signers.
    /// </summary>
    [TestMethod]
    public void ToXdr_WithV2Preconditions_ConvertsToV2XdrCorrectly()
    {
        // Arrange
        var payload = Util.HexToBytes("0102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20");
        var signerKey = new xdrSDK.SignerKey
        {
            Discriminant =
                xdrSDK.SignerKeyType.Create(xdrSDK.SignerKeyType.SignerKeyTypeEnum
                    .SIGNER_KEY_TYPE_ED25519_SIGNED_PAYLOAD),
            Ed25519SignedPayload = new xdrSDK.SignerKey.SignerKeyEd25519SignedPayload
            {
                Ed25519 = new xdrSDK.Uint256(
                    StrKey.DecodeEd25519PublicKey("GDW6AUTBXTOC7FIKUO5BOO3OGLK4SF7ZPOBLMQHMZDI45J2Z6VXRB5NR")),
                Payload = payload,
            },
        };

        var preconditions = new TransactionPreconditions
        {
            TimeBounds = new TimeBounds(1, 2),
            MinSequenceNumber = 3,
            ExtraSigners = new List<xdrSDK.SignerKey> { signerKey, signerKey },
        };

        // Act
        var xdr = preconditions.ToXdr();

        var stream = new xdrSDK.XdrDataOutputStream();
        xdrSDK.Preconditions.Encode(stream, xdr);
        xdr = xdrSDK.Preconditions.Decode(new xdrSDK.XdrDataInputStream(stream.ToArray()));

        // Assert
        Assert.AreEqual(xdr.Discriminant.InnerValue, xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2);
        Assert.AreEqual(xdr.V2.TimeBounds.MinTime.InnerValue.InnerValue, 1UL);
        Assert.AreEqual(xdr.V2.TimeBounds.MaxTime.InnerValue.InnerValue, 2UL);
        Assert.AreEqual(xdr.V2.MinSeqNum.InnerValue.InnerValue, 3L);
        Assert.AreEqual(xdr.V2.MinSeqLedgerGap.InnerValue, 0U);
        Assert.AreEqual(xdr.V2.MinSeqAge.InnerValue.InnerValue, 0UL);
        Assert.AreEqual(xdr.V2.ExtraSigners.Length, 2);
    }

    /// <summary>
    ///     Verifies that TransactionPreconditions.ToXdr converts to PreconditionsTime XDR when only time bounds are present.
    /// </summary>
    [TestMethod]
    public void ToXdr_WithOnlyTimeBounds_ConvertsToTimeBoundsXdr()
    {
        // Arrange
        var preconditions = new TransactionPreconditions
        {
            TimeBounds = new TimeBounds(1, 2),
        };

        // Act
        var xdr = preconditions.ToXdr();

        var stream = new xdrSDK.XdrDataOutputStream();
        xdrSDK.Preconditions.Encode(stream, xdr);
        xdr = xdrSDK.Preconditions.Decode(new xdrSDK.XdrDataInputStream(stream.ToArray()));

        // Assert
        Assert.AreEqual(xdr.Discriminant.InnerValue, xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_TIME);
        Assert.AreEqual(xdr.TimeBounds.MinTime.InnerValue.InnerValue, 1UL);
        Assert.AreEqual(xdr.TimeBounds.MaxTime.InnerValue.InnerValue, 2UL);
        Assert.IsNull(xdr.V2);
    }

    /// <summary>
    ///     Verifies that TransactionPreconditions.ToXdr converts to PreconditionsNone XDR when no time bounds are present.
    /// </summary>
    [TestMethod]
    public void ToXdr_WithNullTimeBounds_ConvertsToNoneXdr()
    {
        // Arrange
        var preconditions = new TransactionPreconditions();

        // Act
        var xdr = preconditions.ToXdr();

        var stream = new xdrSDK.XdrDataOutputStream();
        xdrSDK.Preconditions.Encode(stream, xdr);
        xdr = xdrSDK.Preconditions.Decode(new xdrSDK.XdrDataInputStream(stream.ToArray()));

        // Assert
        Assert.AreEqual(xdr.Discriminant.InnerValue, xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_NONE);
        Assert.IsNull(xdr.TimeBounds);
    }

    /// <summary>
    ///     Verifies that TransactionPreconditions.IsValid throws FormatException when extra signers count exceeds maximum
    ///     allowed.
    /// </summary>
    [TestMethod]
    public void IsValid_WithExtraSignersExceedingMaximum_ThrowsFormatException()
    {
        // Arrange
        var preconditions = new TransactionPreconditions
        {
            TimeBounds = new TimeBounds(1, 2),
            ExtraSigners = new List<xdrSDK.SignerKey> { new(), new(), new() },
        };

        // Act & Assert
        Assert.ThrowsException<FormatException>(() => preconditions.IsValid());
    }

    /// <summary>
    ///     Verifies that TransactionPreconditions.HasV2 returns true when preconditions are V2 type.
    /// </summary>
    [TestMethod]
    public void HasV2_WithV2Preconditions_ReturnsTrue()
    {
        // Arrange
        var preconditions = new xdrSDK.Preconditions
        {
            Discriminant = xdrSDK.PreconditionType.Create(xdrSDK.PreconditionType.PreconditionTypeEnum.PRECOND_V2),
            V2 = new xdrSDK.PreconditionsV2
            {
                ExtraSigners = [],
                MinSeqAge = new xdrSDK.Duration(new xdrSDK.Uint64(2L)),
                LedgerBounds = new xdrSDK.LedgerBounds
                {
                    MinLedger = new xdrSDK.Uint32(1),
                    MaxLedger = new xdrSDK.Uint32(2),
                },
                MinSeqNum = new xdrSDK.SequenceNumber(new xdrSDK.Int64(4L)),
            },
        };

        // Act
        var transactionPreconditions = TransactionPreconditions.FromXdr(preconditions);

        // Assert
        Assert.IsNotNull(transactionPreconditions);
        Assert.IsTrue(transactionPreconditions.HasV2());
    }

    private static byte[] Encode(xdrSDK.Preconditions preconditions)
    {
        var stream = new xdrSDK.XdrDataOutputStream();
        xdrSDK.Preconditions.Encode(stream, preconditions);
        return stream.ToArray();
    }

    private static xdrSDK.Preconditions Decode(byte[] bytes)
    {
        return xdrSDK.Preconditions.Decode(new xdrSDK.XdrDataInputStream(bytes));
    }
}