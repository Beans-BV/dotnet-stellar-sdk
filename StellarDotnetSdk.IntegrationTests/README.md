# StellarDotnetSdk.IntegrationTests

End-to-end tests that exercise the SDK against the Stellar **Testnet**.

## When this runs

- **Locally:** `dotnet test StellarDotnetSdk.IntegrationTests/StellarDotnetSdk.IntegrationTests.csproj`
- **CI:** `.github/workflows/integration_tests.yml` runs on pushes to `main`, on `v*` tag pushes,
  and on `workflow_dispatch`. It does **not** run on regular PRs (those use `pack_and_test.yml`,
  which only runs the unit project).

## Environment overrides

The data plane (Horizon / Stellar RPC) defaults to Stellar's public Testnet, so outside
contributors need no configuration. To route it to an authenticated provider instead, set
these variables — URLs as repo `vars.*`, tokens as `secrets.*`:

| Variable | Default | Purpose |
|---|---|---|
| `INTEGRATION_HORIZON_URL`       | `https://horizon-testnet.stellar.org` | Horizon base URL for reads/submissions |
| `INTEGRATION_HORIZON_TOKEN`     | _(none)_                              | Bearer token for `INTEGRATION_HORIZON_URL` |
| `INTEGRATION_FRIENDBOT_URL`     | `https://horizon-testnet.stellar.org` | Horizon used for Friendbot funding (see below) |
| `INTEGRATION_STELLAR_RPC_URL`   | `https://soroban-testnet.stellar.org` | Stellar RPC base URL (used from Phase 2) |
| `INTEGRATION_STELLAR_RPC_TOKEN` | _(none)_                              | Bearer token for `INTEGRATION_STELLAR_RPC_URL` |
| `INTEGRATION_SEP10_HOME_DOMAIN` | `testanchor.stellar.org`              | Home domain of the anchor for the SEP-10 auth test and the SEP-1 stellar.toml test, which needs `[DOCUMENTATION]` and `[[CURRENCIES]]` in the file |
| `INTEGRATION_FEDERATION_ADDRESS` | `test*lobstr.co` | Address the federation test resolves (`name*domain`), on a public Mainnet federation server because the Testnet anchor hosts none |
| `INTEGRATION_HTTP_TIMEOUT_SECONDS` | `45`                               | Per-request timeout for the Horizon + Stellar RPC clients (a stalled call fails fast instead of hanging on HttpClient's ~100s default) |

## Friendbot funding

Funding always uses Stellar's public Testnet Friendbot, even when Horizon/RPC point at a
provider — the Friendbot faucet is SDF-only and not hosted by most providers.
`IntegrationTestBase` uses a dedicated funding client (`INTEGRATION_FRIENDBOT_URL`) for this,
separate from the main client.

Friendbot occasionally returns 429s. `IntegrationTestBase.CreateFundedAccountAsync` makes an
initial attempt plus up to 3 backoff retries (1s/3s/9s, honoring a server `Retry-After` when
present) before reporting the test as `Inconclusive` — that signals a Testnet outage or
rate-limit, not an SDK regression. 5xx responses are retried the same way; a request timeout is
reported `Inconclusive` without a retry. `OperationsTestBase.SubmitAsync` also reports a timeout,
429 or 5xx from Horizon as `Inconclusive`, while a rejected transaction still fails the test.
A Stellar RPC call wrapped in `SorobanIntegrationTestBase.WithTransientRetryAsync` is retried on
connection failures, 429 and 5xx for up to 30s before reporting `Inconclusive`. A request timeout (45s by
default) outlasts that window, so it is reported without a retry. Every other exception fails the test.
The SEP-1 and Federation tests first fetch the same URLs without the SDK, and report any HTTP error status
there, including 403 and 404, as `Inconclusive`.

## Testnet resets

Stellar Testnet is reset roughly quarterly. These tests are resilient by design: every test
that needs accounts generates its own keypairs and funds them via Friendbot, so nothing on-chain
is shared between runs. The exception within a run is the read-only Horizon query fixtures (DEX, claimable
balances, liquidity pools, effects): each provisions one scenario in `[OneTimeSetUp]` and queries
it from several tests. The scenario is still built fresh on every run from fresh accounts, so
assertions about it can be exact. Tests that read data they did not create (latest ledgers and
their headers, fee stats, health, RPC version info, assets with a common code, the anchor's
stellar.toml, the federation address) assert only what holds for any such
data: shape, invariants and, for ledger headers, lossless XDR round trips.
