using System;
using System.Collections.Concurrent;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Xdr;
using memos_Memo = StellarDotnetSdk.Memos.Memo;
using Operations_Operation = StellarDotnetSdk.Operations.Operation;
using Soroban_SorobanTransactionData = StellarDotnetSdk.Soroban.SorobanTransactionData;

namespace StellarDotnetSdk.Transactions;

/// <summary>
///     Builds Stellar transactions by accumulating operations, preconditions, and memo before creating a signed-ready
///     <see cref="Transaction" /> object.
/// </summary>
public class TransactionBuilder
{
    private const uint BaseFee = 100;

    private readonly BlockingCollection<Operations_Operation> _operations;
    private readonly ITransactionBuilderAccount _sourceAccount;
    private uint _fee;
    private memos_Memo? _memo;
    private TransactionPreconditions _preconditions;
    private Soroban_SorobanTransactionData? _sorobanData;

    /// <summary>
    ///     Construct a new transaction builder.
    /// </summary>
    /// <param name="sourceAccount">
    ///     The source account for this transaction. This account is the account
    ///     who will use a sequence number. When build() is called, the account object's sequence number will be incremented.
    /// </param>
    public TransactionBuilder(ITransactionBuilderAccount sourceAccount)
    {
        _sourceAccount = sourceAccount ??
                         throw new ArgumentNullException(nameof(sourceAccount), "sourceAccount cannot be null");
        _operations = new BlockingCollection<Operations_Operation>();
        _fee = BaseFee;
        _preconditions = new TransactionPreconditions();
    }

    /// <summary>Gets the number of operations added to this builder so far.</summary>
    public int OperationsCount => _operations.Count;

    /// <summary>
    ///     Builds a fee bump transaction using the inner transaction's per-operation fee.
    ///     The total fee is calculated as <c>innerPerOpFee * (numOps + 1)</c>.
    /// </summary>
    /// <param name="feeSource">The account paying the fee.</param>
    /// <param name="inner">The inner transaction to wrap.</param>
    /// <returns>A new <see cref="FeeBumpTransaction" />.</returns>
    /// <exception cref="Exception">Thrown when the inner transaction has no operations.</exception>
    public static FeeBumpTransaction BuildFeeBumpTransaction(IAccountId feeSource, Transaction inner)
    {
        if (inner.Operations.Length == 0)
        {
            throw new Exception("Invalid fee bump transaction, it should contain at least one operation");
        }

        var innerFee = inner.Fee / inner.Operations.Length;
        var feeBumpFee = checked(innerFee * (inner.Operations.Length + 1));

        return new FeeBumpTransaction(feeSource, inner, feeBumpFee);
    }

    /// <summary>
    ///     Builds a fee bump transaction with an explicit per-operation fee.
    ///     The total fee is calculated as <c>fee * (numOps + 1)</c>.
    /// </summary>
    /// <param name="feeSource">The account paying the fee.</param>
    /// <param name="inner">The inner transaction to wrap.</param>
    /// <param name="fee">The per-operation fee in stroops (must be at least the inner transaction's per-operation fee).</param>
    /// <returns>A new <see cref="FeeBumpTransaction" />.</returns>
    /// <exception cref="Exception">Thrown when the inner transaction has no operations or the fee is too low.</exception>
    public static FeeBumpTransaction BuildFeeBumpTransaction(IAccountId feeSource, Transaction inner, long fee)
    {
        if (inner.Operations.Length == 0)
        {
            throw new Exception("Invalid fee bump transaction, it should contain at least one operation");
        }

        var innerFee = inner.Fee / inner.Operations.Length;
        if (fee < innerFee)
        {
            throw new Exception($"Invalid fee, it should be at least {innerFee} stroops");
        }

        var feeBumpFee = checked(fee * (inner.Operations.Length + 1));

        return new FeeBumpTransaction(feeSource, inner, feeBumpFee);
    }

    /// <summary>
    ///     Adds a new operation to this transaction.
    ///     See:
    ///     <a href="https://developers.stellar.org/docs/learn/fundamentals/transactions/list-of-operations">List of Operations</a>
    /// </summary>
    /// <param name="operation">The operation to be added.</param>
    /// <returns>Builder object so you can chain methods.</returns>
    public TransactionBuilder AddOperation(Operations_Operation operation)
    {
        if (operation == null)
        {
            throw new ArgumentNullException(nameof(operation), "operation cannot be null");
        }

        _operations.Add(operation);
        return this;
    }

    /// <summary>
    ///     Sets the preconditions for the transaction, such as time bounds, ledger bounds, and extra signers.
    /// </summary>
    /// <param name="preconditions">The preconditions to apply.</param>
    /// <returns>Builder object so you can chain methods.</returns>
    /// <remarks>
    ///     Preconditions taken from a transaction decoded from XDR (<see cref="Transaction.Preconditions" />) keep that
    ///     transaction's precondition arm: if it was <c>PRECOND_V2</c>, the built transaction uses <c>PRECOND_V2</c>
    ///     too, even when only time bounds (or nothing) are set. It replaces any preconditions set before, including
    ///     time bounds from an earlier <see cref="AddTimeBounds" /> call: set time bounds in
    ///     <paramref name="preconditions" /> or call <see cref="AddTimeBounds" /> after this method, not both, since
    ///     <see cref="AddTimeBounds" /> throws if time bounds are already set. The builder keeps a reference to
    ///     <paramref name="preconditions" /> until <see cref="AddTimeBounds" /> or <see cref="Build" />, whichever comes
    ///     first, so changes made to it before then reach the built transaction; after that the builder works on its
    ///     own copy, and changes made to <paramref name="preconditions" /> no longer reach it.
    /// </remarks>
    public TransactionBuilder AddPreconditions(TransactionPreconditions preconditions)
    {
        _preconditions = preconditions ??
                         throw new ArgumentNullException(nameof(preconditions), "preconditions cannot be null");
        return this;
    }

    /// <summary>
    ///     Adds a memo to this transaction.
    ///     See: https://www.stellar.org/developers/learn/concepts/transactions.html
    /// </summary>
    /// <param name="memo">Memo</param>
    /// <returns>Builder object so you can chain methods.</returns>
    public TransactionBuilder AddMemo(memos_Memo memo)
    {
        if (_memo != null)
        {
            throw new ArgumentException("Memo has been already added.", nameof(memo));
        }

        _memo = memo ?? throw new ArgumentNullException(nameof(memo), "memo cannot be null");

        return this;
    }

    /// <summary>
    ///     Adds a time-bounds to this transaction.
    ///     See: https://www.stellar.org/developers/learn/concepts/transactions.html
    /// </summary>
    /// <param name="timeBounds">timeBounds</param>
    /// <returns>Builder object so you can chain methods.</returns>
    /// <remarks>
    ///     The builder sets the time bounds on its own copy of its preconditions, so this method does not change the
    ///     instance passed to <see cref="AddPreconditions" /> or a transaction already built by this builder.
    /// </remarks>
    public TransactionBuilder AddTimeBounds(TimeBounds timeBounds)
    {
        if (timeBounds == null)
        {
            throw new ArgumentNullException(nameof(timeBounds), "timeBounds cannot be null");
        }

        if (_preconditions.TimeBounds != null)
        {
            throw new Exception("TimeBounds already set.");
        }

        // Set the time bounds on a copy, so neither the instance passed to AddPreconditions (which may belong to a
        // decoded transaction) nor a transaction already built from this builder changes.
        var preconditions = _preconditions.Copy();
        preconditions.TimeBounds = timeBounds;
        _preconditions = preconditions;

        return this;
    }

    /// <summary>
    ///     Set the transaction fee (in Stroops) per operation.
    ///     See: https://www.stellar.org/developers/learn/concepts/transactions.html
    /// </summary>
    /// <param name="fee">fee (in Stroops) for each operation in the transaction</param>
    /// <returns>Builder object so you can chain methods.</returns>
    public TransactionBuilder SetFee(uint fee)
    {
        if (_fee <= 0)
        {
            throw new ArgumentException("Fee must be a positive amount", nameof(fee));
        }

        _fee = fee;

        return this;
    }

    /// <summary>
    ///     Sets the transaction's internal <see cref="Soroban.SorobanTransactionData" /> (resources, footprint, etc.).
    /// </summary>
    /// <param name="sorobanData">an <see cref="Soroban.SorobanTransactionData" /> object containing the data.</param>
    /// <returns>Builder object so you can chain methods.</returns>
    /// <seealso
    ///     href="https://soroban.stellar.org/docs/fundamentals-and-concepts/invoking-contracts-with-transactions#transaction-resources" />
    public TransactionBuilder SetSorobanTransactionData(Soroban_SorobanTransactionData sorobanData)
    {
        _sorobanData = sorobanData;
        return this;
    }

    /// <summary>
    ///     Builds a transaction. It will increment sequence number of the source account.
    /// </summary>
    /// <remarks>
    ///     The transaction gets its own copy of the builder's preconditions, so it does not change when the instance
    ///     passed to <see cref="AddPreconditions" />, this builder, or another transaction it built changes later.
    /// </remarks>
    /// <returns></returns>
    public Transaction Build()
    {
        var operations = _operations.ToArray();

        //var totalFee = operations.Length * _fee;
        var opsCount = Convert.ToUInt32(operations.Length);
        var totalFee = checked(opsCount * _fee);
        // Give the transaction its own copy, so later changes to the instance passed to AddPreconditions, to another
        // transaction built by this builder, or to this builder do not change its bytes and hash.
        var transaction = new Transaction(_sourceAccount.MuxedAccount, totalFee,
            _sourceAccount.IncrementedSequenceNumber, operations, _memo, _preconditions.Copy(), _sorobanData);
        // Increment sequence number when there were no exceptions when creating a transaction
        _sourceAccount.IncrementSequenceNumber();
        return transaction;
    }

    /// <summary>
    ///     Decodes a <see cref="TransactionBase" /> (either <see cref="Transaction" /> or <see cref="FeeBumpTransaction" />)
    ///     from a base64-encoded XDR transaction envelope string.
    /// </summary>
    /// <param name="envelope">The base64-encoded XDR transaction envelope.</param>
    /// <returns>The decoded transaction.</returns>
    public static TransactionBase FromEnvelopeXdr(string envelope)
    {
        var bytes = Convert.FromBase64String(envelope);

        var transactionEnvelope = TransactionEnvelope.Decode(new XdrDataInputStream(bytes));
        return FromEnvelopeXdr(transactionEnvelope);
    }

    /// <summary>
    ///     Decodes a <see cref="TransactionBase" /> from a <see cref="TransactionEnvelope" /> XDR object.
    ///     Supports V0, V1, and fee bump envelope types.
    /// </summary>
    /// <param name="envelope">The XDR transaction envelope.</param>
    /// <returns>The decoded transaction.</returns>
    /// <exception cref="ArgumentException">Thrown when the envelope type is unknown.</exception>
    public static TransactionBase FromEnvelopeXdr(TransactionEnvelope envelope)
    {
        return envelope.Discriminant.InnerValue switch
        {
            EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX_V0 => Transaction.FromEnvelopeXdr(envelope),
            EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX => Transaction.FromEnvelopeXdr(envelope),
            EnvelopeType.EnvelopeTypeEnum.ENVELOPE_TYPE_TX_FEE_BUMP => FeeBumpTransaction.FromEnvelopeXdr(envelope),
            _ => throw new ArgumentException($"Unknown envelope type {envelope.Discriminant.InnerValue}"),
        };
    }
}