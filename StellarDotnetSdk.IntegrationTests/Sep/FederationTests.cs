using System;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using StellarDotnetSdk.Federation;
using StellarDotnetSdk.IntegrationTests.Infrastructure;

namespace StellarDotnetSdk.IntegrationTests.Sep;

[TestFixture]
[NonParallelizable] // FederationServer keeps its HttpClient in a static field
[CancelAfter(90_000)]
public class FederationTests : IntegrationTestBase
{
    [Test]
    public async Task Federation_FromRealDomain_DiscoversServerAndResolvesAddress()
    {
        var address = TestnetConfig.FederationAddress;
        var domain = address.Split('*')[1];
        using var http = new HttpClient { Timeout = TestnetConfig.HttpRequestTimeout };
        // Some hosts, including the default one, answer 403 to a request without a User-Agent; HttpClient sends none.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("stellar-dotnet-sdk-integration-tests");
        // FederationServer has no client until one is set, and only an instance can set it.
        _ = new FederationServer($"https://{domain}/federation", domain) { HttpClient = http };

        // Make both requests once without the SDK: when one fails the domain is down or dropped the address, which is
        // not an SDK regression. After they succeed, any SDK failure fails the test. ResolveAddress reports its own
        // mistakes and an outage with the same exceptions, so the exception cannot tell the two apart.
        try
        {
            var raw = await http.GetStringAsync($"https://{domain}/.well-known/stellar.toml");
            var endpoint = Regex.Match(raw, "^FEDERATION_SERVER\\s*=\\s*\"([^\"]+)\"", RegexOptions.Multiline);
            if (!endpoint.Success)
            {
                Assert.Inconclusive($"The stellar.toml of '{domain}' no longer names a federation server.");
            }
            await http.GetStringAsync($"{endpoint.Groups[1].Value}?q={Uri.EscapeDataString(address)}&type=name");
        }
        catch (Exception ex) when (IsTransientBackendError(ex))
        {
            Assert.Inconclusive($"The federation service of '{domain}' is unavailable: {ex.Message}");
        }

        var server = await FederationServer.CreateForDomain(domain);
        var resolved = await server.ResolveAddress(address);

        resolved.StellarAddress.Should().BeEquivalentTo(address, "federation names are case-insensitive");
        StrKey.IsValidEd25519PublicKey(resolved.AccountId).Should().BeTrue();
    }
}
