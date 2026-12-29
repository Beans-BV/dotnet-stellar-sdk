using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Converters;
using StellarDotnetSdk.Responses;

namespace StellarDotnetSdk.Tests.Converters;

/// <summary>
///     Tests for how NullAsDefaultDateTimeOffsetJsonConverter treats values other than null, through the
///     LastModifiedTime property it is attached to. Each response's own deserializer test covers null.
/// </summary>
[TestClass]
public class NullAsDefaultDateTimeOffsetJsonConverterTest
{
    /// <summary>
    ///     Verifies that a malformed or non-string timestamp is rejected rather than read as the default value.
    /// </summary>
    [TestMethod]
    [DataRow("\"garbage\"")]
    [DataRow("\"\"")]
    [DataRow("5")]
    [DataRow("{}")]
    public void Deserialize_WithInvalidTimestamp_ThrowsJsonExceptionNamingTheProperty(string timestamp)
    {
        // Arrange
        var json = ReadClaimableBalanceWithTimestamp(JsonNode.Parse(timestamp));

        // Act
        var exception = Assert.ThrowsException<JsonException>(() =>
            JsonSerializer.Deserialize<ClaimableBalanceResponse>(json, JsonOptions.DefaultOptions));

        // Assert
        Assert.AreEqual("$.last_modified_time", exception.Path);
    }

    /// <summary>
    ///     Verifies that a timestamp keeps its fractional seconds and its offset when read and written back.
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithFractionalSecondsAndOffset_KeepsBoth()
    {
        // Arrange
        const string timestamp = "2025-08-14T19:44:19.1234567+07:00";
        var json = ReadClaimableBalanceWithTimestamp(timestamp);

        // Act
        var response = JsonSerializer.Deserialize<ClaimableBalanceResponse>(json, JsonOptions.DefaultOptions);
        var serialized = JsonSerializer.Serialize(response, JsonOptions.DefaultOptions);

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(TimeSpan.FromHours(7), response.LastModifiedTime.Offset);
        Assert.AreEqual(timestamp, (string?)JsonNode.Parse(serialized)!["last_modified_time"]);
    }

    /// <summary>
    ///     Verifies that a DateTimeOffset converter in the caller's own options still reads and writes a timestamp, as it
    ///     did in 17.0.0, although a property-level converter outranks the ones in the options. It doesn't see null.
    /// </summary>
    [TestMethod]
    public void SerializeDeserialize_WithCallersOwnConverter_UsesThatConverter()
    {
        // Arrange
        var options = new JsonSerializerOptions(JsonOptions.DefaultOptions);
        options.Converters.Insert(0, new UnixSecondsConverter());
        var json = ReadClaimableBalanceWithTimestamp(1700000000);

        // Act
        var response = JsonSerializer.Deserialize<ClaimableBalanceResponse>(json, options);
        var serialized = JsonSerializer.Serialize(response, options);

        // Assert
        Assert.IsNotNull(response);
        Assert.AreEqual(DateTimeOffset.FromUnixTimeSeconds(1700000000), response.LastModifiedTime);
        Assert.AreEqual(1700000000L, (long)JsonNode.Parse(serialized)!["last_modified_time"]!);
    }

    private static string ReadClaimableBalanceWithTimestamp(JsonNode? timestamp)
    {
        return Utils.ReadTestDataWithProperty("Responses/claimableBalance.json", "last_modified_time", timestamp);
    }

    private sealed class UnixSecondsConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert,
            JsonSerializerOptions options)
        {
            return DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64());
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(value.ToUnixTimeSeconds());
        }
    }
}
