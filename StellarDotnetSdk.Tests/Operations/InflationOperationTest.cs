using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Transactions;
using StellarDotnetSdk.Xdr;
using xdrSDK = StellarDotnetSdk.Xdr;
using Operation = StellarDotnetSdk.Operations.Operation;
using Transaction = StellarDotnetSdk.Transactions.Transaction;

namespace StellarDotnetSdk.Tests.Operations;

/// <summary>
///     Unit tests for decoding <c>INFLATION</c> operations, which can no longer be built but still appear in applied
///     transactions.
/// </summary>
[TestClass]
public class InflationOperationTest
{
    /// <summary>
    ///     Transaction 2 of testnet ledger 5521432, used as a template whose operations are replaced.
    /// </summary>
    private const string TemplateEnvelope =
        "AAAAAgAAAAAD7vgz7+C+zT2A7hKhV4kSBv3gBW1EH8HveOxpWd+eqQCYloAAAA4EAAAYUgAAAAEAAAAAAAAAAAAAAABq6KKHAAAAAAAAAAEAAAABAAAAABolFNa4CMT3Zn+qgh0HiIrtiQbqB95Yjv4HHesecbjdAAAABwAAAACwxvxjHq6Ow6S/Wa5Zp2plai0ATDRL+iI+jbUNCxu8SwAAAAFVU0QAAAAAAQAAAAAAAAACHnG43QAAAECeYQaZtbf0xPIuVJW347qyRuDUw3thiPIT6JUA3gue2MNwmkyx8lzjAYbT6tu+aM1cyLVtMWUFuWEtffreUFoMWd+eqQAAAEA/wW/Sts7zcXS7ay821i/Qmmn0xcjomJB88MQa6sFPLW+u/1euWEktXZQxwG10YXqPjFVYl6dJL+WzjjJMIyMN";

    // GDQNY3PBOJOKYZSRMK2S7LHHGWZIUISD4QORETLMXEWXBI7KFZZMKTL3
    private static readonly KeyPair OperationSource =
        KeyPair.FromSecretSeed("SBPQUZ6G4FZNWFHKUWC5BEYWF6R52E3SEP7R3GWYSM2XTKGF5LNTWW4R");

    /// <summary>
    ///     Verifies that a transaction with inflation operations decodes and hashes to the hash of its XDR.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithInflationOperations_ComputesHashOfTheXdr()
    {
        // Arrange
        var envelope = CreateInflationEnvelope();

        // Act
        var transaction = Transaction.FromEnvelopeXdr(ToBase64(envelope));

        // Assert
        CollectionAssert.AreEqual(ComputeHash(envelope.V1.Tx, Network.Test()), transaction.Hash(Network.Test()));
    }

    /// <summary>
    ///     Verifies that a transaction with inflation operations re-encodes to the identical envelope.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithInflationOperations_ReEncodesUnchanged()
    {
        // Arrange
        var envelopeBase64 = ToBase64(CreateInflationEnvelope());

        // Act
        var transaction = Transaction.FromEnvelopeXdr(envelopeBase64);

        // Assert
        Assert.AreEqual(envelopeBase64, transaction.ToEnvelopeXdrBase64());
    }

    /// <summary>
    ///     Verifies that inflation operations decode to <see cref="InflationOperation" /> with their source account
    ///     and the low threshold.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithInflationOperations_ExposesOperationFields()
    {
        // Act
        var transaction = Transaction.FromEnvelopeXdr(ToBase64(CreateInflationEnvelope()));

        // Assert
        Assert.AreEqual(2, transaction.Operations.Length);
        var withoutSource = (InflationOperation)transaction.Operations[0];
        var withSource = (InflationOperation)transaction.Operations[1];
        Assert.IsNull(withoutSource.SourceAccount);
        Assert.IsNotNull(withSource.SourceAccount);
        Assert.AreEqual(OperationSource.AccountId, withSource.SourceAccount.AccountId);
        Assert.AreEqual(OperationThreshold.LOW, withoutSource.Threshold);
    }

    /// <summary>
    ///     Verifies that a V0 envelope with inflation operations decodes, hashes the way stellar-core hashes a V0
    ///     transaction, and re-encodes to the identical V0 envelope. Inflation ended in protocol 12, before V1 envelopes
    ///     existed, so every applied inflation transaction is a V0 envelope.
    /// </summary>
    [TestMethod]
    public void FromEnvelopeXdr_WithV0InflationEnvelope_DecodesHashesAndReEncodesUnchanged()
    {
        // Arrange
        var envelope = CreateV0InflationEnvelope();
        var envelopeBase64 = ToBase64(envelope);

        // Act
        var transaction = Transaction.FromEnvelopeXdr(envelopeBase64);

        // Assert
        Assert.AreEqual(2, transaction.Operations.Length);
        Assert.IsInstanceOfType(transaction.Operations[0], typeof(InflationOperation));
        Assert.IsInstanceOfType(transaction.Operations[1], typeof(InflationOperation));
        CollectionAssert.AreEqual(ComputeV0Hash(envelope.V0.Tx, Network.Test()), transaction.Hash(Network.Test()));
        Assert.AreEqual(envelopeBase64, transaction.ToEnvelopeXdrBase64(TransactionBase.TransactionXdrVersion.V0));
    }

    /// <summary>
    ///     Verifies that <see cref="Operation.FromXdr" /> decodes an inflation operation that re-encodes unchanged.
    /// </summary>
    [TestMethod]
    public void FromXdr_WithInflationOperation_ReEncodesUnchanged()
    {
        // Arrange
        var xdrOperation = CreateInflationXdrOperation(OperationSource);
        var writer = new XdrDataOutputStream();
        xdrSDK.Operation.Encode(writer, xdrOperation);

        // Act
        var operation = Operation.FromXdr(xdrOperation);

        // Assert
        Assert.IsInstanceOfType(operation, typeof(InflationOperation));
        Assert.AreEqual(Convert.ToBase64String(writer.ToArray()), operation.ToXdrBase64());
    }

    /// <summary>
    ///     Verifies that consumers cannot construct an <see cref="InflationOperation" />, so the SDK still builds no
    ///     inflation operations.
    /// </summary>
    [TestMethod]
    public void InflationOperation_HasNoAccessibleConstructor()
    {
        // Act
        var constructors = typeof(InflationOperation).GetConstructors(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);

        // Assert
        Assert.AreEqual(1, constructors.Length);
        Assert.IsTrue(constructors[0].IsPrivate);
    }

    private static TransactionEnvelope CreateInflationEnvelope()
    {
        var envelope = TransactionEnvelope.Decode(new XdrDataInputStream(Convert.FromBase64String(TemplateEnvelope)));
        envelope.V1.Tx.Operations =
        [
            CreateInflationXdrOperation(null),
            CreateInflationXdrOperation(OperationSource),
        ];
        return envelope;
    }

    /// <summary>
    ///     Builds a V0 envelope with the template's source account, sequence number and signatures, and two inflation
    ///     operations.
    /// </summary>
    private static TransactionEnvelope CreateV0InflationEnvelope()
    {
        var template = TransactionEnvelope.Decode(new XdrDataInputStream(Convert.FromBase64String(TemplateEnvelope)));
        var tx = template.V1.Tx;
        return new TransactionEnvelope
        {
            Discriminant = EnvelopeType.Create(EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX_V0),
            V0 = new TransactionV0Envelope
            {
                Tx = new TransactionV0
                {
                    SourceAccountEd25519 = tx.SourceAccount.Ed25519,
                    Fee = tx.Fee,
                    SeqNum = tx.SeqNum,
                    TimeBounds = tx.Cond.TimeBounds,
                    Memo = tx.Memo,
                    Operations =
                    [
                        CreateInflationXdrOperation(null),
                        CreateInflationXdrOperation(OperationSource),
                    ],
                    Ext = new TransactionV0.TransactionV0Ext { Discriminant = 0 },
                },
                Signatures = template.V1.Signatures,
            },
        };
    }

    private static xdrSDK.Operation CreateInflationXdrOperation(KeyPair? source)
    {
        return new xdrSDK.Operation
        {
            SourceAccount = source?.MuxedAccount,
            Body = new xdrSDK.Operation.OperationBody
            {
                Discriminant = OperationType.Create(OperationType.OperationTypeEnum.INFLATION),
            },
        };
    }

    private static string ToBase64(TransactionEnvelope envelope)
    {
        var writer = new XdrDataOutputStream();
        TransactionEnvelope.Encode(writer, envelope);
        return Convert.ToBase64String(writer.ToArray());
    }

    /// <summary>
    ///     Computes the hash stellar-core gives a V0 transaction,
    ///     <c>SHA-256(SHA-256(passphrase) || ENVELOPE_TYPE_TX || KEY_TYPE_ED25519 || TransactionV0)</c>, straight from the
    ///     XDR, without the SDK's transaction classes.
    /// </summary>
    private static byte[] ComputeV0Hash(TransactionV0 transaction, Network network)
    {
        var writer = new XdrDataOutputStream();
        writer.Write(SHA256.HashData(Encoding.UTF8.GetBytes(network.NetworkPassphrase)));
        EnvelopeType.Encode(writer, EnvelopeType.Create(EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX));
        CryptoKeyType.Encode(writer, CryptoKeyType.Create(CryptoKeyType.CryptoKeyTypeEnum.KEY_TYPE_ED25519));
        TransactionV0.Encode(writer, transaction);
        return SHA256.HashData(writer.ToArray());
    }

    /// <summary>
    ///     Computes <c>SHA-256(SHA-256(passphrase) || ENVELOPE_TYPE_TX || Transaction)</c> straight from the XDR,
    ///     without the SDK's transaction classes.
    /// </summary>
    private static byte[] ComputeHash(xdrSDK.Transaction transaction, Network network)
    {
        var writer = new XdrDataOutputStream();
        writer.Write(SHA256.HashData(Encoding.UTF8.GetBytes(network.NetworkPassphrase)));
        EnvelopeType.Encode(writer, EnvelopeType.Create(EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX));
        xdrSDK.Transaction.Encode(writer, transaction);
        return SHA256.HashData(writer.ToArray());
    }
}
