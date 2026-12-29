using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(60_000)]
public class BumpSequenceOperationTests : OperationsTestBase
{
    [Test]
    public async Task BumpSequence_RaisesSequenceNumberAndIgnoresLowerTarget()
    {
        var account = await CreateFundedAccountAsync();
        var target = (await LoadAccountAsync(account)).SequenceNumber + 1_000;

        await SubmitAsync(account, new BumpSequenceOperation(target));
        (await LoadAccountAsync(account)).SequenceNumber.Should().Be(target);

        // A target below the current sequence succeeds without effect; only the transaction itself uses one number.
        // That this transaction is accepted also shows the bumped sequence number is usable.
        await SubmitAsync(account, new BumpSequenceOperation(target - 500));
        (await LoadAccountAsync(account)).SequenceNumber.Should().Be(target + 1);
    }
}
