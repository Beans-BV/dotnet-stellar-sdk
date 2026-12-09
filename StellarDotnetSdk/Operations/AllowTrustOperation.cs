using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Transactions;
using StellarDotnetSdk.Xdr;

namespace StellarDotnetSdk.Operations;

/// <summary>
///     A decoded <c>ALLOW_TRUST</c> operation. The operation is deprecated in favor of
///     <see cref="SetTrustlineFlagsOperation" /> and the SDK no longer builds it, but it still appears in applied
///     transactions, so <see cref="Operation.FromXdr" /> decodes it to this type.
///     <para>
///         The operation keeps the XDR body it was decoded from and writes it back unchanged, so it does not change the
///         bytes or hash of a decoded transaction.
///     </para>
///     See:
///     <a href="https://developers.stellar.org/docs/learn/fundamentals/transactions/list-of-operations#allow-trust">
///         Allow Trust
///     </a>
/// </summary>
/// <remarks>
///     Unlike <see cref="Responses.Operations.AllowTrustOperationResponse" />, this type is deliberately not marked
///     <c>[Obsolete]</c>. It only exists so that historical transactions can be decoded, and code
///     that reads them has to name it, so an obsolete warning would fall on exactly the callers it is meant for.
/// </remarks>
public sealed class AllowTrustOperation : Operation
{
    private readonly byte[] _encodedAllowTrustOp;

    private AllowTrustOperation(byte[] encodedAllowTrustOp, AllowTrustOp allowTrustOp) : base(null)
    {
        _encodedAllowTrustOp = encodedAllowTrustOp;
        Trustor = KeyPair.FromXdrPublicKey(allowTrustOp.Trustor.InnerValue);
        // FromXdr encodes allowTrustOp first, and AssetCode.Encode accepts only the alphanum-4 and alphanum-12 types.
        AssetCode = Util.PaddedByteArrayToString(
            allowTrustOp.Asset.Discriminant.InnerValue == AssetType.AssetTypeEnum.ASSET_TYPE_CREDIT_ALPHANUM4
                ? allowTrustOp.Asset.AssetCode4.InnerValue
                : allowTrustOp.Asset.AssetCode12.InnerValue);
        Authorize = allowTrustOp.Authorize.InnerValue;
    }

    /// <summary>
    ///     The account whose trustline the operation authorizes or deauthorizes.
    /// </summary>
    public KeyPair Trustor { get; }

    /// <summary>
    ///     The code of the asset whose trustline the operation changes. The asset's issuer is the Ed25519 account behind
    ///     the operation's <see cref="Operation.SourceAccount" />, or behind the transaction's source account when the
    ///     operation has none. Read it from <see cref="IAccountId.SigningKey" />: when the source is muxed,
    ///     <see cref="IAccountId.AccountId" /> is its <c>M...</c> address, not the issuer's <c>G...</c> address. This is
    ///     the code up to its first NUL byte; the full padded code is kept in the XDR body.
    /// </summary>
    public string AssetCode { get; }

    /// <summary>
    ///     The <c>authorize</c> value exactly as encoded: <c>0</c> to deauthorize,
    ///     <see cref="TrustLineFlags.TrustLineFlagsEnum.AUTHORIZED_FLAG" /> to authorize, or
    ///     <see cref="TrustLineFlags.TrustLineFlagsEnum.AUTHORIZED_TO_MAINTAIN_LIABILITIES_FLAG" /> to authorize to
    ///     maintain liabilities only.
    /// </summary>
    public uint Authorize { get; }

    /// <inheritdoc />
    public override OperationThreshold Threshold => OperationThreshold.LOW;

    /// <summary>
    ///     Returns the XDR body this operation was decoded from.
    /// </summary>
    /// <returns>A new copy of the decoded XDR operation body.</returns>
    public override Xdr.Operation.OperationBody ToOperationBody()
    {
        return new Xdr.Operation.OperationBody
        {
            Discriminant = OperationType.Create(OperationType.OperationTypeEnum.ALLOW_TRUST),
            AllowTrustOp = AllowTrustOp.Decode(new XdrDataInputStream(_encodedAllowTrustOp)),
        };
    }

    /// <summary>
    ///     Creates the decoded representation of an <see cref="AllowTrustOp" />, keeping a private encoded copy of it.
    /// </summary>
    /// <param name="allowTrustOp">The XDR AllowTrustOp object.</param>
    /// <returns>A new <see cref="AllowTrustOperation" /> instance.</returns>
    internal static AllowTrustOperation FromXdr(AllowTrustOp allowTrustOp)
    {
        var writer = new XdrDataOutputStream();
        AllowTrustOp.Encode(writer, allowTrustOp);
        return new AllowTrustOperation(writer.ToArray(), allowTrustOp);
    }
}
