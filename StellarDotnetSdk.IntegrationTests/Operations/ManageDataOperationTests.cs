using System;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(60_000)]
public class ManageDataOperationTests : OperationsTestBase
{
    [Test]
    public async Task ManageData_CreateUpdateDelete()
    {
        const string name = "integration key";
        var account = await CreateFundedAccountAsync();

        await SubmitAsync(account, new ManageDataOperation(name, "first"));
        var created = await Server.Accounts.AccountData(account.AccountId, name);
        created.ValueDecoded.Should().Be("first");

        // Bytes that are not valid UTF-8 must reach the ledger unchanged.
        var bytes = new byte[] { 0x00, 0xFF, 0xFE, 0x80, 0x01 };
        await SubmitAsync(account, new ManageDataOperation(name, bytes));
        var updated = await LoadAccountAsync(account);
        updated.Data.Should().ContainSingle("the same entry should be updated").Which.Key.Should().Be(name);
        Convert.FromBase64String(updated.Data[name]).Should().Equal(bytes);

        await SubmitAsync(account, new ManageDataOperation(name, (byte[]?)null));
        var deleted = await LoadAccountAsync(account);
        deleted.Data.Should().BeEmpty();
        deleted.SubentryCount.Should().Be(0);
    }
}
