using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Transactions;
using StellarDotnetSdk.Xdr;
using xdrSDK = StellarDotnetSdk.Xdr;
using FeeBumpTransaction = StellarDotnetSdk.Transactions.FeeBumpTransaction;
using Operation = StellarDotnetSdk.Operations.Operation;
using Transaction = StellarDotnetSdk.Transactions.Transaction;

namespace StellarDotnetSdk.Tests.Operations;

/// <summary>
///     Unit tests for decoding <c>ALLOW_TRUST</c> operations, which can no longer be built but still appear in
///     applied transactions.
/// </summary>
[TestClass]
public class AllowTrustOperationTest
{
    /// <summary>
    ///     Transaction 2 of testnet ledger 5521432: one allow trust operation (asset <c>USD</c>, authorize 1) with an
    ///     operation source account, signed twice.
    /// </summary>
    private const string TestnetEnvelope =
        "AAAAAgAAAAAD7vgz7+C+zT2A7hKhV4kSBv3gBW1EH8HveOxpWd+eqQCYloAAAA4EAAAYUgAAAAEAAAAAAAAAAAAAAABq6KKHAAAAAAAAAAEAAAABAAAAABolFNa4CMT3Zn+qgh0HiIrtiQbqB95Yjv4HHesecbjdAAAABwAAAACwxvxjHq6Ow6S/Wa5Zp2plai0ATDRL+iI+jbUNCxu8SwAAAAFVU0QAAAAAAQAAAAAAAAACHnG43QAAAECeYQaZtbf0xPIuVJW347qyRuDUw3thiPIT6JUA3gue2MNwmkyx8lzjAYbT6tu+aM1cyLVtMWUFuWEtffreUFoMWd+eqQAAAEA/wW/Sts7zcXS7ay821i/Qmmn0xcjomJB88MQa6sFPLW+u/1euWEktXZQxwG10YXqPjFVYl6dJL+WzjjJMIyMN";

    private const string TestnetHash = "f6d59d2c0c43afd62f02f33c80bf713deb67fcfba8ce35fed79cc8570c132e94";

    /// <summary>
    ///     Verifies that an applied testnet transaction with an allow trust operation decodes and hashes to its
    ///     on-chain hash.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithAllowTrustOperation_ComputesOnChainHash()
    {
        // Act
        var transaction = Transaction.FromEnvelopeXdr(TestnetEnvelope);

        // Assert
        Assert.AreEqual(TestnetHash, Convert.ToHexString(transaction.Hash(Network.Test())).ToLowerInvariant());
    }

    /// <summary>
    ///     Verifies that an applied transaction with an allow trust operation re-encodes to the identical envelope.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithAllowTrustOperation_ReEncodesUnchanged()
    {
        // Act
        var transaction = Transaction.FromEnvelopeXdr(TestnetEnvelope);

        // Assert
        Assert.AreEqual(TestnetEnvelope, transaction.ToEnvelopeXdrBase64());
    }

    /// <summary>
    ///     Verifies that <see cref="TransactionBuilder.FromEnvelopeXdr(string)" /> accepts an envelope with an allow
    ///     trust operation.
    /// </summary>
    [TestMethod]
    public void TransactionBuilderFromEnvelopeXdr_WithAllowTrustOperation_ReEncodesUnchanged()
    {
        // Act
        var transaction = TransactionBuilder.FromEnvelopeXdr(TestnetEnvelope);

        // Assert
        Assert.AreEqual(TestnetEnvelope, transaction.ToEnvelopeXdrBase64());
    }

    /// <summary>
    ///     Verifies that a fee bump whose inner transaction holds an allow trust operation decodes and re-encodes
    ///     unchanged.
    /// </summary>
    [TestMethod]
    public void FeeBumpFromEnvelopeXdr_WithAllowTrustInnerTransaction_ReEncodesUnchanged()
    {
        // Arrange
        var inner = TransactionEnvelope.Decode(new XdrDataInputStream(Convert.FromBase64String(TestnetEnvelope)));
        var feeBumpEnvelope = new TransactionEnvelope
        {
            Discriminant = EnvelopeType.Create(EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX_FEE_BUMP),
            FeeBump = new FeeBumpTransactionEnvelope
            {
                // The SDK refuses to encode an unsigned fee bump; the signature's validity does not matter here.
                Signatures = [inner.V1.Signatures[0]],
                Tx = new xdrSDK.FeeBumpTransaction
                {
                    FeeSource = inner.V1.Tx.SourceAccount,
                    Fee = new xdrSDK.Int64(20_000_000),
                    InnerTx = new xdrSDK.FeeBumpTransaction.FeeBumpTransactionInnerTx
                    {
                        Discriminant = EnvelopeType.Create(EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX),
                        V1 = inner.V1,
                    },
                    Ext = new xdrSDK.FeeBumpTransaction.FeeBumpTransactionExt { Discriminant = 0 },
                },
            },
        };
        var writer = new XdrDataOutputStream();
        TransactionEnvelope.Encode(writer, feeBumpEnvelope);
        var feeBumpBase64 = Convert.ToBase64String(writer.ToArray());

        // Act
        var feeBump = FeeBumpTransaction.FromEnvelopeXdr(feeBumpBase64);

        // Assert
        Assert.AreEqual(feeBumpBase64, feeBump.ToEnvelopeXdrBase64());
        Assert.AreEqual(TestnetHash,
            Convert.ToHexString(feeBump.InnerTransaction.Hash(Network.Test())).ToLowerInvariant());
    }

    /// <summary>
    ///     Verifies that the decoded allow trust operation exposes the trustor, asset code, authorize flags, source
    ///     account and threshold of the testnet operation.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithAllowTrustOperation_ExposesOperationFields()
    {
        // Act
        var transaction = Transaction.FromEnvelopeXdr(TestnetEnvelope);

        // Assert
        Assert.AreEqual(1, transaction.Operations.Length);
        var operation = (AllowTrustOperation)transaction.Operations[0];
        Assert.AreEqual("GCYMN7DDD2XI5Q5EX5M24WNHNJSWULIAJQ2EX6RCH2G3KDILDO6EWZTV", operation.Trustor.AccountId);
        Assert.AreEqual("USD", operation.AssetCode);
        Assert.AreEqual((uint)TrustLineFlags.TrustLineFlagsEnum.AUTHORIZED_FLAG, operation.Authorize);
        Assert.IsNotNull(operation.SourceAccount);
        Assert.AreEqual("GANCKFGWXAEMJ53GP6VIEHIHRCFO3CIG5ID54WEO7YDR32Y6OG4N2PTU", operation.SourceAccount.AccountId);
        Assert.AreEqual(OperationThreshold.LOW, operation.Threshold);
    }

    /// <summary>
    ///     Verifies that a 12-character asset code and an authorize value outside the named flags decode and
    ///     re-encode byte for byte.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithAlphanum12CodeAndUnnamedAuthorizeValue_ReEncodesUnchanged()
    {
        // Arrange
        var xdrOperation = CreateXdrOperation(AssetCodeOf12("LONGASSET"), 3);
        var original = ToBase64(xdrOperation);

        // Act
        var operation = (AllowTrustOperation)Operation.FromXdr(xdrOperation);

        // Assert
        Assert.AreEqual("LONGASSET", operation.AssetCode);
        Assert.AreEqual(3U, operation.Authorize);
        Assert.IsNull(operation.SourceAccount);
        Assert.AreEqual(original, operation.ToXdrBase64());
    }

    /// <summary>
    ///     Verifies that asset code bytes after the first NUL are kept on re-encoding, although
    ///     <see cref="AllowTrustOperation.AssetCode" /> stops at the NUL.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithBytesAfterNulInAssetCode_ReEncodesUnchanged()
    {
        // Arrange
        var xdrOperation = CreateXdrOperation(
            new AssetCode
            {
                Discriminant = AssetType.Create(AssetType.AssetTypeEnum.ASSET_TYPE_CREDIT_ALPHANUM4),
                AssetCode4 = new AssetCode4([(byte)'A', 0, (byte)'B', 0]),
            },
            0);
        var original = ToBase64(xdrOperation);

        // Act
        var operation = (AllowTrustOperation)Operation.FromXdr(xdrOperation);

        // Assert
        Assert.AreEqual("A", operation.AssetCode);
        Assert.AreEqual(original, operation.ToXdrBase64());
    }

    /// <summary>
    ///     Verifies that an envelope whose allow trust asset code is not alphanum-4 or alphanum-12 is rejected while
    ///     decoding, before an <see cref="AllowTrustOperation" /> is created.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithNativeAssetCodeType_ThrowsInvalidDataException()
    {
        // Arrange: replace the ALPHANUM4 discriminant and its "USD\0" code with the ASSET_TYPE_NATIVE discriminant,
        // which has no arm in the AssetCode union.
        var bytes = Convert.FromBase64String(TestnetEnvelope);
        byte[] alphanum4Usd = [0, 0, 0, 1, (byte)'U', (byte)'S', (byte)'D', 0];
        var index = Convert.ToHexString(bytes).IndexOf(Convert.ToHexString(alphanum4Usd), StringComparison.Ordinal);
        Assert.IsTrue(index >= 0 && index % 2 == 0, "The testnet envelope no longer holds an ALPHANUM4 USD code.");
        var offset = index / 2;
        var envelope = Convert.ToBase64String([
            ..bytes[..offset], 0, 0, 0, 0, ..bytes[(offset + alphanum4Usd.Length)..],
        ]);

        // Act & Assert
        var exception = Assert.ThrowsException<InvalidDataException>(() => Transaction.FromEnvelopeXdr(envelope));
        StringAssert.Contains(exception.Message, "ASSET_TYPE_NATIVE");
    }

    /// <summary>
    ///     Verifies that a hand-built XDR operation whose allow trust asset code is not alphanum-4 or alphanum-12 is
    ///     rejected before an <see cref="AllowTrustOperation" /> is created; its constructor relies on that.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithHandBuiltNativeAssetCodeType_ThrowsInvalidDataException()
    {
        // Arrange
        var xdrOperation = CreateXdrOperation(
            new AssetCode { Discriminant = AssetType.Create(AssetType.AssetTypeEnum.ASSET_TYPE_NATIVE) }, 1);

        // Act & Assert
        var exception = Assert.ThrowsException<InvalidDataException>(() => Operation.FromXdr(xdrOperation));
        StringAssert.Contains(exception.Message, "ASSET_TYPE_NATIVE");
    }

    /// <summary>
    ///     Verifies that changing the XDR object after decoding does not change the decoded operation.
    /// </summary>
    [TestMethod]
    public void FromXdr_WhenSourceXdrIsMutatedAfterDecoding_KeepsOriginalBody()
    {
        // Arrange
        var xdrOperation = CreateXdrOperation(AssetCodeOf12("LONGASSET"), 2);
        var original = ToBase64(xdrOperation);
        var operation = Operation.FromXdr(xdrOperation);

        // Act
        xdrOperation.Body.AllowTrustOp.Authorize = new Uint32(0);
        xdrOperation.Body.AllowTrustOp.Asset.AssetCode12.InnerValue[0] = (byte)'X';

        // Assert
        Assert.AreEqual(original, operation.ToXdrBase64());
    }

    /// <summary>
    ///     Verifies that changing the XDR object's bytes after decoding does not change the decoded operation's
    ///     <see cref="AllowTrustOperation.Trustor" />, <see cref="AllowTrustOperation.AssetCode" /> or
    ///     <see cref="AllowTrustOperation.Authorize" />.
    /// </summary>
    [TestMethod]
    public void FromXdr_WhenSourceXdrIsMutatedAfterDecoding_KeepsOriginalFields()
    {
        // Arrange
        var xdrOperation = CreateXdrOperation(AssetCodeOf12("LONGASSET"), 2);
        var operation = (AllowTrustOperation)Operation.FromXdr(xdrOperation);

        // Act
        xdrOperation.Body.AllowTrustOp.Trustor.InnerValue.Ed25519.InnerValue[0] ^= 0xFF;
        xdrOperation.Body.AllowTrustOp.Asset.AssetCode12.InnerValue[0] = (byte)'X';
        xdrOperation.Body.AllowTrustOp.Authorize.InnerValue = 0;

        // Assert
        Assert.AreEqual("GDQNY3PBOJOKYZSRMK2S7LHHGWZIUISD4QORETLMXEWXBI7KFZZMKTL3", operation.Trustor.AccountId);
        Assert.AreEqual("LONGASSET", operation.AssetCode);
        Assert.AreEqual(2u, operation.Authorize);
    }

    /// <summary>
    ///     Verifies that changing a body returned by <see cref="AllowTrustOperation.ToOperationBody" /> does not
    ///     change the next body it returns.
    /// </summary>
    [TestMethod]
    public void ToOperationBody_WhenReturnedBodyIsMutated_ReturnsOriginalBodyNextTime()
    {
        // Arrange
        var xdrOperation = CreateXdrOperation(AssetCodeOf12("LONGASSET"), 2);
        var original = ToBase64(xdrOperation);
        var operation = Operation.FromXdr(xdrOperation);

        // Act
        var body = operation.ToOperationBody();
        body.AllowTrustOp.Authorize = new Uint32(0);
        body.AllowTrustOp.Asset.AssetCode12.InnerValue[0] = (byte)'X';

        // Assert
        Assert.AreEqual(original, operation.ToXdrBase64());
    }

    /// <summary>
    ///     Verifies that consumers cannot construct an <see cref="AllowTrustOperation" />, so the SDK still builds no
    ///     allow trust operations.
    /// </summary>
    [TestMethod]
    public void AllowTrustOperation_HasNoAccessibleConstructor()
    {
        // Act
        var constructors = typeof(AllowTrustOperation).GetConstructors(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);

        // Assert
        Assert.AreEqual(1, constructors.Length);
        Assert.IsTrue(constructors[0].IsPrivate);
    }

    private static xdrSDK.Operation CreateXdrOperation(AssetCode asset, uint authorize)
    {
        // GDQNY3PBOJOKYZSRMK2S7LHHGWZIUISD4QORETLMXEWXBI7KFZZMKTL3
        var trustor = KeyPair.FromSecretSeed("SBPQUZ6G4FZNWFHKUWC5BEYWF6R52E3SEP7R3GWYSM2XTKGF5LNTWW4R");
        return new xdrSDK.Operation
        {
            Body = new xdrSDK.Operation.OperationBody
            {
                Discriminant = OperationType.Create(OperationType.OperationTypeEnum.ALLOW_TRUST),
                AllowTrustOp = new AllowTrustOp
                {
                    Trustor = new AccountID(trustor.XdrPublicKey),
                    Asset = asset,
                    Authorize = new Uint32(authorize),
                },
            },
        };
    }

    private static AssetCode AssetCodeOf12(string code)
    {
        var bytes = new byte[12];
        Encoding.ASCII.GetBytes(code).CopyTo(bytes, 0);
        return new AssetCode
        {
            Discriminant = AssetType.Create(AssetType.AssetTypeEnum.ASSET_TYPE_CREDIT_ALPHANUM12),
            AssetCode12 = new AssetCode12(bytes),
        };
    }

    private static string ToBase64(xdrSDK.Operation operation)
    {
        var writer = new XdrDataOutputStream();
        xdrSDK.Operation.Encode(writer, operation);
        return Convert.ToBase64String(writer.ToArray());
    }
}
