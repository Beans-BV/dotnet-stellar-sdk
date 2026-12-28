using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using NUnit.Framework;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Exceptions;
using StellarDotnetSdk.Requests;
using StellarDotnetSdk.Responses;

namespace StellarDotnetSdk.IntegrationTests.Infrastructure;

/// <summary>
///     Base class for Testnet integration tests. Owns the Server clients per test-class
///     lifecycle and configures the Testnet network.
///     <para>
///         <see cref="Server" /> handles all reads and submissions and may be routed to an
///         authenticated provider (e.g. Blockdaemon) via <c>INTEGRATION_HORIZON_URL</c> +
///         <c>INTEGRATION_HORIZON_TOKEN</c>. Friendbot funding uses a separate client
///         (<see cref="_fundingServer" />) pinned to Stellar's public Testnet, because the
///         Friendbot faucet is SDF-only and not hosted by most providers.
///     </para>
///     <para>
///         The fixtures' <c>[CancelAfter]</c> budgets are documentation of expected worst-case
///         duration, not enforcement: NUnit cancellation is cooperative and these tests do not
///         observe the injected token, so a late test is neither aborted nor failed by the
///         attribute. Actual bounding comes from the per-request HTTP timeout
///         (<see cref="TestnetConfig.HttpRequestTimeout" />) plus the helpers' retry deadlines.
///     </para>
/// </summary>
public abstract class IntegrationTestBase
{
    private static readonly TimeSpan[] BackoffDelays =
    {
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(9),
    };

    // Upper bound on a single honored Retry-After wait, so one server-advised delay
    // cannot blow a test's [CancelAfter] budget.
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(15);

    /// <summary>Client used solely for Friendbot funding, pinned to a faucet-capable Horizon.</summary>
    private Server _fundingServer = null!;

    /// <summary>HTTP client backing <see cref="Server" />; owned here so we can give it a per-request timeout.</summary>
    private HttpClient _horizonHttp = null!;

    /// <summary>Client for reads and submissions; honors the optional Horizon bearer token.</summary>
    protected Server Server = null!;

    [OneTimeSetUp]
    public void BaseOneTimeSetUp()
    {
        Network.UseTestNetwork();
        // Give the main client a per-request timeout so a stalled Horizon call fails fast instead of
        // hanging on HttpClient's ~100s default. The Friendbot client keeps the default, to leave slow
        // funding time to finish; FundWithRetryAsync reports a timeout as Inconclusive.
        _horizonHttp = new DefaultStellarSdkHttpClient(TestnetConfig.HorizonToken)
        {
            Timeout = TestnetConfig.HttpRequestTimeout,
        };
        Server = new Server(TestnetConfig.HorizonUrl, _horizonHttp);
        _fundingServer = new Server(TestnetConfig.FriendbotUrl);
    }

    [OneTimeTearDown]
    public void BaseOneTimeTearDown()
    {
        Server.Dispose();
        _fundingServer.Dispose();
        _horizonHttp.Dispose();
    }

    /// <summary>
    ///     Generates a fresh random keypair and funds it via the Testnet Friendbot.
    ///     Retries on transient errors (up to 4 attempts: an initial try plus 3 retries with 1s/3s/9s backoff),
    ///     except a request timeout. Reports <see cref="Assert.Inconclusive(string)" /> when funding still fails.
    /// </summary>
    protected async Task<KeyPair> CreateFundedAccountAsync()
    {
        var keyPair = KeyPair.Random();
        await FundWithRetryAsync(keyPair.AccountId);
        return keyPair;
    }

    /// <summary>
    ///     True for errors that indicate backend/network trouble (per-request timeout, connection
    ///     failure, 429/5xx status) rather than an SDK regression. Horizon and Stellar RPC share the
    ///     same response handling, so the classification applies to both; Horizon transaction submission
    ///     throws its own exceptions for 504 and other 5xx. Callers retry these and,
    ///     when sustained, map them to <see cref="Assert.Inconclusive(string)" /> per the suite's
    ///     flakiness policy. Other HTTP status errors (4xx) stay hard failures — they indicate a
    ///     malformed request, not flake.
    /// </summary>
    protected static bool IsTransientBackendError(Exception ex)
    {
        return ex is TaskCanceledException
            or HttpRequestException
            or ServiceUnavailableException
            or TooManyRequestsException
            or HttpResponseException { StatusCode: >= 500 }
            or SubmitTransactionTimeoutResponseException
            or SubmitTransactionUnknownResponseException { Code: >= HttpStatusCode.InternalServerError };
    }

    /// <summary>The most recent ledger Horizon has ingested.</summary>
    protected async Task<LedgerResponse> GetLatestLedgerAsync()
    {
        return (await Server.Ledgers.Order(OrderDirection.DESC).Limit(1).Execute()).Records[0];
    }

    /// <summary>
    ///     Loads the on-chain account state for the given keypair (sequence number, balances, etc),
    ///     retrying briefly on 404 and on transient Horizon errors. Accounts are funded via the
    ///     Friendbot Horizon; when <see cref="Server" /> is routed to a different provider instance,
    ///     the read side can briefly trail the funding side. A sustained miss is reported
    ///     <see cref="Assert.Inconclusive(string)" /> (cross-instance ingestion lag or Horizon
    ///     outage, not an SDK regression).
    /// </summary>
    protected async Task<AccountResponse> LoadAccountAsync(KeyPair keyPair)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        Exception? last = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                return await Server.Accounts.Account(keyPair.AccountId);
            }
            catch (Exception ex) when (ex is HttpResponseException { StatusCode: 404 } ||
                                       IsTransientBackendError(ex))
            {
                last = ex;
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }

        Assert.Inconclusive(
            $"Horizon did not return account {keyPair.AccountId} within 30s of funding " +
            $"(cross-instance ingestion lag or Horizon outage, not an SDK regression). {last?.Message}");
        return null!; // unreachable — Assert.Inconclusive throws
    }

    private async Task FundWithRetryAsync(string accountId)
    {
        Exception? lastException = null;

        // One initial attempt, then one retry after each backoff delay (BackoffDelays.Length + 1 total).
        var totalAttempts = BackoffDelays.Length + 1;
        var attempt = 0;
        while (attempt < totalAttempts)
        {
            // Server-advised Retry-After for this attempt, if the failure carried one.
            TimeSpan? retryAfter = null;

            try
            {
                var response = await _fundingServer.TestNetFriendBot.FundAccount(accountId).Execute();
                if (!string.IsNullOrEmpty(response.Hash))
                {
                    return;
                }

                // Friendbot returned a body without Hash (e.g. error envelope).
                lastException = new InvalidOperationException(
                    $"Friendbot did not return a transaction hash for {accountId}. " +
                    $"Status={response.Status}, Title={response.Title}, Detail={response.Detail}");
            }
            catch (HttpResponseException ex) when (ex.StatusCode == 400 && attempt > 0)
            {
                // An earlier attempt failed in transit but did fund the account: Friendbot answers 400 for
                // an account it has already funded.
                return;
            }
            catch (TaskCanceledException ex)
            {
                // Each timeout takes HttpClient's ~100s default, so retrying could use up the CI job's time.
                lastException = ex;
                attempt++;
                break;
            }
            catch (Exception ex) when (IsTransientBackendError(ex))
            {
                lastException = ex;
                retryAfter = ex switch
                {
                    TooManyRequestsException tooMany => tooMany.RetryAfterDelay,
                    ServiceUnavailableException unavailable => unavailable.RetryAfterDelay,
                    _ => null,
                };
            }

            attempt++;
            // Sleep before the next attempt, but not after the final one.
            if (attempt < totalAttempts)
            {
                // Honor the server-advised Retry-After when present (RFC 7231), clamped to
                // MaxRetryDelay; otherwise fall back to the fixed exponential backoff.
                var backoff = BackoffDelays[attempt - 1];
                var delay = retryAfter is { } ra && ra > backoff
                    ? ra < MaxRetryDelay ? ra : MaxRetryDelay
                    : backoff;
                await Task.Delay(delay);
            }
        }

        Assert.Inconclusive(
            $"Friendbot funding failed after {attempt} attempt(s) for {accountId}. " +
            $"This is likely a Testnet rate-limit or outage, not an SDK regression. " +
            $"Last error: {lastException?.Message}");
    }
}