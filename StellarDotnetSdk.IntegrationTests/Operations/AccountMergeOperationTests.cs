using System.Globalization;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Requests;
using StellarDotnetSdk.Responses.Results;

namespace StellarDotnetSdk.IntegrationTests.Operations;

[TestFixture]
[CancelAfter(60_000)]
public class AccountMergeOperationTests : OperationsTestBase
{
    [Test]
    public async Task AccountMerge_MovesBalanceAndRemovesSourceAccount()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        var source = accounts[0];
        var destination = accounts[1];
        var native = new AssetTypeNative();
        var before = await AssetBalanceAsync(destination, native);

        var response = await SubmitAsync(source, new AccountMergeOperation(destination));

        var merged = decimal.Parse(
            OperationResultAt<AccountMergeSuccess>(response, 0).SourceAccountBalance, CultureInfo.InvariantCulture);
        merged.Should().BeGreaterThan(0m);
        var after = await AssetBalanceAsync(destination, native);
        after.Should().Be(before + merged, "the destination receives exactly the merged balance");

        var loadSource = () => Server.Accounts.Account(source.AccountId);
        (await loadSource.Should().ThrowAsync<HttpResponseException>("the source account no longer exists"))
            .Which.StatusCode.Should().Be(404);
    }
}
