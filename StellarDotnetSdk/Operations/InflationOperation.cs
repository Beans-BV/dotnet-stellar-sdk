using StellarDotnetSdk.Transactions;
using StellarDotnetSdk.Xdr;

namespace StellarDotnetSdk.Operations;

/// <summary>
///     A decoded <c>INFLATION</c> operation. Inflation was disabled in protocol 12 and the SDK no longer builds the
///     operation, but it still appears in applied transactions, so <see cref="Operation.FromXdr" /> decodes it to this
///     type. The operation has no body.
///     See:
///     <a href="https://developers.stellar.org/docs/learn/glossary#inflation">Inflation</a>
/// </summary>
public sealed class InflationOperation : Operation
{
    private InflationOperation() : base(null)
    {
    }

    /// <inheritdoc />
    public override OperationThreshold Threshold => OperationThreshold.LOW;

    /// <summary>
    ///     Generates the XDR operation body for this operation.
    /// </summary>
    /// <returns>The XDR operation body.</returns>
    public override Xdr.Operation.OperationBody ToOperationBody()
    {
        return new Xdr.Operation.OperationBody
        {
            Discriminant = OperationType.Create(OperationType.OperationTypeEnum.INFLATION),
        };
    }

    /// <summary>
    ///     Creates the decoded representation of an inflation operation.
    /// </summary>
    /// <returns>A new <see cref="InflationOperation" /> instance.</returns>
    internal static InflationOperation FromXdr()
    {
        return new InflationOperation();
    }
}
