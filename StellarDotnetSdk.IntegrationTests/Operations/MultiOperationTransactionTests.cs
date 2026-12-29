using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(90_000)]
public class MultiOperationTransactionTests : OperationsTestBase
{
    [Test]
    public async Task MultiOperation_WithSeveralSourceAccounts_AppliesInOrder()
    {
        // One transaction issues an asset end to end: create the holder, trust, pay, tag. Each step needs the
        // one before it, and the trustline and data entry belong to the new account, which co-signs.
        var issuer = await CreateFundedAccountAsync();
        var holder = KeyPair.Random();
        var asset = Asset.CreateNonNativeAsset("MULTI", issuer.AccountId);

        var response = await SubmitAsync(issuer, new[] { holder },
            new CreateAccountOperation(holder, "10"),
            new ChangeTrustOperation(asset, "1000", holder),
            new PaymentOperation(holder, asset, "250"),
            new ManageDataOperation("origin", "multi-op", holder));

        var account = await LoadAccountAsync(holder);
        var received = account.Balances.Single(b => b.AssetCode == "MULTI");
        decimal.Parse(received.BalanceString, CultureInfo.InvariantCulture).Should().Be(250m);
        account.Data.Should().ContainKey("origin");
        var transaction = await Server.Transactions.Transaction(response.Hash!);
        transaction.OperationCount.Should().Be(4);
    }

    [Test]
    public async Task MultiOperation_WhenOneOperationFails_AppliesNone()
    {
        var source = await CreateFundedAccountAsync();

        var response = await SubmitExpectingAnyOutcomeAsync(source, [],
            new ManageDataOperation("rolled back", "yes"),
            new CreateAccountOperation(KeyPair.Random(), "1000000"));

        response.IsSuccess.Should().BeFalse();
        var codes = response.SubmitTransactionResponseExtras!.ExtrasResultCodes!;
        codes.TransactionResultCode.Should().Be("tx_failed");
        codes.OperationsResultCodes.Should().Equal("op_success", "op_underfunded");
        (await LoadAccountAsync(source)).Data.Should().BeEmpty("the first operation must be rolled back");
    }
}
