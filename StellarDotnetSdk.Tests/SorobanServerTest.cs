using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Claimants;
using StellarDotnetSdk.Converters;
using StellarDotnetSdk.Exceptions;
using StellarDotnetSdk.LedgerEntries;
using StellarDotnetSdk.LedgerKeys;
using StellarDotnetSdk.Operations;
using StellarDotnetSdk.Requests;
using StellarDotnetSdk.Requests.SorobanRpc;
using StellarDotnetSdk.Responses.SorobanRpc;
using StellarDotnetSdk.Soroban;
using StellarDotnetSdk.Transactions;
using StellarDotnetSdk.Xdr;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;
using CollectionAssert = NUnit.Framework.CollectionAssert;
using ConfigSettingContractLedgerCostExtV0 = StellarDotnetSdk.LedgerEntries.ConfigSettingContractLedgerCostExtV0;
using ConfigSettingContractParallelComputeV0 = StellarDotnetSdk.LedgerEntries.ConfigSettingContractParallelComputeV0;
using EvictionIterator = StellarDotnetSdk.LedgerEntries.EvictionIterator;
using FeeBumpTransaction = StellarDotnetSdk.Transactions.FeeBumpTransaction;
using LedgerKey = StellarDotnetSdk.LedgerKeys.LedgerKey;
using SCContractInstance = StellarDotnetSdk.Soroban.SCContractInstance;
using SCSymbol = StellarDotnetSdk.Soroban.SCSymbol;
using SCVec = StellarDotnetSdk.Soroban.SCVec;
using StateArchivalSettings = StellarDotnetSdk.LedgerEntries.StateArchivalSettings;
using Transaction = StellarDotnetSdk.Transactions.Transaction;
using TransactionMetaV3 = StellarDotnetSdk.Soroban.TransactionMetaV3;

namespace StellarDotnetSdk.Tests;

/// <summary>
///     Unit tests for <see cref="StellarRpcServer" /> class.
/// </summary>
[TestClass]
public class StellarRpcServerTest
{
    private const string HelloContractWasmHash = "c1a650506f7c20c8f4d16aae73f894f302cd011d7ef33adef572f20b34f7653e";

    private readonly KeyPair _account =
        KeyPair.FromSecretSeed("SBQZZETKBHMRVNPEM7TMYAXORIRIDBBS6HD43C3PFH75SI54QAC6YTE2");

    // "GC5UTAORS4ASIS5H6M4WNFZECGWXJHET5VRPVYC7UM44CM62OA2RQEPS";
    private string AccountId => _account.AccountId;

    /// <summary>
    ///     Verifies that StellarRpcServer.GetHealth returns health status with correct ledger information.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithValidResponse_ReturnsHealthStatus()
    {
        // Arrange
        const string getNetworkResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "healthy",
                "latestLedger": 453892,
                "latestLedgerCloseTime": "1750898400",
                "oldestLedger": 436613,
                "oldestLedgerCloseTime": "1750812000",
                "ledgerRetentionWindow": 17280
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getNetworkResponseJson);

        // Act
        var response = await sorobanServer.GetHealth();

        // Assert
        Assert.AreEqual("healthy", response.Status);
        Assert.AreEqual(453892L, response.LatestLedger);
        Assert.AreEqual(1750898400L, response.LatestLedgerCloseTime);
        Assert.AreEqual(436613L, response.OldestLedger);
        Assert.AreEqual(1750812000L, response.OldestLedgerCloseTime);
        Assert.AreEqual(17280L, response.LedgerRetentionWindow);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetHealth tolerates responses from RPC servers older than v27.1.0 that omit
    ///     the ledger close times.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithoutCloseTimes_ReturnsNullForMissingFields()
    {
        // Arrange
        const string getHealthResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "healthy",
                "latestLedger": 453892,
                "oldestLedger": 436613,
                "ledgerRetentionWindow": 17280
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getHealthResponseJson);

        // Act
        var response = await sorobanServer.GetHealth();

        // Assert
        Assert.AreEqual(453892L, response.LatestLedger);
        Assert.IsNull(response.LatestLedgerCloseTime);
        Assert.IsNull(response.OldestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that the <c>getHealth</c> close times read from their quoted wire form under a caller's own
    ///     options that do not enable <see cref="JsonNumberHandling.AllowReadingFromString" />. Stellar RPC tags both
    ///     fields <c>,string</c>; the property-level attribute carries that to callers who deserialize the public
    ///     response type themselves. The <c>latestLedger</c> assertion pins the scope: that field is a bare number on
    ///     the wire, so moving the attribute to the type level would relax it and is caught here.
    /// </summary>
    [TestMethod]
    public void GetHealthResponse_WithQuotedCloseTimes_UnderOptionsWithoutNumberHandling_ReturnsValues()
    {
        var callerOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        const string json =
            """{"status":"healthy","latestLedger":5,"latestLedgerCloseTime":"1750898400","oldestLedger":1,"oldestLedgerCloseTime":"1750812000","ledgerRetentionWindow":5}""";

        var response = JsonSerializer.Deserialize<GetHealthResponse>(json, callerOptions);

        Assert.AreEqual(1750898400L, response!.LatestLedgerCloseTime);
        Assert.AreEqual(1750812000L, response.OldestLedgerCloseTime);
        Assert.ThrowsException<JsonException>(() =>
            JsonSerializer.Deserialize<GetHealthResponse>("""{"latestLedger":"5"}""", callerOptions));
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetNetwork returns network information with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetNetwork_WithValidResponse_ReturnsNetworkInformation()
    {
        // Arrange
        const string getNetworkResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "friendbotUrl": "https://friendbot.stellar.org/",
                "passphrase": "Test SDF Network ; September 2015",
                "protocolVersion": 21
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getNetworkResponseJson);

        // Act
        var response = await sorobanServer.GetNetwork();

        // Assert
        Assert.AreEqual("https://friendbot.stellar.org/", response.FriendbotUrl);
        Assert.AreEqual("Test SDF Network ; September 2015", response.Passphrase);
        Assert.AreEqual(21, response.ProtocolVersion);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLatestLedger returns latest ledger information with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLatestLedger_WithValidResponse_ReturnsLatestLedgerInformation()
    {
        // Arrange
        const string getLatestLedgerResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "id": "6bdb3e5cd5dcbf53df4b67dd56f892d0134c5abfb659234a83778af0b85620fe",
                "protocolVersion": 21,
                "sequence": 453871,
                "closeTime": "1750898400",
                "headerXdr": "AAAAFgAAAADSFCi7HpJnjZuJ4nH4YkbFDcM/hQ/JcCJ1PxJnUp9pyg==",
                "metadataXdr": "AAAAAgAAAADSFCi7HpJnjZuJ4nH4YkbFDcM/hQ/JcCJ1PxJnUp9pyg=="
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getLatestLedgerResponseJson);

        // Act
        var response = await sorobanServer.GetLatestLedger();

        // Assert
        Assert.AreEqual(21, response.ProtocolVersion);
        Assert.AreEqual(453871, response.Sequence);
        Assert.AreEqual("6bdb3e5cd5dcbf53df4b67dd56f892d0134c5abfb659234a83778af0b85620fe", response.Id);
        Assert.AreEqual(1750898400L, response.CloseTime);
        Assert.AreEqual("AAAAFgAAAADSFCi7HpJnjZuJ4nH4YkbFDcM/hQ/JcCJ1PxJnUp9pyg==", response.HeaderXdr);
        Assert.AreEqual("AAAAAgAAAADSFCi7HpJnjZuJ4nH4YkbFDcM/hQ/JcCJ1PxJnUp9pyg==", response.MetadataXdr);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLatestLedger also reads a close time sent as a bare JSON number, not only
    ///     the quoted form Stellar RPC emits.
    /// </summary>
    [TestMethod]
    public async Task GetLatestLedger_WithUnquotedCloseTime_ReadsCloseTime()
    {
        // Arrange
        const string getLatestLedgerResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "id": "6bdb3e5cd5dcbf53df4b67dd56f892d0134c5abfb659234a83778af0b85620fe",
                "protocolVersion": 21,
                "sequence": 453871,
                "closeTime": 1750898400
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getLatestLedgerResponseJson);

        // Act
        var response = await sorobanServer.GetLatestLedger();

        // Assert
        Assert.AreEqual(1750898400L, response.CloseTime);
    }

    /// <summary>
    ///     Verifies that <c>closeTime</c> reads from its quoted wire form under a caller's own options that do not
    ///     enable <see cref="JsonNumberHandling.AllowReadingFromString" />, and that the allowance stays scoped to that
    ///     property: <c>sequence</c> is a bare number on the wire and must still reject a string.
    /// </summary>
    [TestMethod]
    public void GetLatestLedgerResponse_WithQuotedCloseTime_UnderOptionsWithoutNumberHandling_ReturnsValue()
    {
        var callerOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        const string json = """{"id":"ab","protocolVersion":21,"sequence":453871,"closeTime":"1750898400"}""";

        var response = JsonSerializer.Deserialize<GetLatestLedgerResponse>(json, callerOptions);

        Assert.AreEqual(1750898400L, response!.CloseTime);
        Assert.ThrowsException<JsonException>(() =>
            JsonSerializer.Deserialize<GetLatestLedgerResponse>("""{"sequence":"1"}""", callerOptions));
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLatestLedger tolerates responses from RPC servers that omit the
    ///     ledger close time, header, and metadata fields.
    /// </summary>
    [TestMethod]
    public async Task GetLatestLedger_WithoutOptionalFields_ReturnsNullForMissingFields()
    {
        // Arrange
        const string getLatestLedgerResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "id": "6bdb3e5cd5dcbf53df4b67dd56f892d0134c5abfb659234a83778af0b85620fe",
                "protocolVersion": 21,
                "sequence": 453871
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getLatestLedgerResponseJson);

        // Act
        var response = await sorobanServer.GetLatestLedger();

        // Assert
        Assert.AreEqual(453871, response.Sequence);
        Assert.IsNull(response.CloseTime);
        Assert.IsNull(response.HeaderXdr);
        Assert.IsNull(response.MetadataXdr);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction returns response with PENDING status when transaction is pending.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithPendingStatus_ReturnsPendingResponse()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "d3fe7352-21c6-440f-b911-a7236100a41a",
              "result": {
                "status": "PENDING",
                "hash": "8b8c40fb49f4fb2880884ddeba30253e5b63e02a8da4bac40878bac66a08bbf0",
                "latestLedger": 453130,
                "latestLedgerCloseTime": "1728974496"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.IsNull(response.ErrorResultXdr);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.PENDING, response.Status);
        Assert.AreEqual("8b8c40fb49f4fb2880884ddeba30253e5b63e02a8da4bac40878bac66a08bbf0", response.Hash);
        Assert.AreEqual(453130L, response.LatestLedger);
        Assert.AreEqual(1728974496L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction returns response with TRY_AGAIN_LATER status when server requests
    ///     retry.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithTryAgainLaterStatus_ReturnsTryAgainLaterResponse()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "TRY_AGAIN_LATER",
                "hash": "1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e",
                "latestLedger": 453745,
                "latestLedgerCloseTime": "1728977723"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.IsNull(response.ErrorResultXdr);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.TRY_AGAIN_LATER, response.Status);
        Assert.AreEqual("1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e", response.Hash);
        Assert.AreEqual(453745L, response.LatestLedger);
        Assert.AreEqual(1728977723L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction returns response with ERROR status and error result XDR when
    ///     transaction fails.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithErrorStatus_ReturnsErrorResponseWithErrorResult()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "errorResultXdr": "AAAAAAAAAGT////7AAAAAA==",
                "status": "ERROR",
                "hash": "1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e",
                "latestLedger": 453756,
                "latestLedgerCloseTime": "1728977779"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.ERROR, response.Status);
        Assert.AreEqual("AAAAAAAAAGT////7AAAAAA==", response.ErrorResultXdr);
        Assert.AreEqual("1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e", response.Hash);
        Assert.AreEqual(453756L, response.LatestLedger);
        Assert.AreEqual(1728977779L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction returns response with DUPLICATE status when transaction is duplicate.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithDuplicateStatus_ReturnsDuplicateResponse()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "DUPLICATE",
                "hash": "198d834b53c4f0d44119f400c092bf3b3225ddce302cb060c7917445f57e237e",
                "latestLedger": 453756,
                "latestLedgerCloseTime": "1728978088"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.DUPLICATE, response.Status);
        Assert.IsNull(response.ErrorResultXdr);
        Assert.AreEqual("198d834b53c4f0d44119f400c092bf3b3225ddce302cb060c7917445f57e237e", response.Hash);
        Assert.AreEqual(453756L, response.LatestLedger);
        Assert.AreEqual(1728978088L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction with fee bump transaction returns response with PENDING status.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithFeeBumpTransactionPending_ReturnsPendingResponse()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "d3fe7352-21c6-440f-b911-a7236100a41a",
              "result": {
                "status": "PENDING",
                "hash": "8b8c40fb49f4fb2880884ddeba30253e5b63e02a8da4bac40878bac66a08bbf0",
                "latestLedger": 453130,
                "latestLedgerCloseTime": "1728974496"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyFeeBumpTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.IsNull(response.ErrorResultXdr);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.PENDING, response.Status);
        Assert.AreEqual("8b8c40fb49f4fb2880884ddeba30253e5b63e02a8da4bac40878bac66a08bbf0", response.Hash);
        Assert.AreEqual(453130L, response.LatestLedger);
        Assert.AreEqual(1728974496L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction with fee bump transaction returns response with TRY_AGAIN_LATER status.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithFeeBumpTransactionTryAgainLater_ReturnsTryAgainLaterResponse()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "TRY_AGAIN_LATER",
                "hash": "1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e",
                "latestLedger": 453745,
                "latestLedgerCloseTime": "1728977723"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyFeeBumpTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.IsNull(response.ErrorResultXdr);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.TRY_AGAIN_LATER, response.Status);
        Assert.AreEqual("1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e", response.Hash);
        Assert.AreEqual(453745L, response.LatestLedger);
        Assert.AreEqual(1728977723L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction with fee bump transaction returns response with ERROR status and error
    ///     result XDR.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithFeeBumpTransactionError_ReturnsErrorResponseWithErrorResult()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "errorResultXdr": "AAAAAAAAAGT////7AAAAAA==",
                "status": "ERROR",
                "hash": "1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e",
                "latestLedger": 453756,
                "latestLedgerCloseTime": "1728977779"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyFeeBumpTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.ERROR, response.Status);
        Assert.AreEqual("AAAAAAAAAGT////7AAAAAA==", response.ErrorResultXdr);
        Assert.AreEqual("1744683ce7f874586990b3b70c4beab249a714b2679cf1dd76d80ade60e46a6e", response.Hash);
        Assert.AreEqual(453756L, response.LatestLedger);
        Assert.AreEqual(1728977779L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SendTransaction with fee bump transaction returns response with DUPLICATE status.
    /// </summary>
    [TestMethod]
    public async Task SendTransaction_WithFeeBumpTransactionDuplicate_ReturnsDuplicateResponse()
    {
        // Arrange
        const string sendTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "DUPLICATE",
                "hash": "198d834b53c4f0d44119f400c092bf3b3225ddce302cb060c7917445f57e237e",
                "latestLedger": 453756,
                "latestLedgerCloseTime": "1728978088"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(sendTransactionResponseJson);

        // Act
        var response = await sorobanServer.SendTransaction(CreateDummyFeeBumpTransaction());

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(SendTransactionResponse.SendTransactionStatus.DUPLICATE, response.Status);
        Assert.IsNull(response.ErrorResultXdr);
        Assert.AreEqual("198d834b53c4f0d44119f400c092bf3b3225ddce302cb060c7917445f57e237e", response.Hash);
        Assert.AreEqual(453756L, response.LatestLedger);
        Assert.AreEqual(1728978088L, response.LatestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SimulateTransaction throws TooManySignaturesException when transaction is signed.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithSignedTransaction_ThrowsTooManySignaturesException()
    {
        // Arrange
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent("");

        // Act & Assert
        await Assert.ThrowsExceptionAsync<TooManySignaturesException>(() =>
            sorobanServer.SimulateTransaction(CreateDummyTransaction()));
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SimulateTransaction returns response with error and diagnostic events when simulation
    ///     fails.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithFailedSimulation_ReturnsErrorResponseWithEvents()
    {
        // Arrange
        const string simulateTransactionResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "a6f290c3-109c-4e91-a2f2-6dbeb77d0436",
              "result": {
                "error": "HostError: Error(Storage, MissingValue)\n\nEvent log (newest first):\n   0: [Diagnostic Event] topics:[error, Error(Storage, MissingValue)], data:\"trying to get non-existing value for contract instance\"\n   1: [Diagnostic Event] topics:[fn_call, Bytes(d984dfd95d19b413c6472426347d2d35ba2dc876c96721cabdaec078e67913dd), hello1], data:gents\n\nBacktrace (newest first):\n   0: soroban_env_host::storage::Storage::get_with_host\n   1: soroban_env_host::host::data_helper::\u003cimpl soroban_env_host::host::Host\u003e::retrieve_contract_instance_from_storage\n   2: soroban_env_host::host::frame::\u003cimpl soroban_env_host::host::Host\u003e::call_n_internal\n   3: soroban_env_host::host::frame::\u003cimpl soroban_env_host::host::Host\u003e::invoke_function_and_return_val::{{closure}}\n   4: soroban_env_host::host::frame::\u003cimpl soroban_env_host::host::Host\u003e::invoke_function\n   5: soroban_env_host::e2e_invoke::invoke_host_function_in_recording_mode\n   6: soroban_simulation::simulation::simulate_invoke_host_function_op\n   7: preflight::preflight_invoke_hf_op::{{closure}}\n   8: core::ops::function::FnOnce::call_once{{vtable.shim}}\n   9: preflight::catch_preflight_panic\n  10: preflight_invoke_hf_op\n  11: _cgo_4dfa88039e17_Cfunc_preflight_invoke_hf_op\n             at tmp/go-build/cgo-gcc-prolog:105:11\n  12: runtime.asmcgocall\n             at ./runtime/asm_amd64.s:918\n\n",
                "events": [
                  "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAADAAAADwAAAAdmbl9jYWxsAAAAAA0AAAAg2YTf2V0ZtBPGRyQmNH0tNbotyHbJZyHKva7AeOZ5E90AAAAPAAAABmhlbGxvMQAAAAAADwAAAAVnZW50cwAAAA\u003d\u003d",
                  "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAVlcnJvcgAAAAAAAAIAAAADAAAAAwAAAA4AAAA2dHJ5aW5nIHRvIGdldCBub24tZXhpc3RpbmcgdmFsdWUgZm9yIGNvbnRyYWN0IGluc3RhbmNlAAA\u003d"
                ],
                "latestLedger": 453979
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(simulateTransactionResponseJson);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.AreEqual(453979L, response.LatestLedger);
        Assert.IsNull(response.Results);
        Assert.IsNotNull(response.Error);

        var diagnosticEventStrings = response.Events;

        Assert.IsNotNull(diagnosticEventStrings);
        Assert.AreEqual(2, diagnosticEventStrings.Length);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAADAAAADwAAAAdmbl9jYWxsAAAAAA0AAAAg2YTf2V0ZtBPGRyQmNH0tNbotyHbJZyHKva7AeOZ5E90AAAAPAAAABmhlbGxvMQAAAAAADwAAAAVnZW50cwAAAA==",
            diagnosticEventStrings[0]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAVlcnJvcgAAAAAAAAIAAAADAAAAAwAAAA4AAAA2dHJ5aW5nIHRvIGdldCBub24tZXhpc3RpbmcgdmFsdWUgZm9yIGNvbnRyYWN0IGluc3RhbmNlAAA=",
            diagnosticEventStrings[1]);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetEvents returns events response with correct event properties.
    /// </summary>
    [TestMethod]
    public async Task GetEvents_WithValidRequest_ReturnsEventsResponse()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "6b82a39c-ad6b-4699-9d26-f41432cbb9e1",
              "result": {
                "events": [
                  {
                    "type": "contract",
                    "ledger": 912707,
                    "ledgerClosedAt": "2024-08-06T10:09:22Z",
                    "contractId": "CASCLAHV7E7H3BOGQIW5HIC3H6WVDOTOQRTRMXYSTKJHXOORP3DNATY2",
                    "id": "0003920046715838464-0000000001",
                    "topic": [
                      "AAAADwAAAAhTVFJfQ0VSVA\u003d\u003d",
                      "AAAADwAAAAhzdHJfY2VydA\u003d\u003d"
                    ],
                    "value": "AAAAEQAAAAEAAAADAAAADwAAAARoYXNoAAAADgAAAEAzYjdkODUxYjVjNmMyMTNmNzUyYzdmNzJhNDA0Yjg5NGFiZGU2NDY2NDhjMzU0MmQ3MDRlMjI4OTMwNmU1MTFhAAAADwAAAAZwYXJlbnQAAAAAAA4AAAAAAAAADwAAAAd2ZXJzaW9uAAAAAAMAAAAA",
                    "inSuccessfulContractCall": true,
                    "operationIndex": 1,
                    "transactionIndex": 2,
                    "txHash": "9f6cf2cf2d1dd41af039325503ba98daf3cfa10d0079cd2c50a28355fb1b4af2"
                  },
                  {
                    "type": "contract",
                    "ledger": 912723,
                    "ledgerClosedAt": "2024-08-06T10:10:47Z",
                    "contractId": "CDTJALOV4KLSPEMNFHKYSG4WOTN7FCN4A2JOKRPVCQYEHLUEH2YUJF5R",
                    "id": "0003920115435319296-0000000001",
                    "topic": [
                      "AAAADwAAAARtaW50",
                      "AAAAEgAAAAAAAAAAdWnjmUMJ9zn2dIq1d6OhQ7XzqNT2ppF+9OgDmID0yhQ\u003d",
                      "AAAAEgAAAAAAAAAAoM2uDbnOXB4fd/4Y3ZRlbiis4zPp1sdQNyQHWQuvzq4\u003d"
                    ],
                    "value": "AAAACgAAAAAAAAAAAAAJGE5yoAA\u003d",
                    "inSuccessfulContractCall": true,
                    "operationIndex": 3,
                    "transactionIndex": 4,
                    "txHash": "318915004f904a36fddcefa8d4935ab21db7848a5a5e528815672968125a79a8"
                  },
                  {
                    "type": "contract",
                    "ledger": 912725,
                    "ledgerClosedAt": "2024-08-06T10:10:58Z",
                    "contractId": "CDYTK2FLRHT3KJ6RVAAABI4A7Y2XERCWN3FT5II7FHONDKPQVEAZ33YI",
                    "id": "0003920124025257984-0000000001",
                    "topic": [
                      "AAAADwAAAARtaW50",
                      "AAAAEgAAAAAAAAAAdWnjmUMJ9zn2dIq1d6OhQ7XzqNT2ppF+9OgDmID0yhQ\u003d",
                      "AAAAEgAAAAAAAAAAdT55ljEK4qTy1Y7Fw9KtdAAZIBkrd2p7IX0ZByhSO2k\u003d"
                    ],
                    "value": "AAAACgAAAAAAAAAAAAAJGE5yoAA\u003d",
                    "inSuccessfulContractCall": true,
                    "operationIndex": 5,
                    "transactionIndex": 6,
                    "txHash": "944d99fd572b8541f5c0ce95881b844d79144fe9a5cef2aea1cf94fb7c91f1f7"
                  },
                  {
                    "type": "contract",
                    "ledger": 913037,
                    "ledgerClosedAt": "2024-08-06T10:38:23Z",
                    "contractId": "CDV6IIE2DFFGB3GKAG7YYSKBO4PFDAZ76GRHXKSOBBIG64NNHMMRCRXH",
                    "id": "0003921464055050240-0000000001",
                    "topic": [
                      "AAAADwAAAAdhcHByb3ZlAA\u003d\u003d",
                      "AAAAEgAAAAAAAAAAWoM+w+i/0MLTSydKU896zcL4/EhYLVMHlSxIzY+ucJs\u003d",
                      "AAAAEgAAAAGPj5dVA0lfIe7VhCeJwcQ68vhwUcgQjj7XNcpMoUn7Hw\u003d\u003d"
                    ],
                    "value": "AAAAEAAAAAEAAAACAAAACgAAAAAAAAAAAAQdH3d3yKkAAAADABD7yA\u003d\u003d",
                    "inSuccessfulContractCall": true,
                    "operationIndex": 7,
                    "transactionIndex": 8,
                    "txHash": "64bd9d003dbc4c9f766206dee34d57285322eeee6c5acb6d2a31d2668d88c2fd"
                  }
                ],
                "latestLedger": 913609,
                "oldestLedger": 2175664,
                "latestLedgerCloseTime": "1751862824",
                "oldestLedgerCloseTime": "1751853705",
                "cursor": "0003920046715838464-0000000001"
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var eventsResponse = await sorobanServer.GetEvents(new GetEventsRequest());

        Assert.IsNotNull(eventsResponse);
        Assert.IsNotNull(eventsResponse.Events);
        Assert.AreEqual(913609L, eventsResponse.LatestLedger);
        Assert.AreEqual(2175664L, eventsResponse.OldestLedger);
        Assert.AreEqual(1751862824L, eventsResponse.LatestLedgerCloseTime);
        Assert.AreEqual(1751853705L, eventsResponse.OldestLedgerCloseTime);
        Assert.AreEqual("0003920046715838464-0000000001", eventsResponse.Cursor);
        Assert.AreEqual(4, eventsResponse.Events.Length);
        var event1 = eventsResponse.Events[0];

        Assert.IsNotNull(event1);
        Assert.AreEqual("contract", event1.Type);
        Assert.AreEqual(912707, event1.Ledger);
        Assert.AreEqual(new DateTimeOffset(2024, 8, 6, 10, 9, 22, TimeSpan.Zero), event1.LedgerClosedAt);
        Assert.AreEqual("CASCLAHV7E7H3BOGQIW5HIC3H6WVDOTOQRTRMXYSTKJHXOORP3DNATY2", event1.ContractId);
        Assert.AreEqual("0003920046715838464-0000000001", event1.Id);
        Assert.AreEqual(2, event1.Topics.Length);
        Assert.AreEqual("AAAADwAAAAhTVFJfQ0VSVA==", event1.Topics[0]);
        Assert.AreEqual("AAAADwAAAAhzdHJfY2VydA==", event1.Topics[1]);
        Assert.AreEqual(
            "AAAAEQAAAAEAAAADAAAADwAAAARoYXNoAAAADgAAAEAzYjdkODUxYjVjNmMyMTNmNzUyYzdmNzJhNDA0Yjg5NGFiZGU2NDY2NDhjMzU0MmQ3MDRlMjI4OTMwNmU1MTFhAAAADwAAAAZwYXJlbnQAAAAAAA4AAAAAAAAADwAAAAd2ZXJzaW9uAAAAAAMAAAAA",
            event1.Value);
        Assert.IsTrue(event1.InSuccessfulContractCall);
        Assert.AreEqual(2U, event1.TransactionIndex);
        Assert.AreEqual(1U, event1.OperationIndex);
        Assert.AreEqual("9f6cf2cf2d1dd41af039325503ba98daf3cfa10d0079cd2c50a28355fb1b4af2", event1.TransactionHash);

        var event2 = eventsResponse.Events[1];
        Assert.IsNotNull(event2);
        Assert.AreEqual("contract", event2.Type);
        Assert.AreEqual(912723, event2.Ledger);
        Assert.AreEqual(new DateTimeOffset(2024, 8, 6, 10, 10, 47, TimeSpan.Zero), event2.LedgerClosedAt);
        Assert.AreEqual("CDTJALOV4KLSPEMNFHKYSG4WOTN7FCN4A2JOKRPVCQYEHLUEH2YUJF5R", event2.ContractId);
        Assert.AreEqual("0003920115435319296-0000000001", event2.Id);
        Assert.AreEqual(3, event2.Topics.Length);
        Assert.AreEqual("AAAADwAAAARtaW50", event2.Topics[0]);
        Assert.AreEqual("AAAAEgAAAAAAAAAAdWnjmUMJ9zn2dIq1d6OhQ7XzqNT2ppF+9OgDmID0yhQ=", event2.Topics[1]);
        Assert.AreEqual("AAAAEgAAAAAAAAAAoM2uDbnOXB4fd/4Y3ZRlbiis4zPp1sdQNyQHWQuvzq4=", event2.Topics[2]);
        Assert.AreEqual("AAAACgAAAAAAAAAAAAAJGE5yoAA=", event2.Value);
        Assert.IsTrue(event2.InSuccessfulContractCall);
        Assert.AreEqual(4U, event2.TransactionIndex);
        Assert.AreEqual(3U, event2.OperationIndex);
        Assert.AreEqual("318915004f904a36fddcefa8d4935ab21db7848a5a5e528815672968125a79a8", event2.TransactionHash);

        var event3 = eventsResponse.Events[2];
        Assert.IsNotNull(event3);
        Assert.AreEqual("contract", event3.Type);
        Assert.AreEqual(912725, event3.Ledger);
        Assert.AreEqual(new DateTimeOffset(2024, 8, 6, 10, 10, 58, TimeSpan.Zero), event3.LedgerClosedAt);
        Assert.AreEqual("CDYTK2FLRHT3KJ6RVAAABI4A7Y2XERCWN3FT5II7FHONDKPQVEAZ33YI", event3.ContractId);
        Assert.AreEqual("0003920124025257984-0000000001", event3.Id);
        Assert.AreEqual(3, event3.Topics.Length);
        Assert.AreEqual("AAAADwAAAARtaW50", event3.Topics[0]);
        Assert.AreEqual("AAAAEgAAAAAAAAAAdWnjmUMJ9zn2dIq1d6OhQ7XzqNT2ppF+9OgDmID0yhQ=", event3.Topics[1]);
        Assert.AreEqual("AAAAEgAAAAAAAAAAdT55ljEK4qTy1Y7Fw9KtdAAZIBkrd2p7IX0ZByhSO2k=", event3.Topics[2]);
        Assert.AreEqual("AAAACgAAAAAAAAAAAAAJGE5yoAA=", event3.Value);
        Assert.IsTrue(event3.InSuccessfulContractCall);
        Assert.AreEqual(6U, event3.TransactionIndex);
        Assert.AreEqual(5U, event3.OperationIndex);
        Assert.AreEqual("944d99fd572b8541f5c0ce95881b844d79144fe9a5cef2aea1cf94fb7c91f1f7", event3.TransactionHash);

        var event4 = eventsResponse.Events[3];
        Assert.IsNotNull(event4);
        Assert.AreEqual("contract", event4.Type);
        Assert.AreEqual(913037, event4.Ledger);
        Assert.AreEqual(new DateTimeOffset(2024, 8, 6, 10, 38, 23, TimeSpan.Zero), event4.LedgerClosedAt);
        Assert.AreEqual("CDV6IIE2DFFGB3GKAG7YYSKBO4PFDAZ76GRHXKSOBBIG64NNHMMRCRXH", event4.ContractId);
        Assert.AreEqual("0003921464055050240-0000000001", event4.Id);
        Assert.AreEqual(3, event4.Topics.Length);
        Assert.AreEqual("AAAADwAAAAdhcHByb3ZlAA==", event4.Topics[0]);
        Assert.AreEqual("AAAAEgAAAAAAAAAAWoM+w+i/0MLTSydKU896zcL4/EhYLVMHlSxIzY+ucJs=", event4.Topics[1]);
        Assert.AreEqual("AAAAEgAAAAGPj5dVA0lfIe7VhCeJwcQ68vhwUcgQjj7XNcpMoUn7Hw==", event4.Topics[2]);
        Assert.AreEqual("AAAAEAAAAAEAAAACAAAACgAAAAAAAAAAAAQdH3d3yKkAAAADABD7yA==", event4.Value);
        Assert.IsTrue(event4.InSuccessfulContractCall);
        Assert.AreEqual(8U, event4.TransactionIndex);
        Assert.AreEqual(7U, event4.OperationIndex);

        Assert.AreEqual("64bd9d003dbc4c9f766206dee34d57285322eeee6c5acb6d2a31d2668d88c2fd", event4.TransactionHash);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetAccount throws AccountNotFoundException when account is not found.
    /// </summary>
    [TestMethod]
    public async Task GetAccount_WithNonExistentAccount_ThrowsAccountNotFoundException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [],
                "latestLedger": 458234
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act & Assert
        await Assert.ThrowsExceptionAsync<AccountNotFoundException>(() =>
            sorobanServer.GetAccount("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB"));
    }

    /// <summary>
    ///     Verifies that a <c>getLedgerEntries</c> response holding a null element in <c>entries</c> fails at
    ///     deserialization with <see cref="JsonException" />, as the <c>simulateTransaction</c> arrays do, instead of
    ///     handing back a response whose <c>LedgerEntries</c> getter throws <see cref="NullReferenceException" />.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithNullEntryElement_ThrowsJsonException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": { "entries": [null], "latestLedger": 458234 }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);
        var key = new LedgerKeyAccount("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB");

        // Act & Assert
        var exception = await Assert.ThrowsExceptionAsync<JsonException>(() =>
            sorobanServer.GetLedgerEntries([key]));
        StringAssert.Contains(exception.Message, "null element at index 0");
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetAccount reports a null element in <c>entries</c> as a malformed response
    ///     (<see cref="JsonException" />) rather than as a raw <see cref="NullReferenceException" />.
    /// </summary>
    [TestMethod]
    public async Task GetAccount_WithNullEntryElement_ThrowsJsonException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": { "entries": [null], "latestLedger": 458234 }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act & Assert
        await Assert.ThrowsExceptionAsync<JsonException>(() =>
            sorobanServer.GetAccount("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB"));
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetAccount returns account with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetAccount_WithValidAccountId_ReturnsAccount()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAAAAAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2Qw==",
                    "xdr": "AAAAAAAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAABc7WfOIAABhSwAAAAwAAAAGAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAO5rKAAAAAAIAAAAAAAAAAQAAAAAAAAADAAAAAAAG/PgAAAAAZw5yKA==",
                    "lastModifiedLedgerSeq": 457976
                  }
                ],
                "latestLedger": 458186
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var account = await sorobanServer.GetAccount("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB");

        // Assert
        Assert.AreEqual("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB", account.AccountId);
        Assert.AreEqual(106974750441484L, account.SequenceNumber);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns contract data ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithContractDataEntries_ReturnsContractDataEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAABgAAAAHlSOklVKjopXQGiolb7/AWOctPGrwMQz83BSx22ZdhWQAAABQAAAAB",
                    "xdr": "AAAABgAAAAAAAAAB5UjpJVSo6KV0BoqJW+/wFjnLTxq8DEM/NwUsdtmXYVkAAAAUAAAAAQAAABMAAAAAwaZQUG98IMj00Wquc/iU8wLNAR1+8zre9XLyCzT3ZT4AAAAA",
                    "lastModifiedLedgerSeq": 458285,
                    "liveUntilLedgerSeq": 2531884
                  }
                ],
                "latestLedger": 458386
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.AreEqual(458386U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryContractData;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyContractData;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual(458285U, ledgerEntry.LastModifiedLedgerSeq);
        Assert.AreEqual(2531884U, ledgerEntry.LiveUntilLedger);

        Assert.IsInstanceOfType(ledgerEntry.Key, typeof(SCLedgerKeyContractInstance));
        Assert.AreEqual("CDSUR2JFKSUORJLUA2FISW7P6ALDTS2PDK6AYQZ7G4CSY5WZS5QVSM47",
            ((ScContractId)ledgerKey.Contract).InnerValue);
        Assert.AreEqual("CDSUR2JFKSUORJLUA2FISW7P6ALDTS2PDK6AYQZ7G4CSY5WZS5QVSM47",
            ((ScContractId)ledgerEntry.Contract).InnerValue);
        Assert.IsNull(ledgerEntry.LedgerExtensionV1);
        Assert.AreEqual(ContractDataDurability.ContractDataDurabilityEnum.PERSISTENT, ledgerKey.Durability.InnerValue);
        Assert.AreEqual(ContractDataDurability.ContractDataDurabilityEnum.PERSISTENT,
            ledgerEntry.Durability.InnerValue);
        Assert.IsInstanceOfType(ledgerEntry.Value, typeof(SCContractInstance));
        var ledgerValue = (SCContractInstance)ledgerEntry.Value;
        Assert.IsInstanceOfType(ledgerValue.Executable, typeof(ContractExecutableWasm));
        var ledgerExecutable = (ContractExecutableWasm)ledgerValue.Executable;
        Assert.AreEqual(HelloContractWasmHash.ToLower(), ledgerExecutable.WasmHash.ToLower());
        Assert.IsNull(ledgerValue.Storage);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns contract code ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithContractCodeEntries_ReturnsContractCodeEntries()
    {
        // Arrange
        const string getLedgerEntriesResponseJson =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAAB8GmUFBvfCDI9NFqrnP4lPMCzQEdfvM63vVy8gs092U+",
                    "xdr": "AAAABwAAAAEAAAAAAAAAAAAAAF8AAAACAAAAAwAAAAAAAAADAAAAAAAAAAAAAAABAAAABQAAAADBplBQb3wgyPTRaq5z+JTzAs0BHX7zOt71cvILNPdlPgAAAhsAYXNtAQAAAAEPA2ACfn4BfmABfgF+YAAAAgcBAXYBZwAAAwMCAQIFAwEAEAYZA38BQYCAwAALfwBBgIDAAAt/AEGAgMAACwcxBQZtZW1vcnkCAAVoZWxsbwABAV8AAgpfX2RhdGFfZW5kAwELX19oZWFwX2Jhc2UDAgrIAQLCAQECfyOAgICAAEEgayIBJICAgIAAAkACQCAAp0H/AXEiAkEORg0AIAJBygBHDQELIAEgADcDCCABQo7o8di6AjcDAEEAIQIDQAJAIAJBEEcNAEEAIQICQANAIAJBEEYNASABQRBqIAJqIAEgAmopAwA3AwAgAkEIaiECDAALCyABQRBqrUIghkIEhEKEgICAIBCAgICAACEAIAFBIGokgICAgAAgAA8LIAFBEGogAmpCAjcDACACQQhqIQIMAAsLAAALAgALAEMOY29udHJhY3RzcGVjdjAAAAAAAAAAAAAAAAVoZWxsbwAAAAAAAAEAAAAAAAAAAnRvAAAAAAARAAAAAQAAA+oAAAARAB4RY29udHJhY3RlbnZtZXRhdjAAAAAAAAAAFAAAAAAAbw5jb250cmFjdG1ldGF2MAAAAAAAAAAFcnN2ZXIAAAAAAAAGMS43NC4xAAAAAAAAAAAACHJzc2RrdmVyAAAALzIwLjAuMCM4MjJjZTZjYzNlNDYxY2NjOTI1Mjc1YjQ3MmQ3N2I2Y2EzNWIyY2Q5AAA=",
                    "lastModifiedLedgerSeq": 274826,
                    "liveUntilLedgerSeq": 2348425
                  }
                ],
                "latestLedger": 454092
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(getLedgerEntriesResponseJson);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.AreEqual(454092U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryContractCode;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyContractCode;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual(HelloContractWasmHash.ToLower(), Convert.ToHexString(ledgerKey.Hash).ToLower());

        Assert.AreEqual(2348425U, ledgerEntry.LiveUntilLedger);
        Assert.AreEqual(274826U, ledgerEntry.LastModifiedLedgerSeq);
        Assert.AreEqual(HelloContractWasmHash.ToLower(), Convert.ToHexString(ledgerEntry.Hash).ToLower());
        Assert.AreEqual(
            "0061736d01000000010f0360027e7e017e60017e017e600000020701017601670000030302010205030100100619037f01418080c0000b7f00418080c0000b7f00418080c0000b073105066d656d6f727902000568656c6c6f0001015f00020a5f5f646174615f656e6403010b5f5f686561705f6261736503020ac80102c20101027f23808080800041206b2201248080808000024002402000a741ff01712202410e460d00200241ca00470d010b200120003703082001428ee8f1d8ba02370300410021020340024020024110470d00410021020240034020024110460d01200141106a20026a200120026a290300370300200241086a21020c000b0b200141106aad4220864204844284808080201080808080002100200141206a24808080800020000f0b200141106a20026a4202370300200241086a21020c000b0b00000b02000b00430e636f6e747261637473706563763000000000000000000000000568656c6c6f000000000000010000000000000002746f00000000001100000001000003ea00000011001e11636f6e7472616374656e766d6574617630000000000000001400000000006f0e636f6e74726163746d65746176300000000000000005727376657200000000000006312e37342e3100000000000000000008727373646b7665720000002f32302e302e30233832326365366363336534363163636339323532373562343732643737623663613335623263643900",
            Convert.ToHexString(ledgerEntry.Code).ToLower());

        var ext = ledgerEntry.ContractCodeExtensionV1;
        Assert.IsNotNull(ext);

        var costInputs = ext.CostInputs;
        Assert.IsNotNull(costInputs);
        Assert.IsInstanceOfType(costInputs.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(95U, costInputs.NInstructions);
        Assert.AreEqual(2U, costInputs.NFunctions);
        Assert.AreEqual(3U, costInputs.NGlobals);
        Assert.AreEqual(0U, costInputs.NTableEntries);
        Assert.AreEqual(3U, costInputs.NTypes);
        Assert.AreEqual(0U, costInputs.NDataSegments);
        Assert.AreEqual(0U, costInputs.NElemSegments);
        Assert.AreEqual(1U, costInputs.NImports);
        Assert.AreEqual(5U, costInputs.NExports);
        Assert.AreEqual(0U, costInputs.NDataSegmentBytes);
        Assert.IsNull(ledgerEntry.LedgerExtensionV1);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns account ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithAccountEntries_ReturnsAccountEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "918681d5-6e9b-44a0-912a-db599b5fb27f",
              "result": {
                "entries": [
                  {
                    "key": "AAAAAAAAAADBPp7TMinJylnn+6dQXJACNc15LF+aJ2Py1BaR4P10JA==",
                    "xdr": "AAAAAAAAAADBPp7TMinJylnn+6dQXJACNc15LF+aJ2Py1BaR4P10JAAAABazqg5CAAADrQAAAAoAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAABZnkAAAAAZnAVKA==",
                    "lastModifiedLedgerSeq": 91769
                  }
                ],
                "latestLedger": 910556
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.IsNotNull(response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntryA = response.LedgerEntries[0] as LedgerEntryAccount;
        var ledgerKeyA = response.LedgerKeys[0] as LedgerKeyAccount;
        Assert.IsNotNull(ledgerEntryA);
        Assert.IsNotNull(ledgerKeyA);

        Assert.AreEqual("GDAT5HWTGIU4TSSZ4752OUC4SABDLTLZFRPZUJ3D6LKBNEPA7V2CIG54", ledgerEntryA.Account.AccountId);
        Assert.IsTrue(ledgerEntryA.SequenceNumber > 0);
        Assert.AreEqual(0U, ledgerEntryA.Flags);
        Assert.IsTrue(ledgerEntryA.Balance > 0);
        Assert.AreEqual(0, ledgerEntryA.Signers.Length);
        CollectionAssert.AreEqual(new byte[] { 1, 0, 0, 0 }, ledgerEntryA.Thresholds);
        Assert.IsNull(ledgerEntryA.InflationDest);
        Assert.AreEqual("", ledgerEntryA.HomeDomain);
        Assert.AreEqual(0U, ledgerEntryA.NumberSubEntries);
        Assert.IsTrue(ledgerEntryA.LastModifiedLedgerSeq > 0);
        Assert.IsNull(ledgerEntryA.LedgerExtensionV1);
        var accountExtensionV1 = ledgerEntryA.AccountExtensionV1;
        Assert.IsNotNull(accountExtensionV1);
        Assert.AreEqual(0L, accountExtensionV1.Liabilities.Buying);
        Assert.AreEqual(0L, accountExtensionV1.Liabilities.Selling);
        var accountExtensionV2 = accountExtensionV1.ExtensionV2;
        Assert.IsNotNull(accountExtensionV2);
        Assert.AreEqual(0U, accountExtensionV2.NumberSponsored);
        Assert.AreEqual(0U, accountExtensionV2.NumberSponsoring);
        Assert.AreEqual(0, accountExtensionV2.SignerSponsoringIDs.Length);
        var accountExtensionV3 = accountExtensionV2.ExtensionV3;
        Assert.IsNotNull(accountExtensionV3);
        Assert.IsInstanceOfType(accountExtensionV3.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(91769U, accountExtensionV3.SequenceLedger);
        Assert.AreEqual(1718621480UL, accountExtensionV3.SequenceTime);
        Assert.AreEqual("GDAT5HWTGIU4TSSZ4752OUC4SABDLTLZFRPZUJ3D6LKBNEPA7V2CIG54", ledgerKeyA.Account.AccountId);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns data ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithDataEntries_ReturnsDataEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAAAwAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAAARUZXN0",
                    "xdr": "AAAAAwAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAAARUZXN0AAAABEhvaG8AAAAA",
                    "lastModifiedLedgerSeq": 457882
                  }
                ],
                "latestLedger": 457887
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.AreEqual(457887U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryData;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyData;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual(457882U, ledgerEntry.LastModifiedLedgerSeq);
        Assert.AreEqual("Test", ledgerKey.DataName);
        Assert.AreEqual("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB", ledgerKey.Account.AccountId);

        Assert.AreEqual("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB", ledgerEntry.Account.AccountId);
        Assert.AreEqual("Test", ledgerEntry.DataName);
        Assert.AreEqual("Hoho", Encoding.UTF8.GetString(ledgerEntry.DataValue));
        Assert.IsNull(ledgerEntry.LedgerExtensionV1);
        Assert.IsNull(ledgerEntry.DataExtension);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns offer ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithOfferEntries_ReturnsOfferEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAAAgAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAAAAAABxc",
                    "xdr": "AAAAAgAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAAAAAABxcAAAAAAAAAAFFVVJDAAAAAMIyI22v9Xk6N/jbhhoxbcFy+1F8zGqS7NRXdFEUp0bcAAAAADuaygAAAAADAAAAAgAAAAAAAAAA",
                    "lastModifiedLedgerSeq": 457704
                  }
                ],
                "latestLedger": 457750
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        Assert.AreEqual(457750U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryOffer;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyOffer;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual(457704U, ledgerEntry.LastModifiedLedgerSeq);

        Assert.AreEqual(7260L, ledgerKey.OfferId);
        Assert.AreEqual(1000000000L, ledgerEntry.Amount);
        Assert.IsInstanceOfType(ledgerEntry.Buying, typeof(AssetTypeCreditAlphaNum4));
        Assert.IsInstanceOfType(ledgerEntry.Selling, typeof(AssetTypeNative));
        var buyingAsset = (AssetTypeCreditAlphaNum4)ledgerEntry.Buying;
        Assert.AreEqual("EURC", buyingAsset.Code);
        Assert.AreEqual("GDBDEI3NV72XSORX7DNYMGRRNXAXF62RPTGGVEXM2RLXIUIUU5DNZWWH", buyingAsset.Issuer);
        Assert.AreEqual("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB", ledgerEntry.SellerId.AccountId);
        Assert.AreEqual(Price.FromString("1.5"), ledgerEntry.Price);
        Assert.AreEqual(0U, ledgerEntry.Flags);
        Assert.IsNull(ledgerEntry.LedgerExtensionV1);
        Assert.IsNull(ledgerEntry.OfferExtension);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns claimable balance ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithClaimableBalanceEntries_ReturnsClaimableBalanceEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAABAAAAAApmjIQYjjzsthNQUJ4P+MgJTvNp3XRv7eszbUzAh3czw==",
                    "xdr": "AAAABAAAAAApmjIQYjjzsthNQUJ4P+MgJTvNp3XRv7eszbUzAh3czwAAAAEAAAAAAAAAALtJgdGXASRLp/M5ZpckEa10nJPtYvrgX6M5wTPacDUYAAAAAAAAAAAAAAAAC+vCAAAAAAA=",
                    "lastModifiedLedgerSeq": 457593
                  }
                ],
                "latestLedger": 457624
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.AreEqual(457624U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryClaimableBalance;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyClaimableBalance;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual("00000000299A32106238F3B2D84D4142783FE320253BCDA775D1BFB7ACCDB533021DDCCF",
            ledgerKey.BalanceId.ToUpper());
        Assert.AreEqual(457593U, ledgerEntry.LastModifiedLedgerSeq);
        Assert.AreEqual("native", ledgerEntry.Asset.Type);
        Assert.AreEqual(200000000L, ledgerEntry.Amount);
        Assert.IsNull(ledgerEntry.ClaimableBalanceEntryExtensionV1);
        Assert.AreEqual(1, ledgerEntry.Claimants.Length);
        var claimant = ledgerEntry.Claimants[0];
        Assert.AreEqual("GC5UTAORS4ASIS5H6M4WNFZECGWXJHET5VRPVYC7UM44CM62OA2RQEPS", claimant.Destination.AccountId);
        Assert.IsInstanceOfType(claimant.Predicate, typeof(ClaimPredicateUnconditional));
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns liquidity pool ledger entries with correct properties.
    /// </summary>
    // TODO Test liquidity pool with some deposits/withdrawals
    [TestMethod]
    public async Task GetLedgerEntries_WithLiquidityPoolEntries_ReturnsLiquidityPoolEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAABf1JjDlZINVxVuhrLVKs0ru/wWSDaiBMc9O2S+wzh004",
                    "xdr": "AAAABf1JjDlZINVxVuhrLVKs0ru/wWSDaiBMc9O2S+wzh004AAAAAAAAAAAAAAABRVVSQwAAAADCMiNtr/V5Ojf424YaMW3BcvtRfMxqkuzUV3RRFKdG3AAAAB4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAg==",
                    "lastModifiedLedgerSeq": 457976
                  }
                ],
                "latestLedger": 457992
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.AreEqual(457992U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryLiquidityPool;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyLiquidityPool;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual(457976U, ledgerEntry.LastModifiedLedgerSeq);
        Assert.AreEqual("fd498c395920d57156e86b2d52acd2bbbfc164836a204c73d3b64bec33874d38",
            ledgerKey.LiquidityPoolId.ToString());
        Assert.AreEqual("fd498c395920d57156e86b2d52acd2bbbfc164836a204c73d3b64bec33874d38",
            ledgerEntry.LiquidityPoolId.ToString());
        Assert.IsInstanceOfType(ledgerEntry.LiquidityPoolBody, typeof(LiquidityPoolConstantProduct));
        var constantProduct = (LiquidityPoolConstantProduct)ledgerEntry.LiquidityPoolBody;
        Assert.AreEqual(2, constantProduct.PoolSharesTrustLineCount);
        Assert.AreEqual(0L, constantProduct.ReserveA);
        Assert.AreEqual(0L, constantProduct.ReserveB);
        Assert.AreEqual(0L, constantProduct.TotalPoolShares);
        var parameters = constantProduct.Parameters;
        Assert.AreEqual(30, parameters.Fee);
        Assert.IsInstanceOfType(parameters.AssetA, typeof(AssetTypeNative));
        Assert.IsInstanceOfType(parameters.AssetB, typeof(AssetTypeCreditAlphaNum4));
        Assert.AreEqual("EURC", ((AssetTypeCreditAlphaNum4)parameters.AssetB).Code);
        Assert.AreEqual("GDBDEI3NV72XSORX7DNYMGRRNXAXF62RPTGGVEXM2RLXIUIUU5DNZWWH",
            ((AssetTypeCreditAlphaNum4)parameters.AssetB).Issuer);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns trustline ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithTrustlineEntries_ReturnsTrustlineEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "entries": [
                  {
                    "key": "AAAAAQAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAAAFFVVJDAAAAAMIyI22v9Xk6N/jbhhoxbcFy+1F8zGqS7NRXdFEUp0bc",
                    "xdr": "AAAAAQAAAADe1PMFZDEm2ZIvr5IO8uM4QU4HZW4USgDlPjIeJqY2QwAAAAFFVVJDAAAAAMIyI22v9Xk6N/jbhhoxbcFy+1F8zGqS7NRXdFEUp0bcAAAAAlEQ84B//////////wAAAAEAAAAA",
                    "lastModifiedLedgerSeq": 139305
                  }
                ],
                "latestLedger": 457171
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.AreEqual(457171U, response.LatestLedger);
        Assert.IsNotNull(response.LedgerEntries);
        Assert.IsNotNull(response.LedgerKeys);
        Assert.AreEqual(1, response.LedgerEntries.Length);
        Assert.AreEqual(1, response.LedgerKeys.Length);
        var ledgerEntry = response.LedgerEntries[0] as LedgerEntryTrustline;
        var ledgerKey = response.LedgerKeys[0] as LedgerKeyTrustline;
        Assert.IsNotNull(ledgerEntry);
        Assert.IsNotNull(ledgerKey);
        Assert.AreEqual(139305U, ledgerEntry.LastModifiedLedgerSeq);
        Assert.AreEqual(9950000000L, ledgerEntry.Balance);

        var asset = (AssetTypeCreditAlphaNum4)((TrustlineAsset.Wrapper)ledgerEntry.Asset).Asset;
        Assert.AreEqual("GDBDEI3NV72XSORX7DNYMGRRNXAXF62RPTGGVEXM2RLXIUIUU5DNZWWH", asset.Issuer);
        Assert.AreEqual("EURC", asset.Code);
        Assert.AreEqual("GDPNJ4YFMQYSNWMSF6XZEDXS4M4ECTQHMVXBISQA4U7DEHRGUY3EGDSB", ledgerEntry.Account.AccountId);
        Assert.AreEqual(1U, ledgerEntry.Flags);
        Assert.AreEqual(long.MaxValue, ledgerEntry.Limit);
        Assert.IsNull(ledgerEntry.TrustlineExtensionV1);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetTransaction returns NOT_FOUND status when transaction is not found.
    /// </summary>
    [TestMethod]
    public async Task GetTransaction_WithNonExistentTransaction_ReturnsNotFoundStatus()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "NOT_FOUND",
                "latestLedger": 456220,
                "latestLedgerCloseTime": "1728990739",
                "oldestLedger": 438941,
                "oldestLedgerCloseTime": "1728899977"
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetTransaction("");

        // Assert
        Assert.AreEqual(TransactionInfo.TransactionStatus.NOT_FOUND, response.Status);
        Assert.AreEqual(456220L, response.LatestLedger);
        Assert.AreEqual(438941L, response.OldestLedger);
        Assert.AreEqual(1728990739L, response.LatestLedgerCloseTime);
        Assert.AreEqual(1728899977, response.OldestLedgerCloseTime);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SimulateTransaction returns successful simulation response with transaction data,
    ///     events, and state changes.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithValidTransaction_ReturnsSuccessfulSimulationResponse()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "transactionData": "AAAAAAAAAAIAAAAGAAAAAem354u9STQWq5b3Ed1j9tOemvL7xV0NPwhn4gXg0AP8AAAAFAAAAAEAAAAH8dTe2OoI0BnhlDbH0fWvXmvprkBvBAgKIcL9busuuMEAAAABAAAABgAAAAHpt+eLvUk0FquW9xHdY/bTnpry+8VdDT8IZ+IF4NAD/AAAABAAAAABAAAAAgAAAA8AAAAHQ291bnRlcgAAAAASAAAAAAAAAABYt8SiyPKXqo89JHEoH9/M7K/kjlZjMT7BjhKnPsqYoQAAAAEAHifGAAAFlAAAAIgAAAAAAAAAAg==",
                    "minResourceFee": "58181",
                    "events": [
                        "AAAAAQAAAAAAAAAAAAAAAgAAAAAAAAADAAAADwAAAAdmbl9jYWxsAAAAAA0AAAAg6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAPAAAACWluY3JlbWVudAAAAAAAABAAAAABAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAo=",
                        "AAAAAQAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAACAAAAAAAAAAIAAAAPAAAACWZuX3JldHVybgAAAAAAAA8AAAAJaW5jcmVtZW50AAAAAAAAAwAAABQ="
                    ],
                    "results": [
                        {
                            "auth": [
                                "AAAAAAAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAJaW5jcmVtZW50AAAAAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAoAAAAA"
                            ],
                            "xdr": "AAAAAwAAABQ="
                        }
                    ],
                    "stateChanges": [
                        {
                            "type": "created",
                            "key": "AAAAAAAAAABuaCbVXZ2DlXWarV6UxwbW3GNJgpn3ASChIFp5bxSIWg==",
                            "before": null,
                            "after": "AAAAZAAAAAAAAAAAbmgm1V2dg5V1mq1elMcG1txjSYKZ9wEgoSBaeW8UiFoAAAAAAAAAZAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(
            CreateDummyTransaction(false),
            null,
            AuthMode.RECORD_ALLOW_NONROOT
        );

        Assert.IsNotNull(response);

        // SorobanTransactionData
        var sorobanData = response.SorobanTransactionData;

        Assert.IsNotNull(sorobanData);
        Assert.IsNull(sorobanData.Extension);
        Assert.AreEqual(2L, sorobanData.ResourceFee);
        var sorobanResources = sorobanData.Resources;
        Assert.IsNotNull(sorobanResources);
        Assert.AreEqual(1976262U, sorobanResources.Instructions);
        Assert.AreEqual(1428U, sorobanResources.DiskReadBytes);
        Assert.AreEqual(136U, sorobanResources.WriteBytes);
        var footprint = sorobanResources.Footprint;
        Assert.IsNotNull(footprint);
        Assert.AreEqual(2, footprint.ReadOnly.Length);
        var readOnly0 = footprint.ReadOnly[0];
        var readOnly1 = footprint.ReadOnly[1];
        var readWrite = footprint.ReadWrite[0];
        if (readOnly0
            is LedgerKeyContractData
            {
                Contract: ScContractId contractId,
                Key: SCLedgerKeyContractInstance,
            } contractData)
        {
            Assert.AreEqual("CDU3PZ4LXVETIFVLS33RDXLD63JZ5GXS7PCV2DJ7BBT6EBPA2AB7YR5H", contractId.InnerValue);
            Assert.AreEqual(
                ContractDataDurability.ContractDataDurabilityEnum.PERSISTENT,
                contractData.Durability.InnerValue);
        }
        else
        {
            Assert.Fail();
        }

        if (readOnly1 is LedgerKeyContractCode contractCode)
        {
            Assert.AreEqual("8dTe2OoI0BnhlDbH0fWvXmvprkBvBAgKIcL9busuuME=", Convert.ToBase64String(contractCode.Hash));
        }
        else
        {
            Assert.Fail();
        }

        if (readWrite is LedgerKeyContractData { Contract: ScContractId contractId1, Key: SCVec vec } contractData1)
        {
            Assert.AreEqual("CDU3PZ4LXVETIFVLS33RDXLD63JZ5GXS7PCV2DJ7BBT6EBPA2AB7YR5H", contractId1.InnerValue);
            Assert.AreEqual(2, vec.InnerValue.Length);
            Assert.IsTrue(vec.InnerValue[0] is SCSymbol { InnerValue: "Counter" });
            Assert.IsTrue(vec.InnerValue[1] is ScAccountId
            {
                InnerValue: "GBMLPRFCZDZJPKUPHUSHCKA737GOZL7ERZLGGMJ6YGHBFJZ6ZKMKCZTM",
            });
            Assert.AreEqual(
                ContractDataDurability.ContractDataDurabilityEnum.PERSISTENT,
                contractData1.Durability.InnerValue);
        }

        Assert.AreEqual(1, footprint.ReadWrite.Length);
        Assert.AreEqual(58181L, response.MinResourceFee);
        var events = response.Events;
        Assert.IsNotNull(events);
        Assert.AreEqual(2, events.Length);
        Assert.AreEqual(
            "AAAAAQAAAAAAAAAAAAAAAgAAAAAAAAADAAAADwAAAAdmbl9jYWxsAAAAAA0AAAAg6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAPAAAACWluY3JlbWVudAAAAAAAABAAAAABAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAo=",
            events[0]);
        Assert.AreEqual(
            "AAAAAQAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAACAAAAAAAAAAIAAAAPAAAACWZuX3JldHVybgAAAAAAAA8AAAAJaW5jcmVtZW50AAAAAAAAAwAAABQ=",
            events[1]);
        Assert.AreEqual(14245L, response.LatestLedger);

        var results = response.Results;
        Assert.IsNotNull(results);
        Assert.AreEqual(1, results.Length);
        Assert.AreEqual("AAAAAwAAABQ=", results[0].Xdr);
        var auths = results[0].Auth;
        Assert.IsNotNull(auths);
        Assert.AreEqual(1, auths.Length);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAJaW5jcmVtZW50AAAAAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAoAAAAA",
            auths[0]);

        // LedgerEntryChanges
        Assert.IsNotNull(response.StateChanges);
        Assert.AreEqual(1, response.StateChanges.Length);
        var stateChanges = response.StateChanges[0];
        Assert.IsNotNull(stateChanges);
        Assert.AreEqual("created", stateChanges.Type);
        Assert.AreEqual("AAAAAAAAAABuaCbVXZ2DlXWarV6UxwbW3GNJgpn3ASChIFp5bxSIWg==", stateChanges.Key);
        Assert.IsNull(stateChanges.Before);
        Assert.AreEqual(
            "AAAAZAAAAAAAAAAAbmgm1V2dg5V1mq1elMcG1txjSYKZ9wEgoSBaeW8UiFoAAAAAAAAAZAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            stateChanges.After);
    }

    /// <summary>
    ///     Verifies that a state change whose <c>key</c> the server omitted deserializes to a null
    ///     <see cref="SimulateTransactionResponse.LedgerEntryChange.Key" />. Stellar RPC tags the field
    ///     <c>omitempty</c>, and a missing property does not trip <c>RespectNullableAnnotations</c> the way an
    ///     explicit null does, so the previous non-nullable annotation was a contract the wire never honoured.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithStateChangeMissingKey_LeavesKeyNull()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "stateChanges": [
                        {
                            "type": "created",
                            "before": null,
                            "after": "AAAAZAAAAAAAAAAAbmgm1V2dg5V1mq1elMcG1txjSYKZ9wEgoSBaeW8UiFoAAAAAAAAAZAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response.StateChanges);
        Assert.AreEqual(1, response.StateChanges.Length);
        Assert.IsNull(response.StateChanges[0].Key);
        Assert.AreEqual("created", response.StateChanges[0].Type);
    }

    /// <summary>
    ///     Verifies the second half of the annotation change: an explicit <c>"key": null</c> now deserializes to
    ///     <see langword="null" />, where it previously threw <c>JsonException</c>.
    ///     <para>
    ///         <c>RespectNullableAnnotations</c> rejected an explicit null only because the property was declared
    ///         non-nullable, so widening it to <c>string?</c> necessarily relaxes that check too. Stellar RPC never
    ///         sends this shape — the field is <c>omitempty</c>, so it is either present with a value or absent
    ///         entirely — but code that caught <c>JsonException</c> for it will no longer see one.
    ///     </para>
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithStateChangeNullKey_LeavesKeyNull()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "stateChanges": [
                        {
                            "type": "created",
                            "key": null,
                            "before": null,
                            "after": null
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response.StateChanges);
        Assert.IsNull(response.StateChanges[0].Key);
    }

    /// <summary>
    ///     Verifies that an auth entry the XDR decoder cannot read surfaces as the documented
    ///     <see cref="InvalidDataException" /> rather than as a raw decoder exception. The payload is the eight-byte
    ///     blob <c>00 00 00 63 00 00 00 00</c>: a <c>SorobanCredentialsType</c> discriminant of 99, which no
    ///     generated decoder recognises.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithUnknownAuthCredentialsType_ThrowsInvalidDataException()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "results": [
                        {
                            "auth": ["AAAAYwAAAAA="],
                            "xdr": "AAAAAwAAABQ="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert: the response itself deserializes; only reading the derived property fails.
        Assert.IsNotNull(response.Results);
        Assert.AreEqual(1, response.Results.Length);

        var ex = Assert.ThrowsException<InvalidDataException>(() => _ = response.SorobanAuthorization);
        StringAssert.Contains(ex.Message, "Malformed authorization entry XDR at index 0");
        Assert.IsNotNull(ex.InnerException);
    }

    /// <summary>
    ///     Verifies that a truncated auth entry is normalised to the same documented exception type as an unknown
    ///     discriminant, so a single catch covers every malformed-blob shape.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithTruncatedAuthEntry_ThrowsInvalidDataException()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "results": [
                        {
                            "auth": ["AAAAAAAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAJaW5jcmVtZW50AAAAAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAoAAAAA", "AAAA"],
                            "xdr": "AAAAAwAAABQ="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        var ex = Assert.ThrowsException<InvalidDataException>(() => _ = response.SorobanAuthorization);
        StringAssert.Contains(ex.Message, "Malformed authorization entry XDR at index 1");
    }

    /// <summary>
    ///     Verifies that a non-base64 auth entry is normalised too — <c>Convert.FromBase64String</c> raises
    ///     <c>FormatException</c> before the XDR decoder ever runs.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithNonBase64AuthEntry_ThrowsInvalidDataException()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "results": [
                        {
                            "auth": ["not base64 at all!"],
                            "xdr": "AAAAAwAAABQ="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.ThrowsException<InvalidDataException>(() => _ = response.SorobanAuthorization);
    }

    /// <summary>
    ///     Verifies that a malformed <c>transactionData</c> blob surfaces as the same documented
    ///     <see cref="InvalidDataException" /> from
    ///     <see cref="SimulateTransactionResponse.SorobanTransactionData" />.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithMalformedTransactionData_ThrowsInvalidDataException()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "transactionData": "AAAA",
                    "minResourceFee": "58181",
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert: the rest of the response stays readable.
        Assert.AreEqual(58181U, response.MinResourceFee);

        var ex = Assert.ThrowsException<InvalidDataException>(() => _ = response.SorobanTransactionData);
        StringAssert.Contains(ex.Message, "Malformed Soroban transaction data XDR");
        Assert.IsNotNull(ex.InnerException);
    }

    /// <summary>
    ///     The real-world payload behind <c>Key</c>'s nullability: Stellar RPC v23.0.0 and v23.0.1 emitted
    ///     pre-allocated no-op state changes whose <c>key</c> was omitted and whose <c>type</c> marshalled to
    ///     <c>""</c> (fixed in v23.0.2, stellar/stellar-rpc#506). <c>Type</c> stays non-nullable — an empty string
    ///     is not a null — but it is not one of the three documented literals either, which is worth pinning.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithEmptyStateChangeType_LeavesTypeEmptyAndKeyNull()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "stateChanges": [ { "type": "", "before": null, "after": null } ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response.StateChanges);
        Assert.AreEqual("", response.StateChanges[0].Type);
        Assert.IsNull(response.StateChanges[0].Key);
    }

    /// <summary>
    ///     Verifies that an auth entry whose signature is an <c>SCV_VEC</c> with the XDR optional present-flag set
    ///     to 0 is normalised rather than dereferenced. <c>SCV_VEC</c> and <c>SCV_MAP</c> are the only two optional
    ///     arms of <c>SCVal</c>, so the generated decoder legitimately leaves the body null and the SDK-side
    ///     <c>SCVec.FromSCValXdr</c> used to call <c>.InnerValue.Select(...)</c> on it — a raw
    ///     <see cref="NullReferenceException" /> out of the property, from eight attacker-chosen bytes.
    /// </summary>
    [DataTestMethod]
    // creds=ADDRESS{addr, nonce=0, expLedger=0, signature}, root=CONTRACT_FN with 0 args and 0 sub-invocations.
    [DataRow(
        "AAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAWYAAAAAAAAAAAAAAA==",
        DisplayName = "signature = SCV_VEC with an absent body")]
    [DataRow(
        "AAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAARAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAWYAAAAAAAAAAAAAAA==",
        DisplayName = "signature = SCV_MAP with an absent body")]
    public async Task SimulateTransaction_WithAbsentScValOptionalBody_ThrowsInvalidDataException(string authEntry)
    {
        // Arrange
        var json =
            $$"""
              {
                  "jsonrpc": "2.0",
                  "id": "7a469b9d6ed4444893491be530862ce3",
                  "result": {
                      "results": [ { "auth": ["{{authEntry}}"], "xdr": "AAAAAwAAABQ=" } ],
                      "latestLedger": 14245
                  }
              }
              """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        var ex = Assert.ThrowsException<InvalidDataException>(() => _ = response.SorobanAuthorization);
        StringAssert.Contains(ex.Message, "Malformed authorization entry XDR at index 0");
        Assert.IsNotNull(ex.InnerException);
    }

    /// <summary>
    ///     The success-path counterpart of
    ///     <see cref="SimulateTransaction_WithAbsentScValOptionalBody_ThrowsInvalidDataException" />: the same entry
    ///     with the present-flag set to 1 and an empty vector still decodes, so the new guard rejects only the
    ///     absent form.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithPresentEmptyScVecSignature_DecodesSorobanAuthorization()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "results": [ { "auth": ["AAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFmAAAAAAAAAAAAAAA="], "xdr": "AAAAAwAAABQ=" } ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response.SorobanAuthorization);
        Assert.AreEqual(1, response.SorobanAuthorization.Length);
    }

    /// <summary>
    ///     Verifies that an asset code which is empty once its trailing NUL padding is stripped is normalised.
    ///     <c>AssetCodeLengthInvalidException</c> derives straight from <see cref="Exception" />, so it sat outside
    ///     every hierarchy the decode filter names and escaped raw; four zero bytes in an otherwise well-formed
    ///     footprint are enough to trigger it.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithEmptyAssetCodeInFootprint_ThrowsInvalidDataException()
    {
        // Arrange: footprint.readOnly[0] = LedgerKey(TRUSTLINE){accountId, ALPHANUM4 with a 4-zero-byte code}.
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "transactionData": "AAAAAAAAAAEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        var ex = Assert.ThrowsException<InvalidDataException>(() => _ = response.SorobanTransactionData);
        StringAssert.Contains(ex.Message, "Malformed Soroban transaction data XDR");
        Assert.IsNotNull(ex.InnerException);
    }

    /// <summary>
    ///     The success-path counterpart of
    ///     <see cref="SimulateTransaction_WithEmptyAssetCodeInFootprint_ThrowsInvalidDataException" />: the same
    ///     footprint carrying the asset code "AB" decodes, so the normalisation is not swallowing valid data.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithValidAssetCodeInFootprint_DecodesSorobanTransactionData()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "transactionData": "AAAAAAAAAAEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAUFCAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response.SorobanTransactionData);
        Assert.AreEqual(1, response.SorobanTransactionData.Resources.Footprint.ReadOnly.Length);
    }

    /// <summary>
    ///     Verifies that a null element inside <c>results</c> is rejected where it arrives, rather than being
    ///     carried into the response object.
    ///     <para>
    ///         This previously deserialized, and <see cref="SimulateTransactionResponse.SorobanAuthorization" />
    ///         answered <see langword="null" /> for it — which a caller cannot distinguish from a simulation that
    ///         legitimately needs no authorization. The documented assemble-and-submit flow guards on exactly
    ///         that null, so the malformed payload would have produced a transaction submitted with no auth
    ///         entries. Failing at deserialization is what makes the two cases distinguishable.
    ///     </para>
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithNullResultElement_ThrowsJsonException()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": { "results": [null], "latestLedger": 14245 }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act & Assert
        var exception = await Assert.ThrowsExceptionAsync<JsonException>(
            () => sorobanServer.SimulateTransaction(CreateDummyTransaction(false)));
        StringAssert.Contains(exception.Message, "null element at index 0");
    }

    /// <summary>
    ///     Positive control for the test above: an empty <c>results</c> array — the shape Stellar RPC actually
    ///     returns for a simulation with no results — still deserializes and still reports no authorization, so
    ///     the rejection above is about the null element and not about <c>results</c> handling in general.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithEmptyResults_LeavesSorobanAuthorizationNull()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": { "results": [], "latestLedger": 14245 }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNull(response.SorobanAuthorization);
    }

    /// <summary>
    ///     Verifies that a well-formed response still decodes both derived properties, so the added guards do not
    ///     change the success path.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithWellFormedAuthEntry_DecodesSorobanAuthorization()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "results": [
                        {
                            "auth": ["AAAAAAAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAJaW5jcmVtZW50AAAAAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAoAAAAA"],
                            "xdr": "AAAAAwAAABQ="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        var auth = response.SorobanAuthorization;
        Assert.IsNotNull(auth);
        Assert.AreEqual(1, auth.Length);
        Assert.IsInstanceOfType(auth[0].Credentials, typeof(SorobanSourceAccountCredentials));
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SimulateTransaction returns successful simulation response with Protocol 23 extension
    ///     data.
    /// </summary>
    // This test only focuses on testing the SorobanTransactionDataExt
    [TestMethod]
    public async Task SimulateTransaction_WithProtocol23Transaction_ReturnsSimulationResponseWithExtension()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "transactionData": "AAAAAQAAAAIAAACGAAACKgAAAAIAAAAGAAAAAem354u9STQWq5b3Ed1j9tOemvL7xV0NPwhn4gXg0AP8AAAAFAAAAAEAAAAH8dTe2OoI0BnhlDbH0fWvXmvprkBvBAgKIcL9busuuMEAAAABAAAABgAAAAHpt+eLvUk0FquW9xHdY/bTnpry+8VdDT8IZ+IF4NAD/AAAABAAAAABAAAAAgAAAA8AAAAHQ291bnRlcgAAAAASAAAAAAAAAABYt8SiyPKXqo89JHEoH9/M7K/kjlZjMT7BjhKnPsqYoQAAAAEAHifGAAAFlAAABZQAAAAAAAAAbw==",
                    "minResourceFee": "58181",
                    "events": [
                        "AAAAAQAAAAAAAAAAAAAAAgAAAAAAAAADAAAADwAAAAdmbl9jYWxsAAAAAA0AAAAg6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAPAAAACWluY3JlbWVudAAAAAAAABAAAAABAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAo=",
                        "AAAAAQAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAACAAAAAAAAAAIAAAAPAAAACWZuX3JldHVybgAAAAAAAA8AAAAJaW5jcmVtZW50AAAAAAAAAwAAABQ="
                    ],
                    "results": [
                        {
                            "auth": [
                                "AAAAAAAAAAAAAAAB6bfni71JNBarlvcR3WP2056a8vvFXQ0/CGfiBeDQA/wAAAAJaW5jcmVtZW50AAAAAAAAAgAAABIAAAAAAAAAAFi3xKLI8peqjz0kcSgf38zsr+SOVmMxPsGOEqc+ypihAAAAAwAAAAoAAAAA"
                            ],
                            "xdr": "AAAAAwAAABQ="
                        }
                    ],
                    "stateChanges": [
                        {
                            "type": "created",
                            "key": "AAAAAAAAAABuaCbVXZ2DlXWarV6UxwbW3GNJgpn3ASChIFp5bxSIWg==",
                            "before": null,
                            "after": "AAAAZAAAAAAAAAAAbmgm1V2dg5V1mq1elMcG1txjSYKZ9wEgoSBaeW8UiFoAAAAAAAAAZAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="
                        }
                    ],
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(
            CreateDummyTransaction(false)
        );

        // Assert
        Assert.IsNotNull(response);

        // SorobanTransactionData
        var sorobanData = response.SorobanTransactionData;

        Assert.IsNotNull(sorobanData);

        var extension = sorobanData.Extension;
        Assert.IsNotNull(extension);
        Assert.AreEqual(2, extension.ArchivedSorobanEntries.Length);
        Assert.AreEqual(134U, extension.ArchivedSorobanEntries[0]);
        Assert.AreEqual(554U, extension.ArchivedSorobanEntries[1]);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.SimulateTransaction exposes the restore preamble returned when the simulation
    ///     detects archived ledger entries, including the Soroban transaction data needed to build the
    ///     <c>RestoreFootprint</c> transaction.
    /// </summary>
    /// <remarks>
    ///     The response body below was captured verbatim from Stellar RPC 28.0.0 on Testnet (protocol 27) on
    ///     2026-08-24, by simulating an <c>ExtendFootprintTtl</c> operation over the archived contract instance
    ///     entry of <c>CA52ABHNGNYQXUVJH2JDTPEHV5FH5RJQH6QKN6ZUBXPHGS5W4SEZ5FUR</c>. That is the one code path
    ///     in the RPC's preflight that still emits a restore preamble: the <c>InvokeHostFunction</c> and
    ///     <c>RestoreFootprint</c> paths pass no preamble, and protocol 23+ auto-restores archived entries for
    ///     an invocation instead (surfacing them through
    ///     <see cref="SorobanTransactionData.Extension" />).
    /// </remarks>
    [TestMethod]
    public async Task SimulateTransaction_WithArchivedEntries_ReturnsRestorePreambleWithSorobanTransactionData()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "02fa0e31-28e0-45c4-a2d8-b17887688c4b",
                "result": {
                    "transactionData": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAALbw=",
                    "minResourceFee": "11708",
                    "restorePreamble": {
                        "transactionData": "AAAAAAAAAAAAAAABAAAABgAAAAE7oATtM3EL0qk+kjm8h69KfsUwP6Cm+zQN3nNLtuSJngAAABQAAAABAAAAAAAAAywAAAMsAAAAAAABqmY=",
                        "minResourceFee": "109158"
                    },
                    "latestLedger": 4302699
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response);
        var restorePreamble = response.RestorePreambleInfo;
        Assert.IsNotNull(restorePreamble);
        Assert.AreEqual(109158L, restorePreamble.MinResourceFee);

        var restoreData = restorePreamble.SorobanTransactionData;
        Assert.IsNotNull(restoreData);
        Assert.AreEqual(109158L, restoreData.ResourceFee);
        Assert.IsNull(restoreData.Extension);

        var restoreResources = restoreData.Resources;
        Assert.AreEqual(0U, restoreResources.Instructions);
        Assert.AreEqual(812U, restoreResources.DiskReadBytes);
        Assert.AreEqual(812U, restoreResources.WriteBytes);

        // The entry to restore is declared read-write, as a RestoreFootprint operation requires.
        Assert.AreEqual(0, restoreResources.Footprint.ReadOnly.Length);
        Assert.AreEqual(1, restoreResources.Footprint.ReadWrite.Length);
        if (restoreResources.Footprint.ReadWrite[0] is LedgerKeyContractData
            {
                Contract: ScContractId contractId,
                Key: SCLedgerKeyContractInstance,
            } contractData)
        {
            Assert.AreEqual("CA52ABHNGNYQXUVJH2JDTPEHV5FH5RJQH6QKN6ZUBXPHGS5W4SEZ5FUR", contractId.InnerValue);
            Assert.AreEqual(
                ContractDataDurability.ContractDataDurabilityEnum.PERSISTENT,
                contractData.Durability.InnerValue);
        }
        else
        {
            Assert.Fail("The restore preamble footprint does not hold the archived contract instance entry.");
        }

        // The preamble carries its own data, distinct from the simulated transaction's.
        Assert.AreEqual(11708U, response.MinResourceFee);
        Assert.AreEqual(11708L, response.SorobanTransactionData?.ResourceFee);
        Assert.AreEqual(0, response.SorobanTransactionData?.Resources.Footprint.ReadWrite.Length);
        Assert.AreEqual(4302699L, response.LatestLedger);
    }

    /// <summary>
    ///     Verifies that a restore preamble without transaction data yields a null
    ///     <c>SorobanTransactionData</c> instead of throwing.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithRestorePreambleMissingTransactionData_ReturnsNullSorobanTransactionData()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "minResourceFee": "58181",
                    "restorePreamble": {
                        "minResourceFee": "12345"
                    },
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        Assert.IsNotNull(response);
        Assert.IsNotNull(response.RestorePreambleInfo);
        Assert.AreEqual(12345L, response.RestorePreambleInfo.MinResourceFee);
        Assert.IsNull(response.RestorePreambleInfo.SorobanTransactionData);
    }

    /// <summary>
    ///     Verifies that a malformed restore-preamble <c>transactionData</c> surfaces as the same documented
    ///     <see cref="InvalidDataException" /> as its two siblings on the enclosing response, rather than as
    ///     whichever exception the XDR decoder happened to raise (here <c>EndOfStreamException</c>, for a
    ///     truncated blob). All three getters decode server-supplied base64 on read, so they share one contract.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithMalformedRestorePreambleTransactionData_ThrowsInvalidDataException()
    {
        // Arrange
        const string json =
            """
            {
                "jsonrpc": "2.0",
                "id": "7a469b9d6ed4444893491be530862ce3",
                "result": {
                    "minResourceFee": "58181",
                    "restorePreamble": {
                        "transactionData": "AAAA",
                        "minResourceFee": "12345"
                    },
                    "latestLedger": 14245
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert: the rest of the preamble stays readable; only decoding the blob fails.
        Assert.IsNotNull(response.RestorePreambleInfo);
        Assert.AreEqual(12345L, response.RestorePreambleInfo.MinResourceFee);

        var ex = Assert.ThrowsException<InvalidDataException>(
            () => _ = response.RestorePreambleInfo.SorobanTransactionData);
        StringAssert.Contains(ex.Message, "Malformed restore preamble Soroban transaction data XDR");
        Assert.IsNotNull(ex.InnerException);
    }

    /// <summary>
    ///     Verifies that the <c>authMode</c> parameter is put on the wire using the values Stellar RPC accepts.
    ///     RPC compares the field case-sensitively and rejects anything other than <c>enforce</c>, <c>record</c>,
    ///     or <c>record_allow_nonroot</c>.
    /// </summary>
    [TestMethod]
    [DataRow(AuthMode.ENFORCE, "enforce")]
    [DataRow(AuthMode.RECORD, "record")]
    [DataRow(AuthMode.RECORD_ALLOW_NONROOT, "record_allow_nonroot")]
    public async Task SimulateTransaction_WithAuthMode_SendsRpcWireValue(AuthMode authMode, string expectedWireValue)
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "1",
              "result": {
                "latestLedger": 14245
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, json);

        // Act
        await sorobanServer.SimulateTransaction(CreateDummyInvokeContractTransaction(), null, authMode);

        // Assert
        var body = handler.RequestBody;
        Assert.IsNotNull(body);
        using var request = JsonDocument.Parse(body!);
        var authModeField = request.RootElement.GetProperty("params").GetProperty("authMode");
        Assert.AreEqual(expectedWireValue, authModeField.GetString());
    }

    /// <summary>
    ///     Verifies that no <c>authMode</c> field is sent when the caller does not request one, leaving Stellar RPC
    ///     to apply its own default.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithoutAuthMode_OmitsAuthModeField()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "1",
              "result": {
                "latestLedger": 14245
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, json);

        // Act
        await sorobanServer.SimulateTransaction(CreateDummyInvokeContractTransaction());

        // Assert
        var body = handler.RequestBody;
        Assert.IsNotNull(body);
        using var request = JsonDocument.Parse(body!);
        Assert.IsFalse(request.RootElement.GetProperty("params").TryGetProperty("authMode", out _));
    }

    /// <summary>
    ///     Verifies that the <c>resourceConfig</c> parameter is put on the wire as an object with a nested
    ///     <c>instructionLeeway</c> field, the shape Stellar RPC expects.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithResourceConfig_SendsNestedInstructionLeeway()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "1",
              "result": {
                "latestLedger": 14245
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, json);

        // Act
        await sorobanServer.SimulateTransaction(CreateDummyInvokeContractTransaction(), 1000);

        // Assert
        var body = handler.RequestBody;
        Assert.IsNotNull(body);
        using var request = JsonDocument.Parse(body!);
        var resourceConfig = request.RootElement.GetProperty("params").GetProperty("resourceConfig");
        Assert.AreEqual(1000U, resourceConfig.GetProperty("instructionLeeway").GetUInt32());
    }

    /// <summary>
    ///     Verifies that no <c>resourceConfig</c> field is sent when the caller does not provide one, leaving
    ///     Stellar RPC to apply its own default.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithoutResourceConfig_OmitsResourceConfigField()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "1",
              "result": {
                "latestLedger": 14245
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, json);

        // Act
        await sorobanServer.SimulateTransaction(CreateDummyInvokeContractTransaction());

        // Assert
        var body = handler.RequestBody;
        Assert.IsNotNull(body);
        using var request = JsonDocument.Parse(body!);
        Assert.IsFalse(request.RootElement.GetProperty("params").TryGetProperty("resourceConfig", out _));
    }

    /// <summary>
    ///     Verifies that an undefined <see cref="AuthMode" /> value fails loudly through the public
    ///     <c>SimulateTransaction</c> entry point rather than being put on the wire as a string Stellar RPC would
    ///     reject.
    ///     <para>
    ///         <c>SimulateTransaction</c> is deliberately not <c>async</c>, so the validation runs while the request
    ///         is built and the caller sees the exception on their own stack frame instead of on the returned task.
    ///         That is the documented contract, and asserting it here — not only on the internal
    ///         <c>ToRequestValue</c> helper below — is what stops a later refactor from moving the throw onto the
    ///         task while the suite stays green. <see cref="Assert.ThrowsException{T}(System.Func{object})" /> never
    ///         awaits the lambda, so a faulted task would fail this test rather than satisfy it.
    ///     </para>
    /// </summary>
    [TestMethod]
    public void SimulateTransaction_WithUndefinedAuthMode_ThrowsSynchronouslyWithoutSendingRequest()
    {
        // Arrange
        const AuthMode undefinedAuthMode = (AuthMode)99;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, null);

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(
            () => sorobanServer.SimulateTransaction(CreateDummyTransaction(false), null, undefinedAuthMode));
        Assert.IsNull(handler.RequestBody, "The request must not reach the wire when validation fails.");
    }

    /// <summary>
    ///     Verifies that the mapping helper itself rejects an undefined <see cref="AuthMode" />, which is what makes
    ///     the public contract above hold for every call site that builds a request through it.
    /// </summary>
    [TestMethod]
    public void ToRequestValue_WithUndefinedAuthMode_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        const AuthMode undefinedAuthMode = (AuthMode)99;

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => undefinedAuthMode.ToRequestValue());
    }

    /// <summary>
    ///     Verifies that an explicit <c>useUpgradedAuth</c> is put on the wire as a JSON boolean, for both
    ///     <see langword="true" /> and <see langword="false" />. Stellar RPC types the field as a bool and rejects
    ///     the quoted forms with a JSON-RPC <c>-32602 invalid parameters</c> error. The <see langword="false" />
    ///     row is the legacy (v1) opt-out: it is sent as an explicit <c>false</c> rather than omitted, as the JS
    ///     and Java SDKs do. Stellar RPC reads an absent field as <see langword="false" />, so this pins the wire
    ///     shape, not a guarantee that the opt-out survives a change of the server's own default.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task SimulateTransaction_WithUseUpgradedAuth_SendsJsonBoolean(bool useUpgradedAuth)
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "1",
              "result": {
                "latestLedger": 14245
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, json);

        // Act
        await sorobanServer.SimulateTransaction(CreateDummyTransaction(false), null, null, useUpgradedAuth);

        // Assert
        var body = handler.RequestBody;
        Assert.IsNotNull(body);
        using var request = JsonDocument.Parse(body!);
        var field = request.RootElement.GetProperty("params").GetProperty("useUpgradedAuth");
        Assert.AreEqual(useUpgradedAuth ? JsonValueKind.True : JsonValueKind.False, field.ValueKind);
    }

    /// <summary>
    ///     Verifies the CAP-71 default: when the caller does not pass <c>useUpgradedAuth</c>, the request carries
    ///     <c>"useUpgradedAuth": true</c>, so a recording-mode simulation returns
    ///     <c>SOROBAN_CREDENTIALS_ADDRESS_V2</c> entries. The field must be present, not merely defaulted
    ///     server-side: Stellar RPC (v28, and v29 on Testnet as of September 2026) treats an absent field as
    ///     <see langword="false" /> (legacy v1).
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithoutUseUpgradedAuth_SendsTrue()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "1",
              "result": {
                "latestLedger": 14245
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerCapturingRequest(out var handler, json);

        // Act
        await sorobanServer.SimulateTransaction(CreateDummyTransaction(false));

        // Assert
        var body = handler.RequestBody;
        Assert.IsNotNull(body);
        using var request = JsonDocument.Parse(body!);
        var field = request.RootElement.GetProperty("params").GetProperty("useUpgradedAuth");
        Assert.AreEqual(JsonValueKind.True, field.ValueKind);
    }

    /// <summary>
    ///     Pins the declared default of <c>useUpgradedAuth</c> as <see langword="null" />. A declared
    ///     <see langword="true" /> would put the same request on the wire today, so
    ///     <see cref="SimulateTransaction_WithoutUseUpgradedAuth_SendsTrue" /> cannot tell them apart, but the
    ///     compiler would copy it into every call site that omits the argument, and a later change of the SDK
    ///     default would no longer reach those callers without a recompile.
    /// </summary>
    [TestMethod]
    public void SimulateTransaction_UseUpgradedAuthDeclaredDefault_IsNull()
    {
        var parameter = Array.Find(
            typeof(StellarRpcServer).GetMethod(nameof(StellarRpcServer.SimulateTransaction))!.GetParameters(),
            p => p.Name == "useUpgradedAuth");

        Assert.IsNotNull(parameter);
        Assert.IsTrue(parameter.HasDefaultValue);
        Assert.IsNull(parameter.DefaultValue);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetFeeStats returns fee statistics with inclusion fee and Soroban inclusion fee data.
    /// </summary>
    [TestMethod]
    public async Task GetFeeStats_WithValidRequest_ReturnsFeeStatistics()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "inclusionFee": {
                  "max": "210",
                  "min": "10",
                  "mode": "100",
                  "p10": "110",
                  "p20": "120",
                  "p30": "130",
                  "p40": "140",
                  "p50": "150",
                  "p60": "160",
                  "p70": "170",
                  "p80": "180",
                  "p90": "190",
                  "p95": "195",
                  "p99": "199",
                  "transactionCount": "10",
                  "ledgerCount": 50
                },
                "sorobanInclusionFee": {
                  "max": "300",
                  "min": "200",
                  "mode": "100",
                  "p10": "200",
                  "p20": "210",
                  "p30": "220",
                  "p40": "230",
                  "p50": "240",
                  "p60": "250",
                  "p70": "260",
                  "p80": "270",
                  "p90": "280",
                  "p95": "290",
                  "p99": "299",
                  "transactionCount": "7",
                  "ledgerCount": 10
                },
                "latestLedger": 4519945
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetFeeStats();

        // Assert
        Assert.IsNotNull(response);

        var inclusionFee = response.InclusionFee;
        Assert.IsNotNull(inclusionFee);
        Assert.AreEqual("210", inclusionFee.Max);
        Assert.AreEqual("10", inclusionFee.Min);
        Assert.AreEqual("100", inclusionFee.Mode);
        Assert.AreEqual("110", inclusionFee.P10);
        Assert.AreEqual("120", inclusionFee.P20);
        Assert.AreEqual("130", inclusionFee.P30);
        Assert.AreEqual("140", inclusionFee.P40);
        Assert.AreEqual("150", inclusionFee.P50);
        Assert.AreEqual("160", inclusionFee.P60);
        Assert.AreEqual("170", inclusionFee.P70);
        Assert.AreEqual("180", inclusionFee.P80);
        Assert.AreEqual("190", inclusionFee.P90);
        Assert.AreEqual("195", inclusionFee.P95);
        Assert.AreEqual("199", inclusionFee.P99);
        Assert.AreEqual("10", inclusionFee.TransactionCount);
        Assert.AreEqual(50, inclusionFee.LedgerCount);

        var sorobanInclusionFee = response.SorobanInclusionFee;
        Assert.IsNotNull(sorobanInclusionFee);
        Assert.AreEqual("300", sorobanInclusionFee.Max);
        Assert.AreEqual("200", sorobanInclusionFee.Min);
        Assert.AreEqual("100", sorobanInclusionFee.Mode);
        Assert.AreEqual("200", sorobanInclusionFee.P10);
        Assert.AreEqual("210", sorobanInclusionFee.P20);
        Assert.AreEqual("220", sorobanInclusionFee.P30);
        Assert.AreEqual("230", sorobanInclusionFee.P40);
        Assert.AreEqual("240", sorobanInclusionFee.P50);
        Assert.AreEqual("250", sorobanInclusionFee.P60);
        Assert.AreEqual("260", sorobanInclusionFee.P70);
        Assert.AreEqual("270", sorobanInclusionFee.P80);
        Assert.AreEqual("280", sorobanInclusionFee.P90);
        Assert.AreEqual("290", sorobanInclusionFee.P95);
        Assert.AreEqual("299", sorobanInclusionFee.P99);
        Assert.AreEqual("7", sorobanInclusionFee.TransactionCount);
        Assert.AreEqual(10, sorobanInclusionFee.LedgerCount);
        Assert.IsNotNull(response.SorobanInclusionFee);
        Assert.AreEqual(4519945L, response.LatestLedger);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetVersionInfo returns version information with Protocol 22 data.
    /// </summary>
    [TestMethod]
    public async Task GetVersionInfo_WithProtocol22Server_ReturnsVersionInfoWithProtocol22()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                  "version": "22.1.0-c7e9737b54913f5a33f29decdb0c9f6101dc1cfc",
                  "commitHash": "c7e9737b54913f5a33f29decdb0c9f6101dc1cfc",
                  "buildTimestamp": "2024-11-13T21:20:45",
                  "captiveCoreVersion": "stellar-core 22.0.0 (721fd0a654d5e82d38c748a91053e530a475193d)",
                  "protocolVersion": 22,
                  "commit_hash": "c7e9737b54913f5a33f29decdb0c9f6101dc1cfc",
                  "build_time_stamp": "2024-11-13T21:20:45",
                  "captive_core_version": "stellar-core 22.0.0 (721fd0a654d5e82d38c748a91053e530a475193d)",
                  "protocol_version": 22
                }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetVersionInfo();

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual("22.1.0-c7e9737b54913f5a33f29decdb0c9f6101dc1cfc", response.Version);
        Assert.AreEqual("c7e9737b54913f5a33f29decdb0c9f6101dc1cfc", response.CommitHash);
        Assert.AreEqual("2024-11-13T21:20:45", response.BuildTimeStamp);
        Assert.AreEqual("stellar-core 22.0.0 (721fd0a654d5e82d38c748a91053e530a475193d)",
            response.CaptiveCoreVersion);
        Assert.AreEqual(22, response.ProtocolVersion);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetVersionInfo reads the response of a current server, which sends only
    ///     camelCase names.
    /// </summary>
    [TestMethod]
    public async Task GetVersionInfo_WithCamelCaseNamesOnly_ReturnsVersionInfo()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "version": "30.0.1-6b6ec60c8bde5a93984b6290065d3882d384b25d",
                "commitHash": "6b6ec60c8bde5a93984b6290065d3882d384b25d",
                "buildTimestamp": "2026-11-11T20:15:56",
                "captiveCoreVersion": "stellar-core 30.0.0 (0e49751aa9ddf892302cca02cea7f3f5d97df9f1)",
                "protocolVersion": 30
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetVersionInfo();

        // Assert
        Assert.AreEqual("30.0.1-6b6ec60c8bde5a93984b6290065d3882d384b25d", response.Version);
        Assert.AreEqual("6b6ec60c8bde5a93984b6290065d3882d384b25d", response.CommitHash);
        Assert.AreEqual("2026-11-11T20:15:56", response.BuildTimeStamp);
        Assert.AreEqual("stellar-core 30.0.0 (0e49751aa9ddf892302cca02cea7f3f5d97df9f1)", response.CaptiveCoreVersion);
        Assert.AreEqual(30, response.ProtocolVersion);
    }

    /// <summary>
    ///     Verifies that the JSON written for a response read from camelCase names keeps the names the SDK has always
    ///     written.
    /// </summary>
    [TestMethod]
    public void GetVersionInfoResponse_ReadFromCamelCase_WritesSnakeCaseNamesOnly()
    {
        // Arrange
        const string json =
            """{"version":"v","commitHash":"hash","buildTimestamp":"time","captiveCoreVersion":"core","protocolVersion":30}""";
        var info = JsonSerializer.Deserialize<GetVersionInfoResponse>(json, JsonOptions.DefaultOptions)!;

        // Act
        var written = JsonSerializer.Serialize(info, JsonOptions.DefaultOptions);

        // Assert
        Assert.AreEqual(
            """{"build_time_stamp":"time","captive_core_version":"core","commit_hash":"hash","protocol_version":30,"Version":"v"}""",
            written);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetVersionInfo returns version information for servers prior to Protocol 22.
    /// </summary>
    [TestMethod]
    public async Task GetVersionInfo_WithServerPriorToProtocol22_ReturnsVersionInfo()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "version": "21.1.0",
                "commit_hash": "fcd2f0523f04279bae4502f3e3fa00ca627e6f6a",
                "build_time_stamp": "2024-05-10T11:18:38",
                "captive_core_version": "stellar-core 21.0.0.rc2 (c6f474133738ae5f6d11b07963ca841909210273)",
                "protocol_version": 21
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetVersionInfo();

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual("21.1.0", response.Version);
        Assert.AreEqual("fcd2f0523f04279bae4502f3e3fa00ca627e6f6a", response.CommitHash);
        Assert.AreEqual("2024-05-10T11:18:38", response.BuildTimeStamp);
        Assert.AreEqual("stellar-core 21.0.0.rc2 (c6f474133738ae5f6d11b07963ca841909210273)",
            response.CaptiveCoreVersion);
        Assert.AreEqual(21, response.ProtocolVersion);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetTransaction returns transaction with SUCCESS status and all transaction details
    ///     including events.
    /// </summary>
    [TestMethod]
    public async Task GetTransaction_WithSuccessfulTransaction_ReturnsTransactionWithSuccessStatus()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "status": "SUCCESS",
                "txHash": "89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db0",
                "latestLedger": 2540076,
                "latestLedgerCloseTime": "1700086333",
                "oldestLedger": 2538637,
                "oldestLedgerCloseTime": "1700078796",
                "applicationOrder": 1,
                "envelopeXdr": "AAAAAgAAAADGFY14/R1KD0VGtTbi5Yp4d7LuMW0iQbLM/AUiGKj5owCpsoQAJY3OAAAjqgAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAGAAAAAAAAAABhhOwI+RL18Zpk7cqI5pRRf0L96jE8i+0x3ekhuBh2cUAAAARc2V0X2N1cnJlbmN5X3JhdGUAAAAAAAACAAAADwAAAANldXIAAAAACQAAAAAAAAAAAAAAAAARCz4AAAABAAAAAAAAAAAAAAABhhOwI+RL18Zpk7cqI5pRRf0L96jE8i+0x3ekhuBh2cUAAAARc2V0X2N1cnJlbmN5X3JhdGUAAAAAAAACAAAADwAAAANldXIAAAAACQAAAAAAAAAAAAAAAAARCz4AAAAAAAAAAQAAAAAAAAABAAAAB4408vVXuLU3mry897TfPpYjjsSN7n42REos241RddYdAAAAAQAAAAYAAAABhhOwI+RL18Zpk7cqI5pRRf0L96jE8i+0x3ekhuBh2cUAAAAUAAAAAQFvcYAAAImAAAAHxAAAAAAAAAACAAAAARio+aMAAABATbFMyom/TUz87wHex0LoYZA8jbNJkXbaDSgmOdk+wSBFJuMuta+/vSlro0e0vK2+1FqD/zWHZeYig4pKmM3rDA==",
                "resultXdr": "AAAAAAARFy8AAAAAAAAAAQAAAAAAAAAYAAAAAMu8SHUN67hTUJOz3q+IrH9M/4dCVXaljeK6x1Ss20YWAAAAAA==",
                "resultMetaXdr": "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",
                "ledger": 2540064,
                "createdAt": 1700086268,
                "events": {
                    "diagnosticEventsXdr": [
                        "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACGNwdV9pbnNuAAAABQAAAAAAM2BC",
                        "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD21heF9yd19rZXlfYnl0ZQAAAAAFAAAAAAAAAFQ=",
                        "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19jb2RlX2J5dGUAAAAFAAAAAAAAQEw="
                    ],
                    "transactionEventsXdr": [
                        "AAAAAAAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAoAAAAAAAAAAAAAAAAAWOuO",
                        "AAAAAQAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAr/////////////////8/qT"
                    ],
                    "contractEventsXdr": [
                        [
                            "AAAAAAAAAAHf65G24dyt1q+Xu3xFX5fzdHcKf3j2lXO5n11b+EnOfAAAAAEAAAAAAAAAAQAAAA8AAAAEaW5pdAAAABAAAAABAAAABQAAAAUAAAAAAAaRmQAAABIAAAAAAAAAACcMY2GvjF3igK326WyiU8hv107p9YxvAS29gt1fml2WAAAAEgAAAAAAAAAAyewwXk7lqpxiQNYP3VlZ1EEprNK+dSBV4KQ9iluwbx8AAAASAAAAAAAAAAAY2Rm1IXXndEI0rYg2bt1/rw2mi1SYOUT2qeKPvf56cgAAABIAAAABusKzizgXRsUWKJQRrpWHAWG/yujQ6LBT/pMDljEiAeg="
                        ]
                    ]
                }
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetTransaction("");

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(TransactionInfo.TransactionStatus.SUCCESS, response.Status);
        Assert.AreEqual("89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db0", response.TxHash);
        Assert.AreEqual(2540076L, response.LatestLedger);
        Assert.AreEqual(1700086333L, response.LatestLedgerCloseTime);
        Assert.AreEqual(2538637L, response.OldestLedger);
        Assert.AreEqual(1700078796L, response.OldestLedgerCloseTime);
        Assert.AreEqual(1, response.ApplicationOrder);
        Assert.AreEqual(
            "AAAAAgAAAADGFY14/R1KD0VGtTbi5Yp4d7LuMW0iQbLM/AUiGKj5owCpsoQAJY3OAAAjqgAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAGAAAAAAAAAABhhOwI+RL18Zpk7cqI5pRRf0L96jE8i+0x3ekhuBh2cUAAAARc2V0X2N1cnJlbmN5X3JhdGUAAAAAAAACAAAADwAAAANldXIAAAAACQAAAAAAAAAAAAAAAAARCz4AAAABAAAAAAAAAAAAAAABhhOwI+RL18Zpk7cqI5pRRf0L96jE8i+0x3ekhuBh2cUAAAARc2V0X2N1cnJlbmN5X3JhdGUAAAAAAAACAAAADwAAAANldXIAAAAACQAAAAAAAAAAAAAAAAARCz4AAAAAAAAAAQAAAAAAAAABAAAAB4408vVXuLU3mry897TfPpYjjsSN7n42REos241RddYdAAAAAQAAAAYAAAABhhOwI+RL18Zpk7cqI5pRRf0L96jE8i+0x3ekhuBh2cUAAAAUAAAAAQFvcYAAAImAAAAHxAAAAAAAAAACAAAAARio+aMAAABATbFMyom/TUz87wHex0LoYZA8jbNJkXbaDSgmOdk+wSBFJuMuta+/vSlro0e0vK2+1FqD/zWHZeYig4pKmM3rDA==",
            response.EnvelopeXdr);
        Assert.AreEqual("AAAAAAARFy8AAAAAAAAAAQAAAAAAAAAYAAAAAMu8SHUN67hTUJOz3q+IrH9M/4dCVXaljeK6x1Ss20YWAAAAAA==",
            response.ResultXdr);
        Assert.AreEqual(
            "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",
            response.ResultMetaXdr);
        Assert.AreEqual(2540064L, response.Ledger);
        Assert.AreEqual(1700086268, response.CreatedAt);

        var meta = response.TransactionMeta;
        Assert.IsNotNull(meta);
        Assert.IsInstanceOfType(meta, typeof(TransactionMetaV3));

        // The V3 meta's Soroban return value (set_currency_rate returns void) must surface on ResultValue.
        Assert.IsInstanceOfType(response.ResultValue, typeof(SCVoid));
        Assert.IsNull(response.WasmHash);
        Assert.IsNull(response.CreatedContractId);

        #region Events

        var events = response.Events;
        Assert.IsNotNull(events);
        var transactionEventsXdr = events.TransactionEventsXdr;
        Assert.IsNotNull(transactionEventsXdr);
        Assert.AreEqual(2, transactionEventsXdr.Length);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAoAAAAAAAAAAAAAAAAAWOuO",
            transactionEventsXdr[0]);
        Assert.AreEqual(
            "AAAAAQAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAr/////////////////8/qT",
            transactionEventsXdr[1]);

        var diagnosticEventsXdr = events.DiagnosticEventsXdr;
        Assert.IsNotNull(diagnosticEventsXdr);
        Assert.AreEqual(3, diagnosticEventsXdr.Length);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACGNwdV9pbnNuAAAABQAAAAAAM2BC",
            diagnosticEventsXdr[0]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD21heF9yd19rZXlfYnl0ZQAAAAAFAAAAAAAAAFQ=",
            diagnosticEventsXdr[1]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19jb2RlX2J5dGUAAAAFAAAAAAAAQEw=",
            diagnosticEventsXdr[2]);

        var contractEventsXdr = events.ContractEventsXdr;
        Assert.IsNotNull(contractEventsXdr);
        Assert.AreEqual(1, contractEventsXdr.Length);
        Assert.AreEqual(1, contractEventsXdr[0].Length);
        Assert.AreEqual(
            "AAAAAAAAAAHf65G24dyt1q+Xu3xFX5fzdHcKf3j2lXO5n11b+EnOfAAAAAEAAAAAAAAAAQAAAA8AAAAEaW5pdAAAABAAAAABAAAABQAAAAUAAAAAAAaRmQAAABIAAAAAAAAAACcMY2GvjF3igK326WyiU8hv107p9YxvAS29gt1fml2WAAAAEgAAAAAAAAAAyewwXk7lqpxiQNYP3VlZ1EEprNK+dSBV4KQ9iluwbx8AAAASAAAAAAAAAAAY2Rm1IXXndEI0rYg2bt1/rw2mi1SYOUT2qeKPvf56cgAAABIAAAABusKzizgXRsUWKJQRrpWHAWG/yujQ6LBT/pMDljEiAeg=",
            contractEventsXdr[0][0]);

        #endregion
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetTransactions returns transactions response with multiple transactions including
    ///     success and failed statuses.
    /// </summary>
    [TestMethod]
    public async Task GetTransactions_WithValidRequest_ReturnsTransactionsResponse()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "transactions": [
                  {
                    "status": "FAILED",
                    "txHash": "89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db1",
                    "applicationOrder": 1,
                    "feeBump": false,
                    "envelopeXdr": "AAAAAgAAAACDz21Q3CTITlGqRus3/96/05EDivbtfJncNQKt64BTbAAAASwAAKkyAAXlMwAAAAEAAAAAAAAAAAAAAABmWeASAAAAAQAAABR3YWxsZXQ6MTcxMjkwNjMzNjUxMAAAAAEAAAABAAAAAIPPbVDcJMhOUapG6zf/3r/TkQOK9u18mdw1Aq3rgFNsAAAAAQAAAABwOSvou8mtwTtCkysVioO35TSgyRir2+WGqO8FShG/GAAAAAFVQUgAAAAAAO371tlrHUfK+AvmQvHje1jSUrvJb3y3wrJ7EplQeqTkAAAAAAX14QAAAAAAAAAAAeuAU2wAAABAn+6A+xXvMasptAm9BEJwf5Y9CLLQtV44TsNqS8ocPmn4n8Rtyb09SBiFoMv8isYgeQU5nAHsIwBNbEKCerusAQ==",
                    "resultXdr": "AAAAAAAAAGT/////AAAAAQAAAAAAAAAB////+gAAAAA=",
                    "resultMetaXdr": "AAAAAwAAAAAAAAACAAAAAwAc0RsAAAAAAAAAAIPPbVDcJMhOUapG6zf/3r/TkQOK9u18mdw1Aq3rgFNsAAAAF0YpYBQAAKkyAAXlMgAAAAsAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzRGgAAAABmWd/VAAAAAAAAAAEAHNEbAAAAAAAAAACDz21Q3CTITlGqRus3/96/05EDivbtfJncNQKt64BTbAAAABdGKWAUAACpMgAF5TMAAAALAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RsAAAAAZlnf2gAAAAAAAAAAAAAAAAAAAAA=",
                    "ledger": 1888539,
                    "createdAt": 1717166042
                  },
                  {
                    "status": "SUCCESS",
                    "txHash": "89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db2",
                    "applicationOrder": 2,
                    "feeBump": false,
                    "envelopeXdr": "AAAAAgAAAAC4EZup+ewCs/doS3hKbeAa4EviBHqAFYM09oHuLtqrGAAPQkAAGgQZAAAANgAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAABAAAAABB90WssODNIgi6BHveqzxTRmIpvAFRyVNM+Hm2GVuCcAAAAAAAAAAAq6aHAHZ2sd9aPbRsskrlXMLWIwqs4Sv2Bk+VwuIR+9wAAABdIdugAAAAAAAAAAAIu2qsYAAAAQERzKOqYYiPXNwsiL8ADAG/f45RBssmf3umGzw4qKkLGlObuPdX0buWmTGrhI13SG38F2V8Mp9DI+eDkcCjMSAOGVuCcAAAAQHnm0o/r+Gsl+6oqBgSbqoSY37gflvQB3zZRghuir0N75UVerd0Q50yG5Zfu08i2crhx6uk+5HYTl8/Sa7uZ+Qc=",
                    "resultXdr": "AAAAAAAAAGQAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAA=",
                    "resultMetaXdr": "AAAAAwAAAAAAAAACAAAAAwAc0RsAAAAAAAAAALgRm6n57AKz92hLeEpt4BrgS+IEeoAVgzT2ge4u2qsYAAAAADwzS2gAGgQZAAAANQAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzPVAAAAABmWdZ2AAAAAAAAAAEAHNEbAAAAAAAAAAC4EZup+ewCs/doS3hKbeAa4EviBHqAFYM09oHuLtqrGAAAAAA8M0toABoEGQAAADYAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RsAAAAAZlnf2gAAAAAAAAABAAAAAwAAAAMAHNEaAAAAAAAAAAAQfdFrLDgzSIIugR73qs8U0ZiKbwBUclTTPh5thlbgnABZJUSd0V2hAAAAawAAAlEAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAaBGEAAAAAZkspCwAAAAAAAAABABzRGwAAAAAAAAAAEH3Rayw4M0iCLoEe96rPFNGYim8AVHJU0z4ebYZW4JwAWSUtVVp1oQAAAGsAAAJRAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAAAAAAAAAAAAAAAAAwAAAAAAGgRhAAAAAGZLKQsAAAAAAAAAAAAc0RsAAAAAAAAAACrpocAdnax31o9tGyySuVcwtYjCqzhK/YGT5XC4hH73AAAAF0h26AAAHNEbAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
                    "ledger": 1888539,
                    "createdAt": 1717166042
                  },
                  {
                    "status": "SUCCESS",
                    "txHash": "89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db3",
                    "applicationOrder": 3,
                    "feeBump": false,
                    "envelopeXdr": "AAAAAgAAAACwtG/IRC5DZE1UdekijEsoQEPM/uOwZ3iY/Y8UZ3b9xAAPQkAAGgRHAAAANgAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAABAAAAABB90WssODNIgi6BHveqzxTRmIpvAFRyVNM+Hm2GVuCcAAAAAAAAAADgdupKeB04lazKXCOb+E1JfxaM3tI4Xsb/qDa1MWOvXgAAABdIdugAAAAAAAAAAAJndv3EAAAAQKcTimw6KKcM0AeCMxXJcEK/hS9ROoj/qpMFppGNAr4W3ifSOSTGAFbA+cIVHmaV4p7xGcR+9JnUN1YjamvJZwSGVuCcAAAAQK9Cp775JbnYA793SXkkWWbmvnEFTiDPiFyTHxTphCwBDB1zqkXqGG6Q5O3dAyqkNJvj1XNRDsmY4pKV41qijQU=",
                    "resultXdr": "AAAAAAAAAGQAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAA=",
                    "resultMetaXdr": "AAAAAwAAAAAAAAACAAAAAwAc0RsAAAAAAAAAALC0b8hELkNkTVR16SKMSyhAQ8z+47BneJj9jxRndv3EAAAAADwzS2gAGgRHAAAANQAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzPVAAAAABmWdZ2AAAAAAAAAAEAHNEbAAAAAAAAAACwtG/IRC5DZE1UdekijEsoQEPM/uOwZ3iY/Y8UZ3b9xAAAAAA8M0toABoERwAAADYAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RsAAAAAZlnf2gAAAAAAAAABAAAAAwAAAAMAHNEbAAAAAAAAAAAQfdFrLDgzSIIugR73qs8U0ZiKbwBUclTTPh5thlbgnABZJS1VWnWhAAAAawAAAlEAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAaBGEAAAAAZkspCwAAAAAAAAABABzRGwAAAAAAAAAAEH3Rayw4M0iCLoEe96rPFNGYim8AVHJU0z4ebYZW4JwAWSUWDOONoQAAAGsAAAJRAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAAAAAAAAAAAAAAAAAwAAAAAAGgRhAAAAAGZLKQsAAAAAAAAAAAAc0RsAAAAAAAAAAOB26kp4HTiVrMpcI5v4TUl/Foze0jhexv+oNrUxY69eAAAAF0h26AAAHNEbAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
                    "ledger": 1888539,
                    "createdAt": 1717166042
                  },
                  {
                    "status": "SUCCESS",
                    "txHash": "89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db4",
                    "applicationOrder": 4,
                    "feeBump": false,
                    "envelopeXdr": "AAAAAgAAAACxMt2gKYOehEoVbmh9vfvZ4mVzXFSNTbAU5S4a8zorrAA4wrwAHLqRAAAADAAAAAAAAAAAAAAAAQAAAAAAAAAYAAAAAQAAAAAAAAAAAAAAALEy3aApg56EShVuaH29+9niZXNcVI1NsBTlLhrzOiusz3K+BVgRzXig/Bhz1TL5Qy+Ibv6cDvCfdaAtBMMFPcYAAAAAHXUVmJM11pdJSKKV52UJrVYlvxaPLmmg17nMe0HGy0MAAAABAAAAAAAAAAEAAAAAAAAAAAAAAACxMt2gKYOehEoVbmh9vfvZ4mVzXFSNTbAU5S4a8zorrM9yvgVYEc14oPwYc9Uy+UMviG7+nA7wn3WgLQTDBT3GAAAAAB11FZiTNdaXSUiiledlCa1WJb8Wjy5poNe5zHtBxstDAAAAAAAAAAEAAAAAAAAAAQAAAAcddRWYkzXWl0lIopXnZQmtViW/Fo8uaaDXucx7QcbLQwAAAAEAAAAGAAAAAbolCtTsMrJvK0M2SaskFsaMajj3iAZbXxELZHwDyE5dAAAAFAAAAAEABf2jAAAd1AAAAGgAAAAAADjCWAAAAAHzOiusAAAAQM+qaiMKxMoCVNjdRIh3X9CSxkjAm0BpXYDB9Fd+DS0guYKiY3TMaVe243UB008iBn5ynQv724rReXlg7iFqXQA=",
                    "resultXdr": "AAAAAAAw3cUAAAAAAAAAAQAAAAAAAAAYAAAAAKg/pGuhtOG27rIpG8xhUIp46CStGWOcsGlNsTQv44UOAAAAAA==",
                    "resultMetaXdr": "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",
                    "diagnosticEventsXdr": [
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACnJlYWRfZW50cnkAAAAAAAUAAAAAAAAAAg==",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAC3dyaXRlX2VudHJ5AAAAAAUAAAAAAAAAAQ==",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEGxlZGdlcl9yZWFkX2J5dGUAAAAFAAAAAAAAHdQ=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEWxlZGdlcl93cml0ZV9ieXRlAAAAAAAABQAAAAAAAABo",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADXJlYWRfa2V5X2J5dGUAAAAAAAAFAAAAAAAAAFQ=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADndyaXRlX2tleV9ieXRlAAAAAAAFAAAAAAAAAAA=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADnJlYWRfZGF0YV9ieXRlAAAAAAAFAAAAAAAAAAA=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD3dyaXRlX2RhdGFfYnl0ZQAAAAAFAAAAAAAAAGg=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADnJlYWRfY29kZV9ieXRlAAAAAAAFAAAAAAAAHdQ=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD3dyaXRlX2NvZGVfYnl0ZQAAAAAFAAAAAAAAAAA=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACmVtaXRfZXZlbnQAAAAAAAUAAAAAAAAAAA==",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD2VtaXRfZXZlbnRfYnl0ZQAAAAAFAAAAAAAAAAA=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACGNwdV9pbnNuAAAABQAAAAAABTO4",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACG1lbV9ieXRlAAAABQAAAAAAAPkD",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEWludm9rZV90aW1lX25zZWNzAAAAAAAABQAAAAAAAmiz",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD21heF9yd19rZXlfYnl0ZQAAAAAFAAAAAAAAADA=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19kYXRhX2J5dGUAAAAFAAAAAAAAAGg=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19jb2RlX2J5dGUAAAAFAAAAAAAAHdQ=",
                      "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAE21heF9lbWl0X2V2ZW50X2J5dGUAAAAABQAAAAAAAAAA"
                    ],
                    "ledger": 1888539,
                    "createdAt": 1717166042,
                    "events": {
                        "diagnosticEventsXdr": [
                            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19kYXRhX2J5dGUAAAAFAAAAAAAAAbg=",
                            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19jb2RlX2J5dGUAAAAFAAAAAAAAQEw=",
                            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAE21heF9lbWl0X2V2ZW50X2J5dGUAAAAABQAAAAAAAAEE"
                        ],
                        "transactionEventsXdr": [
                            "AAAAAAAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAoAAAAAAAAAAAAAAAAAWOuO",
                            "AAAAAQAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAr/////////////////8/qT"
                        ],
                        "contractEventsXdr": [
                            [
                                "AAAAAAAAAAHf65G24dyt1q+Xu3xFX5fzdHcKf3j2lXO5n11b+EnOfAAAAAEAAAAAAAAAAQAAAA8AAAAEaW5pdAAAABAAAAABAAAABQAAAAUAAAAAAAaRmQAAABIAAAAAAAAAACcMY2GvjF3igK326WyiU8hv107p9YxvAS29gt1fml2WAAAAEgAAAAAAAAAAyewwXk7lqpxiQNYP3VlZ1EEprNK+dSBV4KQ9iluwbx8AAAASAAAAAAAAAAAY2Rm1IXXndEI0rYg2bt1/rw2mi1SYOUT2qeKPvf56cgAAABIAAAABusKzizgXRsUWKJQRrpWHAWG/yujQ6LBT/pMDljEiAeg="
                            ]
                        ]
                    }
                  },
                  {
                    "status": "FAILED",
                    "txHash": "89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db5",
                    "applicationOrder": 1,
                    "feeBump": false,
                    "envelopeXdr": "AAAAAgAAAAAxLMEcxmfUgNzL687Js4sX/jmFQDqTo1Lj4KDoC1PeSQAehIAAAAIJAAtMUQAAAAEAAAAAAAAAAAAAAABmWeAVAAAAAQAAAAlwc3BiOjMyMTcAAAAAAAACAAAAAQAAAACKlutUN5GT3UOoE2BUkNtJEwoipGOinBFsQtXgpIZMxQAAAAEAAAAA433o+yremWU3t88cKpfpHR+JMFR44JHzmBGni6hqCEYAAAACQVRVQUgAAAAAAAAAAAAAAGfK1mN4mg51jbX6by6TWghGynQ463doEDgzriqZo9bzAAAAAAaOd4AAAAABAAAAAIqW61Q3kZPdQ6gTYFSQ20kTCiKkY6KcEWxC1eCkhkzFAAAAAQAAAADjfej7Kt6ZZTe3zxwql+kdH4kwVHjgkfOYEaeLqGoIRgAAAAJBVFVTRAAAAAAAAAAAAAAAZ8rWY3iaDnWNtfpvLpNaCEbKdDjrd2gQODOuKpmj1vMAAAAAADh1IAAAAAAAAAACC1PeSQAAAEBoad/kqj/4Sqq5tC6HyeMm5LJKM1VqKRGZc3e4uvA3ITThwn2nNMRJRegdQrLrPBTSgw51nY8npilXVIds7I0OpIZMxQAAAEDTZNaLjIDMWPDdCxa1ZB28vUxTcS/0xykOFTI/JAz096vX6Y7wI0QvnbPM7KCoL0cJAciD+pJxNqXQ2Aff1hoO",
                    "resultXdr": "AAAAAAAAAMj/////AAAAAgAAAAAAAAAB////+wAAAAAAAAAB////+wAAAAA=",
                    "resultMetaXdr": "AAAAAwAAAAAAAAACAAAAAwAc0RwAAAAAAAAAADEswRzGZ9SA3Mvrzsmzixf+OYVAOpOjUuPgoOgLU95JAAAAFxzxIbUAAAIJAAtMUAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzRGgAAAABmWd/VAAAAAAAAAAEAHNEcAAAAAAAAAAAxLMEcxmfUgNzL687Js4sX/jmFQDqTo1Lj4KDoC1PeSQAAABcc8SG1AAACCQALTFEAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RwAAAAAZlnf3wAAAAAAAAAAAAAAAAAAAAA=",
                    "ledger": 1888540,
                    "createdAt": 1717166047
                  }
                ],
                "latestLedger": 1888542,
                "latestLedgerCloseTimestamp": 1717166057,
                "oldestLedger": 1871263,
                "oldestLedgerCloseTimestamp": 1717075350,
                "cursor": "8111217537191937"
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetTransactions(new GetTransactionsRequest());

        // Assert
        Assert.IsNotNull(response);
        var transactions = response.Transactions;
        Assert.IsNotNull(transactions);
        Assert.AreEqual(1888542L, response.LatestLedger);
        Assert.AreEqual(1717166057L, response.LatestLedgerCloseTimestamp);
        Assert.AreEqual(1871263L, response.OldestLedger);
        Assert.AreEqual(1717075350L, response.OldestLedgerCloseTimestamp);
        Assert.AreEqual("8111217537191937", response.Cursor);
        Assert.AreEqual(5, transactions.Length);

        var tx1 = transactions[0];
        Assert.AreEqual(TransactionInfo.TransactionStatus.FAILED, tx1.Status);
        Assert.AreEqual("89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db1", tx1.TxHash);
        Assert.AreEqual(1888539L, tx1.Ledger);
        Assert.AreEqual(1717166042, tx1.CreatedAt);
        Assert.AreEqual(1, tx1.ApplicationOrder);
        Assert.IsFalse(tx1.FeeBump);
        Assert.AreEqual(
            "AAAAAgAAAACDz21Q3CTITlGqRus3/96/05EDivbtfJncNQKt64BTbAAAASwAAKkyAAXlMwAAAAEAAAAAAAAAAAAAAABmWeASAAAAAQAAABR3YWxsZXQ6MTcxMjkwNjMzNjUxMAAAAAEAAAABAAAAAIPPbVDcJMhOUapG6zf/3r/TkQOK9u18mdw1Aq3rgFNsAAAAAQAAAABwOSvou8mtwTtCkysVioO35TSgyRir2+WGqO8FShG/GAAAAAFVQUgAAAAAAO371tlrHUfK+AvmQvHje1jSUrvJb3y3wrJ7EplQeqTkAAAAAAX14QAAAAAAAAAAAeuAU2wAAABAn+6A+xXvMasptAm9BEJwf5Y9CLLQtV44TsNqS8ocPmn4n8Rtyb09SBiFoMv8isYgeQU5nAHsIwBNbEKCerusAQ==",
            tx1.EnvelopeXdr);
        Assert.AreEqual("AAAAAAAAAGT/////AAAAAQAAAAAAAAAB////+gAAAAA=", tx1.ResultXdr);
        Assert.AreEqual(
            "AAAAAwAAAAAAAAACAAAAAwAc0RsAAAAAAAAAAIPPbVDcJMhOUapG6zf/3r/TkQOK9u18mdw1Aq3rgFNsAAAAF0YpYBQAAKkyAAXlMgAAAAsAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzRGgAAAABmWd/VAAAAAAAAAAEAHNEbAAAAAAAAAACDz21Q3CTITlGqRus3/96/05EDivbtfJncNQKt64BTbAAAABdGKWAUAACpMgAF5TMAAAALAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RsAAAAAZlnf2gAAAAAAAAAAAAAAAAAAAAA=",
            tx1.ResultMetaXdr);

        var tx2 = transactions[1];
        Assert.AreEqual(TransactionInfo.TransactionStatus.SUCCESS, tx2.Status);
        Assert.AreEqual("89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db2", tx2.TxHash);
        Assert.AreEqual(1888539L, tx2.Ledger);
        Assert.AreEqual(1717166042, tx2.CreatedAt);
        Assert.AreEqual(2, tx2.ApplicationOrder);
        Assert.IsFalse(tx2.FeeBump);
        Assert.AreEqual(
            "AAAAAgAAAAC4EZup+ewCs/doS3hKbeAa4EviBHqAFYM09oHuLtqrGAAPQkAAGgQZAAAANgAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAABAAAAABB90WssODNIgi6BHveqzxTRmIpvAFRyVNM+Hm2GVuCcAAAAAAAAAAAq6aHAHZ2sd9aPbRsskrlXMLWIwqs4Sv2Bk+VwuIR+9wAAABdIdugAAAAAAAAAAAIu2qsYAAAAQERzKOqYYiPXNwsiL8ADAG/f45RBssmf3umGzw4qKkLGlObuPdX0buWmTGrhI13SG38F2V8Mp9DI+eDkcCjMSAOGVuCcAAAAQHnm0o/r+Gsl+6oqBgSbqoSY37gflvQB3zZRghuir0N75UVerd0Q50yG5Zfu08i2crhx6uk+5HYTl8/Sa7uZ+Qc=",
            tx2.EnvelopeXdr);
        Assert.AreEqual("AAAAAAAAAGQAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAA=", tx2.ResultXdr);
        Assert.AreEqual(
            "AAAAAwAAAAAAAAACAAAAAwAc0RsAAAAAAAAAALgRm6n57AKz92hLeEpt4BrgS+IEeoAVgzT2ge4u2qsYAAAAADwzS2gAGgQZAAAANQAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzPVAAAAABmWdZ2AAAAAAAAAAEAHNEbAAAAAAAAAAC4EZup+ewCs/doS3hKbeAa4EviBHqAFYM09oHuLtqrGAAAAAA8M0toABoEGQAAADYAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RsAAAAAZlnf2gAAAAAAAAABAAAAAwAAAAMAHNEaAAAAAAAAAAAQfdFrLDgzSIIugR73qs8U0ZiKbwBUclTTPh5thlbgnABZJUSd0V2hAAAAawAAAlEAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAaBGEAAAAAZkspCwAAAAAAAAABABzRGwAAAAAAAAAAEH3Rayw4M0iCLoEe96rPFNGYim8AVHJU0z4ebYZW4JwAWSUtVVp1oQAAAGsAAAJRAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAAAAAAAAAAAAAAAAAwAAAAAAGgRhAAAAAGZLKQsAAAAAAAAAAAAc0RsAAAAAAAAAACrpocAdnax31o9tGyySuVcwtYjCqzhK/YGT5XC4hH73AAAAF0h26AAAHNEbAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            tx2.ResultMetaXdr);

        var tx3 = transactions[2];
        Assert.AreEqual(TransactionInfo.TransactionStatus.SUCCESS, tx3.Status);
        Assert.AreEqual("89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db3", tx3.TxHash);
        Assert.AreEqual(1888539L, tx3.Ledger);
        Assert.AreEqual(1717166042, tx3.CreatedAt);
        Assert.AreEqual(3, tx3.ApplicationOrder);
        Assert.IsFalse(tx3.FeeBump);
        Assert.AreEqual(
            "AAAAAgAAAACwtG/IRC5DZE1UdekijEsoQEPM/uOwZ3iY/Y8UZ3b9xAAPQkAAGgRHAAAANgAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAABAAAAABB90WssODNIgi6BHveqzxTRmIpvAFRyVNM+Hm2GVuCcAAAAAAAAAADgdupKeB04lazKXCOb+E1JfxaM3tI4Xsb/qDa1MWOvXgAAABdIdugAAAAAAAAAAAJndv3EAAAAQKcTimw6KKcM0AeCMxXJcEK/hS9ROoj/qpMFppGNAr4W3ifSOSTGAFbA+cIVHmaV4p7xGcR+9JnUN1YjamvJZwSGVuCcAAAAQK9Cp775JbnYA793SXkkWWbmvnEFTiDPiFyTHxTphCwBDB1zqkXqGG6Q5O3dAyqkNJvj1XNRDsmY4pKV41qijQU=",
            tx3.EnvelopeXdr);
        Assert.AreEqual("AAAAAAAAAGQAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAA=", tx3.ResultXdr);
        Assert.AreEqual(
            "AAAAAwAAAAAAAAACAAAAAwAc0RsAAAAAAAAAALC0b8hELkNkTVR16SKMSyhAQ8z+47BneJj9jxRndv3EAAAAADwzS2gAGgRHAAAANQAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzPVAAAAABmWdZ2AAAAAAAAAAEAHNEbAAAAAAAAAACwtG/IRC5DZE1UdekijEsoQEPM/uOwZ3iY/Y8UZ3b9xAAAAAA8M0toABoERwAAADYAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RsAAAAAZlnf2gAAAAAAAAABAAAAAwAAAAMAHNEbAAAAAAAAAAAQfdFrLDgzSIIugR73qs8U0ZiKbwBUclTTPh5thlbgnABZJS1VWnWhAAAAawAAAlEAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAaBGEAAAAAZkspCwAAAAAAAAABABzRGwAAAAAAAAAAEH3Rayw4M0iCLoEe96rPFNGYim8AVHJU0z4ebYZW4JwAWSUWDOONoQAAAGsAAAJRAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAAAAAAAAAAAAAAAAAwAAAAAAGgRhAAAAAGZLKQsAAAAAAAAAAAAc0RsAAAAAAAAAAOB26kp4HTiVrMpcI5v4TUl/Foze0jhexv+oNrUxY69eAAAAF0h26AAAHNEbAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            tx3.ResultMetaXdr);

        var tx4 = transactions[3];
        Assert.AreEqual(TransactionInfo.TransactionStatus.SUCCESS, tx4.Status);
        Assert.AreEqual("89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db4", tx4.TxHash);
        Assert.AreEqual(1888539L, tx4.Ledger);
        Assert.AreEqual(1717166042, tx4.CreatedAt);
        Assert.AreEqual(4, tx4.ApplicationOrder);
        Assert.IsFalse(tx4.FeeBump);
        Assert.AreEqual(
            "AAAAAgAAAACxMt2gKYOehEoVbmh9vfvZ4mVzXFSNTbAU5S4a8zorrAA4wrwAHLqRAAAADAAAAAAAAAAAAAAAAQAAAAAAAAAYAAAAAQAAAAAAAAAAAAAAALEy3aApg56EShVuaH29+9niZXNcVI1NsBTlLhrzOiusz3K+BVgRzXig/Bhz1TL5Qy+Ibv6cDvCfdaAtBMMFPcYAAAAAHXUVmJM11pdJSKKV52UJrVYlvxaPLmmg17nMe0HGy0MAAAABAAAAAAAAAAEAAAAAAAAAAAAAAACxMt2gKYOehEoVbmh9vfvZ4mVzXFSNTbAU5S4a8zorrM9yvgVYEc14oPwYc9Uy+UMviG7+nA7wn3WgLQTDBT3GAAAAAB11FZiTNdaXSUiiledlCa1WJb8Wjy5poNe5zHtBxstDAAAAAAAAAAEAAAAAAAAAAQAAAAcddRWYkzXWl0lIopXnZQmtViW/Fo8uaaDXucx7QcbLQwAAAAEAAAAGAAAAAbolCtTsMrJvK0M2SaskFsaMajj3iAZbXxELZHwDyE5dAAAAFAAAAAEABf2jAAAd1AAAAGgAAAAAADjCWAAAAAHzOiusAAAAQM+qaiMKxMoCVNjdRIh3X9CSxkjAm0BpXYDB9Fd+DS0guYKiY3TMaVe243UB008iBn5ynQv724rReXlg7iFqXQA=",
            tx4.EnvelopeXdr);
        Assert.AreEqual("AAAAAAAw3cUAAAAAAAAAAQAAAAAAAAAYAAAAAKg/pGuhtOG27rIpG8xhUIp46CStGWOcsGlNsTQv44UOAAAAAA==",
            tx4.ResultXdr);
        Assert.AreEqual(
            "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",
            tx4.ResultMetaXdr);

        #region Tx4DiagnosticEvents

        var tx4DiagnosticEventsXdr = tx4.DiagnosticEventsXdr;
        Assert.IsNotNull(tx4DiagnosticEventsXdr);
        Assert.AreEqual(19, tx4DiagnosticEventsXdr.Length);

        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACnJlYWRfZW50cnkAAAAAAAUAAAAAAAAAAg==",
            tx4DiagnosticEventsXdr[0]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAC3dyaXRlX2VudHJ5AAAAAAUAAAAAAAAAAQ==",
            tx4DiagnosticEventsXdr[1]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEGxlZGdlcl9yZWFkX2J5dGUAAAAFAAAAAAAAHdQ=",
            tx4DiagnosticEventsXdr[2]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEWxlZGdlcl93cml0ZV9ieXRlAAAAAAAABQAAAAAAAABo",
            tx4DiagnosticEventsXdr[3]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADXJlYWRfa2V5X2J5dGUAAAAAAAAFAAAAAAAAAFQ=",
            tx4DiagnosticEventsXdr[4]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADndyaXRlX2tleV9ieXRlAAAAAAAFAAAAAAAAAAA=",
            tx4DiagnosticEventsXdr[5]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADnJlYWRfZGF0YV9ieXRlAAAAAAAFAAAAAAAAAAA=",
            tx4DiagnosticEventsXdr[6]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD3dyaXRlX2RhdGFfYnl0ZQAAAAAFAAAAAAAAAGg=",
            tx4DiagnosticEventsXdr[7]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAADnJlYWRfY29kZV9ieXRlAAAAAAAFAAAAAAAAHdQ=",
            tx4DiagnosticEventsXdr[8]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD3dyaXRlX2NvZGVfYnl0ZQAAAAAFAAAAAAAAAAA=",
            tx4DiagnosticEventsXdr[9]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACmVtaXRfZXZlbnQAAAAAAAUAAAAAAAAAAA==",
            tx4DiagnosticEventsXdr[10]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD2VtaXRfZXZlbnRfYnl0ZQAAAAAFAAAAAAAAAAA=",
            tx4DiagnosticEventsXdr[11]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACGNwdV9pbnNuAAAABQAAAAAABTO4",
            tx4DiagnosticEventsXdr[12]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAACG1lbV9ieXRlAAAABQAAAAAAAPkD",
            tx4DiagnosticEventsXdr[13]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEWludm9rZV90aW1lX25zZWNzAAAAAAAABQAAAAAAAmiz",
            tx4DiagnosticEventsXdr[14]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAD21heF9yd19rZXlfYnl0ZQAAAAAFAAAAAAAAADA=",
            tx4DiagnosticEventsXdr[15]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19kYXRhX2J5dGUAAAAFAAAAAAAAAGg=",
            tx4DiagnosticEventsXdr[16]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19jb2RlX2J5dGUAAAAFAAAAAAAAHdQ=",
            tx4DiagnosticEventsXdr[17]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAE21heF9lbWl0X2V2ZW50X2J5dGUAAAAABQAAAAAAAAAA",
            tx4DiagnosticEventsXdr[18]);

        #endregion

        #region Tx4Events

        var tx4Events = tx4.Events;
        Assert.IsNotNull(tx4Events);
        var tx4TransactionEvents = tx4Events.TransactionEventsXdr;
        Assert.IsNotNull(tx4TransactionEvents);
        Assert.AreEqual(2, tx4TransactionEvents.Length);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAoAAAAAAAAAAAAAAAAAWOuO",
            tx4TransactionEvents[0]);
        Assert.AreEqual(
            "AAAAAQAAAAAAAAAB15KLcsJwPM/q9+uf9O9NUEpVqLl5/JtFDqLIQrTRzmEAAAABAAAAAAAAAAIAAAAPAAAAA2ZlZQAAAAASAAAAAAAAAADte5nJrehJq/pu3qlV/bASRSOiJVXdNC+gQW/nxVNWuQAAAAr/////////////////8/qT",
            tx4TransactionEvents[1]);

        var tx4DiagnosticEvents = tx4Events.DiagnosticEventsXdr;
        Assert.IsNotNull(tx4DiagnosticEvents);
        Assert.AreEqual(3, tx4DiagnosticEvents.Length);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19kYXRhX2J5dGUAAAAFAAAAAAAAAbg=",
            tx4DiagnosticEvents[0]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAEG1heF9yd19jb2RlX2J5dGUAAAAFAAAAAAAAQEw=",
            tx4DiagnosticEvents[1]);
        Assert.AreEqual(
            "AAAAAAAAAAAAAAAAAAAAAgAAAAAAAAACAAAADwAAAAxjb3JlX21ldHJpY3MAAAAPAAAAE21heF9lbWl0X2V2ZW50X2J5dGUAAAAABQAAAAAAAAEE",
            tx4DiagnosticEvents[2]);

        var tx4ContractEvents = tx4Events.ContractEventsXdr;
        Assert.IsNotNull(tx4ContractEvents);
        Assert.AreEqual(1, tx4ContractEvents.Length);
        Assert.AreEqual(1, tx4ContractEvents[0].Length);
        Assert.AreEqual(
            "AAAAAAAAAAHf65G24dyt1q+Xu3xFX5fzdHcKf3j2lXO5n11b+EnOfAAAAAEAAAAAAAAAAQAAAA8AAAAEaW5pdAAAABAAAAABAAAABQAAAAUAAAAAAAaRmQAAABIAAAAAAAAAACcMY2GvjF3igK326WyiU8hv107p9YxvAS29gt1fml2WAAAAEgAAAAAAAAAAyewwXk7lqpxiQNYP3VlZ1EEprNK+dSBV4KQ9iluwbx8AAAASAAAAAAAAAAAY2Rm1IXXndEI0rYg2bt1/rw2mi1SYOUT2qeKPvf56cgAAABIAAAABusKzizgXRsUWKJQRrpWHAWG/yujQ6LBT/pMDljEiAeg=",
            tx4ContractEvents[0][0]);

        #endregion

        var tx5 = transactions[4];
        Assert.AreEqual(TransactionInfo.TransactionStatus.FAILED, tx5.Status);
        Assert.AreEqual("89ed109b74a65e28f6771b78ca70c6aa937792eea16506eb359cb58cc94e5db5", tx5.TxHash);
        Assert.AreEqual(1888540L, tx5.Ledger);
        Assert.AreEqual(1717166047, tx5.CreatedAt);
        Assert.AreEqual(1, tx5.ApplicationOrder);
        Assert.IsFalse(tx5.FeeBump);
        Assert.AreEqual(
            "AAAAAgAAAAAxLMEcxmfUgNzL687Js4sX/jmFQDqTo1Lj4KDoC1PeSQAehIAAAAIJAAtMUQAAAAEAAAAAAAAAAAAAAABmWeAVAAAAAQAAAAlwc3BiOjMyMTcAAAAAAAACAAAAAQAAAACKlutUN5GT3UOoE2BUkNtJEwoipGOinBFsQtXgpIZMxQAAAAEAAAAA433o+yremWU3t88cKpfpHR+JMFR44JHzmBGni6hqCEYAAAACQVRVQUgAAAAAAAAAAAAAAGfK1mN4mg51jbX6by6TWghGynQ463doEDgzriqZo9bzAAAAAAaOd4AAAAABAAAAAIqW61Q3kZPdQ6gTYFSQ20kTCiKkY6KcEWxC1eCkhkzFAAAAAQAAAADjfej7Kt6ZZTe3zxwql+kdH4kwVHjgkfOYEaeLqGoIRgAAAAJBVFVTRAAAAAAAAAAAAAAAZ8rWY3iaDnWNtfpvLpNaCEbKdDjrd2gQODOuKpmj1vMAAAAAADh1IAAAAAAAAAACC1PeSQAAAEBoad/kqj/4Sqq5tC6HyeMm5LJKM1VqKRGZc3e4uvA3ITThwn2nNMRJRegdQrLrPBTSgw51nY8npilXVIds7I0OpIZMxQAAAEDTZNaLjIDMWPDdCxa1ZB28vUxTcS/0xykOFTI/JAz096vX6Y7wI0QvnbPM7KCoL0cJAciD+pJxNqXQ2Aff1hoO",
            tx5.EnvelopeXdr);
        Assert.AreEqual("AAAAAAAAAMj/////AAAAAgAAAAAAAAAB////+wAAAAAAAAAB////+wAAAAA=", tx5.ResultXdr);
        Assert.AreEqual(
            "AAAAAwAAAAAAAAACAAAAAwAc0RwAAAAAAAAAADEswRzGZ9SA3Mvrzsmzixf+OYVAOpOjUuPgoOgLU95JAAAAFxzxIbUAAAIJAAtMUAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAMAAAAAABzRGgAAAABmWd/VAAAAAAAAAAEAHNEcAAAAAAAAAAAxLMEcxmfUgNzL687Js4sX/jmFQDqTo1Lj4KDoC1PeSQAAABcc8SG1AAACCQALTFEAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAADAAAAAAAc0RwAAAAAZlnf3wAAAAAAAAAAAAAAAAAAAAA=",
            tx5.ResultMetaXdr);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgers returns ledger details with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgers_WithValidRequest_ReturnsLedgersResponse()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "8675309",
              "result": {
                "ledgers": [
                  {
                    "hash": "63d98f536ee68d1b27b5b89f23af5311b7569a24faf1403ad0b52b633b07be99",
                    "sequence": 50,
                    "ledgerCloseTime": "1727097600",
                    "headerXdr": "AAAAAA==",
                    "metadataXdr": "AAAAAA=="
                  },
                  {
                    "hash": "a2bba8c3c6e197b95e0234a8e45a227cc47afea9299c0a577e6e94e4b9e53add",
                    "sequence": 51,
                    "ledgerCloseTime": "1727097605",
                    "headerXdr": "AAAAAQ==",
                    "metadataXdr": "AAAAAQ=="
                  }
                ],
                "latestLedger": 100,
                "latestLedgerCloseTime": 1727097900,
                "oldestLedger": 1,
                "oldestLedgerCloseTime": 1727094000,
                "cursor": "214748364801"
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgers(new GetLedgersRequest { StartLedger = 50 });

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(100L, response.LatestLedger);
        Assert.AreEqual(1727097900L, response.LatestLedgerCloseTime);
        Assert.AreEqual(1L, response.OldestLedger);
        Assert.AreEqual(1727094000L, response.OldestLedgerCloseTime);
        Assert.AreEqual("214748364801", response.Cursor);

        var ledgers = response.Ledgers;
        Assert.IsNotNull(ledgers);
        Assert.AreEqual(2, ledgers.Length);

        var ledger1 = ledgers[0];
        Assert.AreEqual("63d98f536ee68d1b27b5b89f23af5311b7569a24faf1403ad0b52b633b07be99", ledger1.Hash);
        Assert.AreEqual(50L, ledger1.Sequence);
        Assert.AreEqual("1727097600", ledger1.LedgerCloseTime);
        Assert.AreEqual("AAAAAA==", ledger1.HeaderXdr);
        Assert.AreEqual("AAAAAA==", ledger1.MetadataXdr);

        var ledger2 = ledgers[1];
        Assert.AreEqual("a2bba8c3c6e197b95e0234a8e45a227cc47afea9299c0a577e6e94e4b9e53add", ledger2.Hash);
        Assert.AreEqual(51L, ledger2.Sequence);
        Assert.AreEqual("1727097605", ledger2.LedgerCloseTime);
        Assert.AreEqual("AAAAAQ==", ledger2.HeaderXdr);
        Assert.AreEqual("AAAAAQ==", ledger2.MetadataXdr);
    }

    /// <summary>
    ///     Verifies that StellarRpcServer.GetLedgerEntries returns config setting ledger entries with correct properties.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithConfigSettingEntries_ReturnsConfigSettingEntries()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "cee63f05-e7ad-42c8-bc79-ceb9374043a4",
              "result": {
                "entries": [
                  {
                    "key": "AAAACAAAAAA=",
                    "xdr": "AAAACAAAAAAAAQAA",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAE=",
                    "xdr": "AAAACAAAAAEAAAAAHc1lAAAAAAAF9eEAAAAAAAAAABkCgAAA",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAI=",
                    "xdr": "AAAACAAAAAIAAADIAAehIAAAAH0AARFwAAAAKAADDUAAAAAZAAEEAAAAAAAAABhqAAAAAAAAJxAAAAAAAAAG+gAAAAAR4aMAAAAAAAAAJmwAAAAAAAAvVAAAE4g=",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAM=",
                    "xdr": "AAAACAAAAAMAAAAAAAA/aw==",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAQ=",
                    "xdr": "AAAACAAAAAQAACAGAAAAAAAAJxA=",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAU=",
                    "xdr": "AAAACAAAAAUAARgAAAEYAAAAAAAAAAZY",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAY=",
                    "xdr": "AAAACAAAAAYAAAAtAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAbIAAAAAAAAAEAAAAAAAAAAAAAAAKgAAAAAAAAAQAAAAAAAAAAAAAAAsAAAAAAAAABAAAAAAAAAAAAAAAScAAAAAAAAAAAAAAAAAAAAAAAAAPAAAAAAAAAAAAAAAAAAAAAAAAADdAAAAAAAAABoAAAAAAAAAAAAAAUsAAAAAAAAREQAAAAAAAAAAAAAONAAAAAAAABtlAAAAAAAAAAAAAJ1AAAAAAAAAAAAAAAAAAAAAAAAFws8AAAAAAAAP2wAAAAAAAAAAAAZeygAAAAAAALKQAAAAAAAAAAAAAKC2AAAAAAAAAnoAAAAAAAAAAAAAB5kAAAAAAAAAAAAAAAAAAAAAAAAZUQAAAAAAABc3AAAAAAAAAAAAAALHAAAAAAAAAAAAAAAAAAAAAAAjUjQAAAAAAAAAAAAAAAAAAAAAAAAQUAAAAAAAAAAAAAAAAAAAAAAAABJsAAAAAAAAAAAAAAAAAAAAAAAAEkgAAAAAAAAAAAAAAAAAAAAAAAAQoAAAAAAAAAAAAAAAAAAAAAAAAAN0AAAAAAAAAAAAAAAAAAAAAAAABCMAAAAAAAAB9gAAAAAAAAAAAAEddQAAAAAAAGNCAAAAAAAAAAAAAAAAAAAAAAAIQFAAAAAAAAAAAAAAAAAAAAAAAAKw6wAAAAAAAAAAAAAAAAAAAAAAAHUlAAAAAAAAAAAAAAAAAAAAAAAQMkkAAAAAAAAAAAAAAAAAAAAAAAOfGAAAAAAAAAAAAAAAAAAAAAAABQMcAAAAAAAAAAAAAAAAAAAAAAAKtZUAAAAAAAAAAAAAAAAAAAAAAAaNRwAAAAAAAAAAAAAAAAAAAAAAAAAcAAAAAAAAAAAAAKgWAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAdhAAAAAAAAAAAAAAAAAAAAAAAACnXAAAAAAAAAAAAAAAAAAAAAAAADOQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFn+AAAAAAAAAAAAAAAAAAAAAAAApfgAAAAAAAAAAAAAAAAAAAAAAAymLgAAAAAAAAAAAAAAAAAAAAAABIiMAAAAAAAAAAAAAAAAAAAAAAAAAA4AAAAAAAAAAAAAB1oAAAAAAAAAAAAAAAAAAAAAAC3KSgAAAAAAAAAA",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAc=",
                    "xdr": "AAAACAAAAAcAAAAtAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADyAAAAAAAAAYAAAAAAAAAAAAAAAAAAAAAAAAABgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIGpQAAAAAAABMnAAAAAAAAAAAAAQ9gAAAAAAAABMEAAAAAAAAAAAAAAA4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAALUAAAAAAAAAAAAAAAAAAAAAAAAAYwAAAAAAAAAAAAAAAAAAAAAAAABjAAAAAAAAAAAAAAAAAAAAAAAAAGMAAAAAAAAAAAAAAAAAAAAAAAAAYwAAAAAAAAAAAAAAAAAAAAAAAABjAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABEnAAAAAAAABk5AAAAAAAAAAAAAAAAAAAAAAAAuWgAAAAAAAAAAAAAAAAAAAAAAAA0bAAAAAAAAAAAAAAAAAAAAAAAABiNAAAAAAAAAAAAAAAAAAAAAAAA/J4AAAAAAAAAAAAAAAAAAAAAAABxkgAAAAAAAAAAAAAAAAAAAAAAALvfAAAAAAAAAAAAAAAAAAAAAAABkz0AAAAAAAAAAAAAAAAAAAAAAACOKgAAAAAAAAAAAAAAAAAAAAAAAAEBAAAAAAAAAAAAARQwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA5FQAAAAAAAAAAAAAAAAAAAAAAABqxAAAAAAAAAAAAAAAAAAAAAAAABAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAfpgAAAAAAAAAAAAAAAAAAAAAAAANWEAAAAAAAAAAAAAAAAAAAAAAAF9ZQAAAAAAAAAAAAAAAAAAAAAAACPYAAAAAAAAAAAAAAAAAAAAAAAAAH4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAg=",
                    "xdr": "AAAACAAAAAgAAAD6",
                    "lastModifiedLedgerSeq": 276293
                  },
                  {
                    "key": "AAAACAAAAAk=",
                    "xdr": "AAAACAAAAAkAAQAA",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAo=",
                    "xdr": "AAAACAAAAAoAL3YAAABDgAAfpAAAAAAAAAAINwAAAAAAABBuAAAD6AAAAB4AAABAAAGGoAAAAAc=",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAs=",
                    "xdr": "AAAACAAAAAsAAABk",
                    "lastModifiedLedgerSeq": 1157
                  },
                  {
                    "key": "AAAACAAAAAw=",
                    "xdr": "AAAACAAAAAwAAAAeAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAAAZAAAAAAAAABkAAAAAAAAAGQAAAAAAAALxAAAAAAAAA0IAAAAAAAADkwAAAAAAAAOTAAAAAAAAA+QAAAAAAAAD5AAAAAAAAAPkAAAAAAAAA+Q",
                    "lastModifiedLedgerSeq": 512
                  },
                  {
                    "key": "AAAACAAAAA0=",
                    "xdr": "AAAACAAAAA0AAAAGAAAAAQAAAAAAAAAA",
                    "lastModifiedLedgerSeq": 575
                  },
                  {
                    "key": "AAAACAAAAA4=",
                    "xdr": "AAAACAAAAA4AAAAL",
                    "lastModifiedLedgerSeq": 575
                  },
                  {
                    "key": "AAAACAAAAA8=",
                    "xdr": "AAAACAAAAA8AAAAMAAAAAAAAEBs=",
                    "lastModifiedLedgerSeq": 175
                  },
                  {
                    "key": "AAAACAAAABA=",
                    "xdr": "AAAACAAAABAAAAG8AAABuQAAADcAAAB7AAAADQ==",
                    "lastModifiedLedgerSeq": 175
                  }
                ],
                "latestLedger": 1172233
              }
            }
            """;
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var response = await sorobanServer.GetLedgerEntries([]);

        // Assert
        Assert.IsNotNull(response);
        var entries = response.LedgerEntries;
        Assert.IsNotNull(entries);
        Assert.AreEqual(1172233U, response.LatestLedger);
        Assert.AreEqual(17, entries.Length);

        var entry0 = entries[0] as ConfigSettingContractMaxSizeBytes;
        Assert.IsNotNull(entry0);
        Assert.AreEqual(65536U, entry0.InnerValue);

        var entry1 = entries[1] as ConfigSettingContractCompute;
        Assert.IsNotNull(entry1);
        Assert.AreEqual(500000000L, entry1.LedgerMaxInstructions);
        Assert.AreEqual(100000000L, entry1.TxMaxInstructions);
        Assert.AreEqual(25L, entry1.FeeRatePerInstructionsIncrement);
        Assert.AreEqual(41943040U, entry1.TxMemoryLimit);

        var entry2 = entries[2] as ConfigSettingContractLedgerCost;
        Assert.IsNotNull(entry2);
        Assert.AreEqual(200U, entry2.LedgerMaxDiskReadEntries);
        Assert.AreEqual(500000U, entry2.LedgerMaxDiskReadBytes);
        Assert.AreEqual(125U, entry2.LedgerMaxWriteLedgerEntries);
        Assert.AreEqual(70000U, entry2.LedgerMaxWriteBytes);
        Assert.AreEqual(40U, entry2.TxMaxDiskReadEntries);
        Assert.AreEqual(200000U, entry2.TxMaxDiskReadBytes);
        Assert.AreEqual(25U, entry2.TxMaxWriteLedgerEntries);
        Assert.AreEqual(66560U, entry2.TxMaxWriteBytes);
        Assert.AreEqual(6250L, entry2.FeeDiskReadLedgerEntry);
        Assert.AreEqual(10000L, entry2.FeeWriteLedgerEntry);
        Assert.AreEqual(1786L, entry2.FeeDiskRead1Kb);
        Assert.AreEqual(300000000L, entry2.SorobanStateTargetSizeBytes);
        Assert.AreEqual(9836L, entry2.RentFee1KbSorobanStateSizeLow);
        Assert.AreEqual(12116L, entry2.RentFee1KbSorobanStateSizeHigh);
        Assert.AreEqual(5000U, entry2.SorobanStateRentFeeGrowthFactor);

        var entry3 = entries[3] as ConfigSettingContractHistoricalData;
        Assert.IsNotNull(entry3);
        Assert.AreEqual(16235L, entry3.FeeHistorical1Kb);

        var entry4 = entries[4] as ConfigSettingContractEvents;
        Assert.IsNotNull(entry4);
        Assert.AreEqual(8198U, entry4.TxMaxContractEventsSizeBytes);
        Assert.AreEqual(10000L, entry4.FeeContractEvents1Kb);

        var entry5 = entries[5] as ConfigSettingContractBandwidth;
        Assert.IsNotNull(entry5);
        Assert.AreEqual(71680U, entry5.LedgerMaxTxsSizeBytes);
        Assert.AreEqual(71680U, entry5.TxMaxSizeBytes);
        Assert.AreEqual(1624L, entry5.FeeTxSize1Kb);

        var entry6 = entries[6] as ConfigSettingContractCostParamsCpuInstructions;
        Assert.IsNotNull(entry6);
        var paramEntries = entry6.ParamEntries;
        Assert.IsNotNull(paramEntries);
        Assert.AreEqual(45, paramEntries.Length);

        var pEntry0 = paramEntries[0];
        Assert.IsNotNull(pEntry0);
        Assert.IsInstanceOfType(pEntry0.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(4L, pEntry0.ConstTerm);
        Assert.AreEqual(0L, pEntry0.LinearTerm);

        var pEntry1 = paramEntries[1];
        Assert.IsNotNull(pEntry1);
        Assert.IsInstanceOfType(pEntry1.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(434L, pEntry1.ConstTerm);
        Assert.AreEqual(16L, pEntry1.LinearTerm);

        var pEntry33 = paramEntries[33];
        Assert.IsNotNull(pEntry33);
        Assert.IsInstanceOfType(pEntry33.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(43030L, pEntry33.ConstTerm);
        Assert.AreEqual(0L, pEntry33.LinearTerm);

        var pEntry44 = paramEntries[44];
        Assert.IsNotNull(pEntry44);
        Assert.IsInstanceOfType(pEntry44.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(3000906L, pEntry44.ConstTerm);
        Assert.AreEqual(0L, pEntry44.LinearTerm);

        var entry7 = entries[7] as ConfigSettingContractCostParamsMemoryBytes;
        Assert.IsNotNull(entry7);
        paramEntries = entry7.ParamEntries;
        Assert.IsNotNull(paramEntries);
        Assert.AreEqual(45, paramEntries.Length);

        var pEntry3 = paramEntries[3];
        Assert.IsNotNull(pEntry3);
        Assert.IsInstanceOfType(pEntry3.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(0L, pEntry3.ConstTerm);
        Assert.AreEqual(0L, pEntry3.LinearTerm);

        var pEntry6 = paramEntries[6];
        Assert.IsNotNull(pEntry6);
        Assert.IsInstanceOfType(pEntry6.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(242L, pEntry6.ConstTerm);
        Assert.AreEqual(384L, pEntry6.LinearTerm);

        var pEntry12 = paramEntries[12];
        Assert.IsNotNull(pEntry12);
        Assert.IsInstanceOfType(pEntry12.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(69472L, pEntry12.ConstTerm);
        Assert.AreEqual(1217L, pEntry12.LinearTerm);

        var pEntry30 = paramEntries[30];
        Assert.IsNotNull(pEntry30);
        Assert.IsInstanceOfType(pEntry30.ExtensionPoint, typeof(ExtensionPointZero));
        Assert.AreEqual(0L, pEntry30.ConstTerm);
        Assert.AreEqual(103229L, pEntry30.LinearTerm);

        var entry8 = entries[8] as ConfigSettingContractDataKeySizeBytes;
        Assert.IsNotNull(entry8);
        Assert.AreEqual(250U, entry8.InnerValue);

        var entry9 = entries[9] as ConfigSettingContractDataEntrySizeBytes;
        Assert.IsNotNull(entry9);
        Assert.AreEqual(65536U, entry9.InnerValue);

        var entry10 = entries[10] as StateArchivalSettings;
        Assert.IsNotNull(entry10);
        Assert.AreEqual(3110400U, entry10.MaxEntryTtl);
        Assert.AreEqual(17280U, entry10.MinTemporaryTtl);
        Assert.AreEqual(2073600U, entry10.MinPersistentTtl);
        Assert.AreEqual(2103L, entry10.PersistentRentRateDenominator);
        Assert.AreEqual(4206L, entry10.TempRentRateDenominator);
        Assert.AreEqual(1000U, entry10.MaxEntriesToArchive);
        Assert.AreEqual(30U, entry10.LiveSorobanStateSizeWindowSampleSize);
        Assert.AreEqual(64U, entry10.LiveSorobanStateSizeWindowSamplePeriod);
        Assert.AreEqual(100000U, entry10.EvictionScanSize);
        Assert.AreEqual(7U, entry10.StartingEvictionScanLevel);

        var entry11 = entries[11] as ConfigSettingContractExecutionLanes;
        Assert.IsNotNull(entry11);
        Assert.AreEqual(100U, entry11.LedgerMaxTxCount);

        var entry12 = entries[12] as ConfigSettingLiveSorobanStateSizeWindow;
        Assert.IsNotNull(entry12);
        Assert.AreEqual(30, entry12.InnerValue.Length);
        Assert.AreEqual(100UL, entry12.InnerValue[0]);
        Assert.AreEqual(3012UL, entry12.InnerValue[22]);
        Assert.AreEqual(3984UL, entry12.InnerValue[29]);

        var entry13 = entries[13] as EvictionIterator;
        Assert.IsNotNull(entry13);
        Assert.AreEqual(6U, entry13.BucketListLevel);
        Assert.AreEqual(true, entry13.IsCurrBucket);
        Assert.AreEqual(0UL, entry13.BucketFileOffset);

        var entry14 = entries[14] as ConfigSettingContractParallelComputeV0;
        Assert.IsNotNull(entry14);
        Assert.AreEqual(11U, entry14.LedgerMaxDependentTxClusters);

        var entry15 = entries[15] as ConfigSettingContractLedgerCostExtV0;
        Assert.IsNotNull(entry15);
        Assert.AreEqual(4123L, entry15.FeeWrite1Kb);
        Assert.AreEqual(12U, entry15.TxMaxFootprintEntries);

        var entry16 = entries[16] as ConfigSettingScpTiming;
        Assert.IsNotNull(entry16);
        Assert.AreEqual(444U, entry16.LedgerTargetCloseTimeMilliseconds);
        Assert.AreEqual(441U, entry16.NominationTimeoutInitialMilliseconds);
        Assert.AreEqual(55U, entry16.NominationTimeoutIncrementMilliseconds);
        Assert.AreEqual(123U, entry16.BallotTimeoutInitialMilliseconds);
        Assert.AreEqual(13U, entry16.BallotTimeoutIncrementMilliseconds);
    }

    /// <summary>
    ///     Verifies that a JSON-RPC error response (HTTP 200, no <c>result</c> member) throws a
    ///     <see cref="SorobanRpcException" /> carrying the RPC error code and message, using the error
    ///     returned when TTL ledger entries are queried directly.
    /// </summary>
    [TestMethod]
    public async Task GetLedgerEntries_WithTtlEntries_ThrowsSorobanRpcException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "fd6785fe-3535-4106-b979-b0f01e2ab541",
              "error": {
                "code": -32602,
                "message": "ledger ttl entries cannot be queried directly"
              }
            }
            """;

        var ledgerKeyTtl = new LedgerKey[]
        {
            new LedgerKeyTtl("fsh67B45yRcC/gKPI2ky8EPbFMtc8y0fnjUDaI36OKc="),
        };
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var exception =
            await Assert.ThrowsExceptionAsync<SorobanRpcException>(() => sorobanServer.GetLedgerEntries(ledgerKeyTtl));

        // Assert
        Assert.AreEqual(-32602, exception.Code);
        Assert.AreEqual("ledger ttl entries cannot be queried directly", exception.ErrorMessage);
        Assert.IsNull(exception.ErrorData);
        StringAssert.Contains(exception.Message, "ledger ttl entries cannot be queried directly");
    }

    /// <summary>
    ///     Verifies that the optional JSON-RPC <c>data</c> member is preserved when it holds a string.
    /// </summary>
    [TestMethod]
    public async Task GetEvents_WithJsonRpcErrorCarryingStringData_ThrowsSorobanRpcExceptionWithData()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "198cb1a8-9104-4446-a269-88bf000c2721",
              "error": {
                "code": -32600,
                "message": "startLedger must be within the ledger range: 2223 - 12223",
                "data": "requested ledger 1"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var exception = await Assert.ThrowsExceptionAsync<SorobanRpcException>(
            () => sorobanServer.GetEvents(new GetEventsRequest { StartLedger = 1 }));

        // Assert
        Assert.AreEqual(-32600, exception.Code);
        Assert.AreEqual("startLedger must be within the ledger range: 2223 - 12223", exception.ErrorMessage);
        Assert.IsNotNull(exception.ErrorData);
        Assert.AreEqual("requested ledger 1", exception.ErrorData.Value.GetString());
    }

    /// <summary>
    ///     Verifies that a structured JSON-RPC <c>data</c> member is preserved whole rather than being
    ///     flattened or dropped.
    /// </summary>
    [TestMethod]
    public async Task SimulateTransaction_WithJsonRpcErrorCarryingObjectData_ThrowsSorobanRpcExceptionWithData()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "7a10e4b0-1a51-4a1b-b0a8-0c9b7c4d5a2f",
              "error": {
                "code": -32602,
                "message": "invalid parameters",
                "data": {
                  "field": "authMode",
                  "allowed": ["enforce", "record", "record_allow_nonroot"]
                }
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var exception = await Assert.ThrowsExceptionAsync<SorobanRpcException>(
            () => sorobanServer.SimulateTransaction(CreateDummyTransaction(false)));

        // Assert
        Assert.AreEqual(-32602, exception.Code);
        Assert.IsNotNull(exception.ErrorData);
        var data = exception.ErrorData.Value;
        Assert.AreEqual("authMode", data.GetProperty("field").GetString());
        Assert.AreEqual(3, data.GetProperty("allowed").GetArrayLength());
    }

    /// <summary>
    ///     Verifies that a JSON-RPC error without the optional <c>message</c> member still throws a
    ///     <see cref="SorobanRpcException" /> instead of failing to deserialize.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithJsonRpcErrorWithoutMessage_ThrowsSorobanRpcException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "0b0b4d4a-4b5a-4a4e-9f0e-6f2b3c4d5e6f",
              "error": {
                "code": -32603
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var exception = await Assert.ThrowsExceptionAsync<SorobanRpcException>(() => sorobanServer.GetHealth());

        // Assert
        Assert.AreEqual(-32603, exception.Code);
        Assert.IsNull(exception.ErrorMessage);
        StringAssert.Contains(exception.Message, "-32603");
    }

    /// <summary>
    ///     Verifies that a JSON-RPC error arriving with a null <c>id</c> is reported as the server's error.
    ///     JSON-RPC 2.0 §5 requires a null id exactly when the server could not read the request's id at all —
    ///     a parse error or an invalid request — so such a response carries the explanation the caller needs.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithJsonRpcErrorAndNullResponseId_ThrowsSorobanRpcException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": null,
              "error": {
                "code": -32700,
                "message": "Parse error"
              }
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act
        var exception = await Assert.ThrowsExceptionAsync<SorobanRpcException>(() => sorobanServer.GetHealth());

        // Assert
        Assert.AreEqual(-32700, exception.Code);
        Assert.AreEqual("Parse error", exception.ErrorMessage);
    }

    /// <summary>
    ///     Verifies that a body holding the JSON literal <c>null</c> — no response object at all — is reported as
    ///     a protocol failure rather than reaching the caller as a <see cref="NullReferenceException" />.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithJsonNullResponseBody_ThrowsClientProtocolException()
    {
        // Arrange
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent("null");

        // Act & Assert
        var exception =
            await Assert.ThrowsExceptionAsync<ClientProtocolException>(() => sorobanServer.GetHealth());
        StringAssert.Contains(exception.Message, "no object");
    }

    /// <summary>
    ///     Verifies that a JSON-RPC envelope carrying neither a <c>result</c> nor an <c>error</c> member is
    ///     rejected rather than silently returning null to a caller whose return type promises otherwise.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithEnvelopeMissingResultAndError_ThrowsClientProtocolException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "a0f2f0f0-6a1f-4a3e-8f2d-9c1b0a7d3e4f"
            }
            """;

        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);

        // Act & Assert
        var exception =
            await Assert.ThrowsExceptionAsync<ClientProtocolException>(() => sorobanServer.GetHealth());
        StringAssert.Contains(exception.Message, "no usable result");
    }

    /// <summary>
    ///     Verifies that an explicit <c>"result": null</c> is rejected the same way as an absent result member.
    /// </summary>
    [TestMethod]
    public async Task GetHealth_WithNullResult_ThrowsClientProtocolException()
    {
        // Arrange
        const string json =
            """
            {
              "jsonrpc": "2.0",
              "id": "a0f2f0f0-6a1f-4a3e-8f2d-9c1b0a7d3e4f",
              "result": null
            }
            """;

        // Act & Assert
        // The message must not claim the response carried no result member: this one does carry it.
        using var sorobanServer = Utils.CreateTestStellarRpcServerWithContent(json);
        var exception =
            await Assert.ThrowsExceptionAsync<ClientProtocolException>(() => sorobanServer.GetHealth());
        StringAssert.Contains(exception.Message, "no usable result");
        StringAssert.DoesNotMatch(exception.Message, new System.Text.RegularExpressions.Regex("neither"));
    }

    private Transaction CreateDummyTransaction(bool sign = true)
    {
        var account = new Account(AccountId, 0);
        var transaction = new TransactionBuilder(account)
            .AddOperation(new BeginSponsoringFutureReservesOperation(_account))
            .Build();
        if (sign)
        {
            transaction.Sign(_account);
        }
        return transaction;
    }

    // Stellar RPC only simulates transactions holding a single invokeHostFunction operation, so the
    // simulateTransaction wire-format tests use this fixture rather than CreateDummyTransaction.
    private Transaction CreateDummyInvokeContractTransaction()
    {
        var account = new Account(AccountId, 0);
        return new TransactionBuilder(account)
            .AddOperation(new InvokeContractOperation(
                new ScContractId("CDSUR2JFKSUORJLUA2FISW7P6ALDTS2PDK6AYQZ7G4CSY5WZS5QVSM47"),
                new SCSymbol("increment"),
                []))
            .Build();
    }

    private FeeBumpTransaction CreateDummyFeeBumpTransaction(bool sign = true)
    {
        var innerTransaction = CreateDummyTransaction();
        const long maxFee = 10000;

        var feeBumpTransaction = TransactionBuilder.BuildFeeBumpTransaction(
            _account,
            innerTransaction,
            maxFee
        );

        if (sign)
        {
            feeBumpTransaction.Sign(_account);
        }

        return feeBumpTransaction;
    }

    [TestMethod]
    public void Constructor_WithHttpResilienceOptions_CreatesStellarRpcServerWithResilience()
    {
        // Arrange
        var resilienceOptions = new HttpResilienceOptions
        {
            MaxRetryCount = 3,
            BaseDelay = TimeSpan.FromMilliseconds(200),
            MaxDelay = TimeSpan.FromSeconds(5),
        };

        // Act
        using var server = new StellarRpcServer("https://soroban-testnet.stellar.org", resilienceOptions);

        // Assert - Server should be created successfully
        Assert.IsNotNull(server);
    }

    [TestMethod]
    public void Constructor_WithBearerTokenAndHttpResilienceOptions_CreatesStellarRpcServerWithBoth()
    {
        // Arrange
        var resilienceOptions = new HttpResilienceOptions
        {
            MaxRetryCount = 5,
            BaseDelay = TimeSpan.FromMilliseconds(500),
            MaxDelay = TimeSpan.FromSeconds(15),
        };

        // Act
        using var server = new StellarRpcServer("https://soroban-testnet.stellar.org", resilienceOptions, "test-token");

        // Assert - Server should be created successfully
        Assert.IsNotNull(server);
    }

    [TestMethod]
    public void Constructor_WithNullHttpResilienceOptions_CreatesStellarRpcServerWithDefaultResilience()
    {
        // Act
        using var server = new StellarRpcServer("https://soroban-testnet.stellar.org", null, null);

        // Assert - Server should be created successfully with default resilience (no retries)
        Assert.IsNotNull(server);
    }

    [TestMethod]
    public void Constructor_WithHttpResilienceOptions_UsesResilienceForRequests()
    {
        // Arrange
        var resilienceOptions = new HttpResilienceOptions
        {
            MaxRetryCount = 1,
            BaseDelay = TimeSpan.FromMilliseconds(10),
            UseJitter = false,
        };

        // Act
        using var sorobanServer = new StellarRpcServer("https://soroban-testnet.stellar.org", resilienceOptions);
        // Note: This test verifies the constructor accepts the parameter
        // Actual resilience behavior is tested in DefaultStellarSdkHttpClientTests

        // Assert - Server should be created successfully
        Assert.IsNotNull(sorobanServer);
    }
}