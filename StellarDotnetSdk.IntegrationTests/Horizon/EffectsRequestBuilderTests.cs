using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Requests;
using StellarDotnetSdk.Responses.Effects;

namespace StellarDotnetSdk.IntegrationTests.Horizon;

/// <summary>
///     Reads the effects of one native payment, made once per fixture between two fresh accounts, through
///     the account, transaction, operation and ledger filters of <c>/effects</c>.
/// </summary>
[TestFixture]
[CancelAfter(90_000)]
public class EffectsRequestBuilderTests : OperationsTestBase
{
    [OneTimeSetUp]
    public async Task ProvisionPaymentAsync()
    {
        var accounts = await Task.WhenAll(CreateFundedAccountAsync(), CreateFundedAccountAsync());
        _source = accounts[0];
        _destination = accounts[1];

        var payment = await SubmitAsync(_source, new PaymentOperation(_destination, new AssetTypeNative(), "3"));
        _transactionHash = payment.Hash!;
        _ledger = payment.Ledger!.Value;
    }

    private KeyPair _source = null!;
    private KeyPair _destination = null!;
    private string _transactionHash = null!;
    private long _ledger;

    /// <summary>The payment's two effects: the source is debited and the destination credited 3 XLM.</summary>
    private void ShouldBeThePaymentEffects(IReadOnlyCollection<EffectResponse> effects)
    {
        effects.Should().HaveCount(2);
        var debit = effects.OfType<AccountDebitedEffectResponse>().Should().ContainSingle().Subject;
        debit.Account.Should().Be(_source.AccountId);
        debit.Asset.Should().Be(new AssetTypeNative());
        decimal.Parse(debit.Amount, CultureInfo.InvariantCulture).Should().Be(3m);

        var credit = effects.OfType<AccountCreditedEffectResponse>().Should().ContainSingle().Subject;
        credit.Account.Should().Be(_destination.AccountId);
        credit.Asset.Should().Be(new AssetTypeNative());
        decimal.Parse(credit.Amount, CultureInfo.InvariantCulture).Should().Be(3m);
    }

    [Test]
    public async Task Effects_ForAccount_StartWithAccountCreated()
    {
        var page = await Server.Effects
            .ForAccount(_destination.AccountId)
            .Order(OrderDirection.ASC)
            .Execute();

        var created = page.Records.First().Should().BeOfType<AccountCreatedEffectResponse>().Subject;
        created.Account.Should().Be(_destination.AccountId);
        decimal.Parse(created.StartingBalance, CultureInfo.InvariantCulture).Should().BePositive();
        page.Records.OfType<AccountCreditedEffectResponse>().Should().ContainSingle(
            "the destination's only credit after creation is the fixture's payment");
    }

    [Test]
    public async Task Effects_ForTransaction_AreThePaymentEffects()
    {
        var page = await Server.Effects.ForTransaction(_transactionHash).Execute();

        ShouldBeThePaymentEffects(page.Records);
    }

    [Test]
    public async Task Effects_ForOperation_AreThePaymentEffects()
    {
        var operations = await Server.Operations.ForTransaction(_transactionHash).Execute();
        var operation = operations.Records.Should().ContainSingle().Subject;

        var page = await Server.Effects.ForOperation(operation.Id).Execute();

        ShouldBeThePaymentEffects(page.Records);
        page.Records.Should().OnlyContain(e => e.Links.Operation.Href.EndsWith(
            "/operations/" + operation.Id.ToString(CultureInfo.InvariantCulture)));
    }

    [Test]
    public async Task Effects_ForLedger_IncludeThePaymentEffects()
    {
        // Other Testnet traffic shares the ledger, so walk its effects (bounded) and pick out ours.
        const int pageSize = 200;
        var ours = new List<EffectResponse>();
        var page = await Server.Effects.ForLedger(_ledger).Limit(pageSize).Execute();
        for (var pages = 0; pages < 10; pages++)
        {
            ours.AddRange(page.Records.Where(e =>
                e.Account == _source.AccountId || e.Account == _destination.AccountId));
            if (page.Records.Count < pageSize)
            {
                break;
            }
            page = await page.NextPage()!;
        }

        ShouldBeThePaymentEffects(ours);
    }
}