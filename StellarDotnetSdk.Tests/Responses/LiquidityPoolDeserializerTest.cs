using System;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.Converters;
using StellarDotnetSdk.LiquidityPool;
using StellarDotnetSdk.Responses;
using XDR = StellarDotnetSdk.Xdr;

namespace StellarDotnetSdk.Tests.Responses;

/// <summary>
///     Unit tests for deserializing liquidity pool responses from JSON.
/// </summary>
[TestClass]
public class LiquidityPoolDeserializerTest
{
    /// <summary>
    ///     Verifies that LiquidityPoolResponse can be deserialized from JSON correctly.
    /// </summary>
    [TestMethod]
    public void Deserialize_WithLiquidityPoolJson_ReturnsDeserializedLiquidityPool()
    {
        // Arrange
        var jsonPath = Utils.GetTestDataPath("liquidityPool.json");
        var json = File.ReadAllText(jsonPath);

        // Act
        var instance = JsonSerializer.Deserialize<LiquidityPoolResponse>(json, JsonOptions.DefaultOptions);

        // Assert
        Assert.IsNotNull(instance);
        AssertTestData(instance);
    }

    /// <summary>
    ///     Verifies that a LiquidityPoolResponse with a null last_modified_time, which Horizon sends when the
    ///     last modified ledger is older than its retained history, reads it as the default timestamp and writes it back
    ///     as null.
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithNullLastModifiedTime_RoundTripsAsNull()
    {
        // Arrange
        var json = Utils.ReadTestDataWithProperty("liquidityPool.json", "last_modified_time", null);
        var instance = JsonSerializer.Deserialize<LiquidityPoolResponse>(json, JsonOptions.DefaultOptions);

        // Act
        var serialized = JsonSerializer.Serialize(instance, JsonOptions.DefaultOptions);
        var back = JsonSerializer.Deserialize<LiquidityPoolResponse>(serialized, JsonOptions.DefaultOptions);

        // Assert
        Assert.IsNotNull(instance);
        Assert.AreEqual(default, instance.LastModifiedTime);
        StringAssert.Contains(serialized, "\"last_modified_time\":null");
        Assert.IsNotNull(back);
        Assert.AreEqual(default, back.LastModifiedTime);
    }

    /// <summary>
    ///     Verifies that a LiquidityPoolResponse without last_modified_time is rejected: Horizon always sends the
    ///     property, so only a null reads as the default timestamp.
    /// </summary>
    [TestMethod]
    public void Deserialize_WithMissingLastModifiedTime_ThrowsJsonException()
    {
        // Arrange
        var json = Utils.ReadTestDataWithoutProperty("liquidityPool.json", "last_modified_time");

        // Act
        var exception = Assert.ThrowsException<JsonException>(() =>
            JsonSerializer.Deserialize<LiquidityPoolResponse>(json, JsonOptions.DefaultOptions));

        // Assert
        StringAssert.Contains(exception.Message, "last_modified_time");
    }

    /// <summary>
    ///     Verifies that LiquidityPoolResponse can be serialized and deserialized correctly (round-trip).
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithLiquidityPool_RoundTripsCorrectly()
    {
        // Arrange
        var jsonPath = Utils.GetTestDataPath("liquidityPool.json");
        var json = File.ReadAllText(jsonPath);
        var instance = JsonSerializer.Deserialize<LiquidityPoolResponse>(json, JsonOptions.DefaultOptions);

        // Act
        var serialized = JsonSerializer.Serialize(instance, JsonOptions.DefaultOptions);
        var parsed = JsonSerializer.Deserialize<LiquidityPoolResponse>(serialized, JsonOptions.DefaultOptions);

        // Assert
        Assert.IsNotNull(parsed);
        AssertTestData(parsed);
    }

    /// <summary>
    ///     Verifies that Reserve equality comparison works correctly.
    /// </summary>
    [TestMethod]
    public void Reserve_WithDifferentProperties_ComparesCorrectly()
    {
        // Arrange
        var assetA = Asset.Create("PHP:GAP5LETOV6YIE62YAM56STDANPRDO7ZFDBGSNHJQIYGGKSMOZAHOOS2S");
        var assetB = Asset.Create("EURT:GAP5LETOV6YIE62YAM56STDANPRDO7ZFDBGSNHJQIYGGKSMOZAHOOS2S");
        var reserveA = new Reserve
        {
            Amount = "2000.0000000",
            Asset = assetA,
        };

        var reserveB = new Reserve
        {
            Amount = "2000.0000000",
            Asset = assetA,
        };
        var reserveC = new Reserve
        {
            Amount = "1000.0000005",
            Asset = assetA,
        };
        var reserveD = new Reserve
        {
            Amount = "2000.0000000",
            Asset = assetB,
        };

        // Act & Assert
        Assert.AreEqual(reserveA, reserveB);
        Assert.AreNotEqual(reserveA, reserveC);
        Assert.AreNotEqual(reserveA, reserveD);
        Assert.AreNotEqual(reserveC, reserveD);

        var withoutAsset = new Reserve { Amount = "2000.0000000" };
        Assert.AreNotEqual(reserveA, withoutAsset);
        Assert.AreNotEqual(withoutAsset, reserveA);
        Assert.AreEqual(withoutAsset, new Reserve { Amount = "2000.0000000" });
        Assert.AreEqual(withoutAsset.GetHashCode(), new Reserve { Amount = "2000.0000000" }.GetHashCode());
    }


    internal static void AssertTestData(LiquidityPoolResponse instance)
    {
        Assert.IsNotNull(instance);
        Assert.AreEqual(new LiquidityPoolId("93f526d8bc7b38ac6d746c2d0a4bebb548ea31e1574cb146a6e6898030d05144"),
            instance.Id);
        Assert.AreEqual("93f526d8bc7b38ac6d746c2d0a4bebb548ea31e1574cb146a6e6898030d05144", instance.PagingToken);
        Assert.AreEqual(30, instance.FeeBp);
        Assert.AreEqual(XDR.LiquidityPoolType.LiquidityPoolTypeEnum.LIQUIDITY_POOL_CONSTANT_PRODUCT, instance.Type);
        Assert.AreEqual("1", instance.TotalTrustlines);
        Assert.AreEqual("666.6666664", instance.TotalShares);

        Assert.AreEqual("310.0000000", instance.Reserves[0].Amount);
        Assert.AreEqual("native", instance.Reserves[0].Asset?.CanonicalName());

        Assert.AreEqual("1435.2855840", instance.Reserves[1].Amount);
        Assert.AreEqual("TEST:GC6ZBHGJGGTPVLYALOKQNQSQUXHJUYDZ7VLMAPU2MERVTYMKVL2GTEST",
            instance.Reserves[1].Asset?.CanonicalName());
        Assert.AreEqual(1694L, instance.LastModifiedLedger);
        Assert.AreEqual(new DateTimeOffset(2025, 8, 14, 19, 44, 19, TimeSpan.Zero), instance.LastModifiedTime);
        Assert.AreEqual(
            "https://horizon-testnet.stellar.org/liquidity_pools/93f526d8bc7b38ac6d746c2d0a4bebb548ea31e1574cb146a6e6898030d05144/operations{?cursor,limit,order}",
            instance.Links.Operations.Href);
        Assert.AreEqual(
            "https://horizon-testnet.stellar.org/liquidity_pools/93f526d8bc7b38ac6d746c2d0a4bebb548ea31e1574cb146a6e6898030d05144",
            instance.Links.Self.Href);
        Assert.AreEqual(
            "https://horizon-testnet.stellar.org/liquidity_pools/93f526d8bc7b38ac6d746c2d0a4bebb548ea31e1574cb146a6e6898030d05144/transactions{?cursor,limit,order}",
            instance.Links.Transactions.Href);
    }
}