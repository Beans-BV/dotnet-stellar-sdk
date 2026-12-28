using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Converters;
using StellarDotnetSdk.Responses.Operations;

namespace StellarDotnetSdk.Tests.Responses.Operations;

/// <summary>
///     Unit tests for <see cref="SetTrustlineFlagsOperationResponse" /> class.
/// </summary>
[TestClass]
public class SetTrustlineFlagsOperationResponseTest
{
    /// <summary>
    ///     Verifies that SetTrustlineFlagsOperationResponse can be serialized and deserialized correctly (round-trip).
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithSetTrustlineFlagsOperation_RoundTripsCorrectly()
    {
        // Arrange
        var jsonPath = Utils.GetTestDataPath("setTrustlineFlags.json");
        var json = File.ReadAllText(jsonPath);
        var instance = JsonSerializer.Deserialize<OperationResponse>(json, JsonOptions.DefaultOptions);

        // Act
        var serialized = JsonSerializer.Serialize(instance, JsonOptions.DefaultOptions);
        var back = JsonSerializer.Deserialize<OperationResponse>(serialized, JsonOptions.DefaultOptions);

        // Assert
        Assert.IsNotNull(back);
        AssertTestSetTrustlineFlagsData(back);
    }

    /// <summary>
    ///     Verifies that an operation that only sets flags, which Horizon sends without "clear_flags_s", round-trips with
    ///     null ClearFlags.
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithOnlySetFlags_RoundTripsNullClearFlags()
    {
        // Arrange
        var json = Utils.ReadTestDataWithoutProperty("setTrustlineFlags.json", "clear_flags_s");
        var instance = JsonSerializer.Deserialize<OperationResponse>(json, JsonOptions.DefaultOptions);

        // Act
        var serialized = JsonSerializer.Serialize(instance, JsonOptions.DefaultOptions);
        var back = JsonSerializer.Deserialize<OperationResponse>(serialized, JsonOptions.DefaultOptions);

        // Assert
        var operation = back as SetTrustlineFlagsOperationResponse;
        Assert.IsNotNull(operation);
        Assert.IsNull(operation.ClearFlags);
        CollectionAssert.AreEqual(new[] { "authorized" }, operation.SetFlags);
    }

    /// <summary>
    ///     Verifies that an operation that only clears flags, which Horizon sends without "set_flags_s", round-trips with
    ///     null SetFlags.
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithOnlyClearFlags_RoundTripsNullSetFlags()
    {
        // Arrange
        var json = Utils.ReadTestDataWithoutProperty("setTrustlineFlags.json", "set_flags_s");
        var instance = JsonSerializer.Deserialize<OperationResponse>(json, JsonOptions.DefaultOptions);

        // Act
        var serialized = JsonSerializer.Serialize(instance, JsonOptions.DefaultOptions);
        var back = JsonSerializer.Deserialize<OperationResponse>(serialized, JsonOptions.DefaultOptions);

        // Assert
        var operation = back as SetTrustlineFlagsOperationResponse;
        Assert.IsNotNull(operation);
        Assert.IsNull(operation.SetFlags);
        CollectionAssert.AreEqual(new[] { "authorized_to_maintain_liabilites" }, operation.ClearFlags);
    }

    private static void AssertTestSetTrustlineFlagsData(OperationResponse instance)
    {
        Assert.IsTrue(instance is SetTrustlineFlagsOperationResponse);
        var operation = (SetTrustlineFlagsOperationResponse)instance;

        Assert.AreEqual("credit_alphanum4", operation.AssetType);
        Assert.AreEqual("EUR", operation.AssetCode);
        Assert.AreEqual("GDIROJW2YHMSFZJJ4R5XWWNUVND5I45YEWS5DSFKXCHMADZ5V374U2LM", operation.AssetIssuer);
        Assert.AreEqual("GTRUSTORYHMSFZJJ4R5XWWNUVND5I45YEWS5DSFKXCHMADZ5V374U2LM", operation.Trustor);
        Assert.IsNotNull(operation.SetFlags);
        Assert.IsNotNull(operation.ClearFlags);
        Assert.AreEqual("authorized", operation.SetFlags[0]);
        Assert.AreEqual("authorized_to_maintain_liabilites", operation.ClearFlags[0]);
    }
}