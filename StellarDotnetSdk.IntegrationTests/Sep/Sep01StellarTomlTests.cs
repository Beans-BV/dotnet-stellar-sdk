using System;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.IntegrationTests.Infrastructure;
using StellarDotnetSdk.Sep.Sep0001;

namespace StellarDotnetSdk.IntegrationTests.Sep;

[TestFixture]
[CancelAfter(90_000)]
public class Sep01StellarTomlTests : IntegrationTestBase
{
    [Test]
    public async Task StellarToml_FromRealAnchorDomain_ParsesServicesAndCurrencies()
    {
        var domain = TestnetConfig.Sep10HomeDomain;
        using var http = new HttpClient { Timeout = TestnetConfig.HttpRequestTimeout };

        // Fetch the file once without the SDK: when that fails the anchor is down, which is not an SDK regression.
        // After it succeeds, an SDK failure to fetch or parse the same file fails the test.
        string raw;
        try
        {
            raw = await http.GetStringAsync($"https://{domain}/.well-known/stellar.toml");
        }
        catch (Exception ex) when (IsTransientBackendError(ex))
        {
            Assert.Inconclusive($"The stellar.toml of '{domain}' is unavailable: {ex.Message}");
            return;
        }

        var toml = await StellarToml.FromDomainAsync(domain, http);

        var general = toml.GeneralInformation;
        general.NetworkPassphrase.Should().Be(TestnetConfig.NetworkPassphrase);
        StrKey.IsValidEd25519PublicKey(general.SigningKey!).Should().BeTrue();
        new Uri(general.WebAuthEndpoint!).Scheme.Should().Be(Uri.UriSchemeHttps);
        raw.Should().Contain($"\"{general.SigningKey}\"").And.Contain($"\"{general.WebAuthEndpoint}\"");
        toml.Documentation!.OrgName.Should().NotBeNullOrWhiteSpace();

        var currencyTables = raw.Split("[[CURRENCIES]]").Length - 1;
        currencyTables.Should().BeGreaterThan(0);
        toml.Currencies.Should().HaveCount(currencyTables);
        toml.Currencies.Should().OnlyContain(c => !string.IsNullOrEmpty(c.Code));
    }
}
