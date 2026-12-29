using System;

namespace StellarDotnetSdk.IntegrationTests.Infrastructure;

/// <summary>
///     Central, environment-overridable configuration for the integration tests.
///     Defaults point at the public Stellar Testnet; CI may override via env vars
///     (e.g. to route the data plane through an authenticated provider like Blockdaemon).
/// </summary>
public static class TestnetConfig
{
    /// <summary>Horizon base URL for all reads and submissions. Override to a provider endpoint.</summary>
    public static string HorizonUrl => Env("INTEGRATION_HORIZON_URL", "https://horizon-testnet.stellar.org");

    /// <summary>
    ///     Optional bearer token for <see cref="HorizonUrl" /> (e.g. a Blockdaemon API key).
    ///     Null when unset, in which case requests are unauthenticated.
    /// </summary>
    public static string? HorizonToken => EnvOrNull("INTEGRATION_HORIZON_TOKEN");

    /// <summary>
    ///     Horizon base URL used only for Friendbot funding. Defaults to Stellar's public Testnet,
    ///     which hosts the Friendbot faucet; most providers (Blockdaemon included) do not, so funding
    ///     stays here even when <see cref="HorizonUrl" /> points elsewhere.
    /// </summary>
    public static string FriendbotUrl => Env("INTEGRATION_FRIENDBOT_URL", "https://horizon-testnet.stellar.org");

    /// <summary>
    ///     Stellar RPC (formerly Soroban RPC) base URL. Consumed by the Soroban fixtures.
    ///     The public Testnet host is still <c>soroban-testnet.stellar.org</c> despite the renamed term.
    /// </summary>
    public static string StellarRpcUrl => Env("INTEGRATION_STELLAR_RPC_URL", "https://soroban-testnet.stellar.org");

    /// <summary>Optional bearer token for <see cref="StellarRpcUrl" />. Null when unset.</summary>
    public static string? StellarRpcToken => EnvOrNull("INTEGRATION_STELLAR_RPC_TOKEN");

    /// <summary>
    ///     Home domain of the anchor used by the SEP-10 auth test and the SEP-1 stellar.toml test. Defaults to SDF's
    ///     reference Testnet anchor; <c>ClientWebAuth.FromDomainAsync</c> discovers the auth endpoint
    ///     and signing key from this domain's stellar.toml.
    /// </summary>
    public static string Sep10HomeDomain => Env("INTEGRATION_SEP10_HOME_DOMAIN", "testanchor.stellar.org");

    /// <summary>
    ///     Federation address resolved by the federation test, as <c>name*domain</c>. SDF's Testnet anchor hosts no
    ///     federation server, so the default is an address on a public Mainnet one; the lookup only reads.
    /// </summary>
    public static string FederationAddress => Env("INTEGRATION_FEDERATION_ADDRESS", "test*lobstr.co");

    /// <summary>
    ///     Per-request HTTP timeout for the main Horizon <c>Server</c> and the Stellar RPC client.
    ///     The SDK's default client sets no timeout (HttpClient's ~100s default), so a stalled call
    ///     would hang far past a fixture's budget; this caps each request. Env override is in seconds.
    ///     Deliberately NOT applied to the Friendbot funding client, which keeps the ~100s default to leave
    ///     slow funding time to finish (a timeout there is reported Inconclusive, without a retry).
    /// </summary>
    public static TimeSpan HttpRequestTimeout =>
        TimeSpan.FromSeconds(EnvInt("INTEGRATION_HTTP_TIMEOUT_SECONDS", 45));

    public static string NetworkPassphrase => Network.TestnetPassphrase;

    private static string Env(string key, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static int EnvInt(string key, int fallback)
    {
        var value = Environment.GetEnvironmentVariable(key);
        return int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
    }

    private static string? EnvOrNull(string key)
    {
        var value = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}