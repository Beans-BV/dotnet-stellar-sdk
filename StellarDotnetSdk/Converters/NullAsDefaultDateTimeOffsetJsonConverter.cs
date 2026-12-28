using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StellarDotnetSdk.Converters;

/// <summary>
///     Reads a JSON <c>null</c> as <c>default(DateTimeOffset)</c> and writes that value back as <c>null</c>. Any
///     other value goes to the converter the serializer options have for <see cref="DateTimeOffset" />.
/// </summary>
/// <remarks>
///     <para>
///         A property-level converter outranks the ones in the options, so without that hand-over a caller's own
///         <see cref="DateTimeOffset" /> converter would be ignored on these properties.
///     </para>
///     <para>
///         Horizon sends <c>"last_modified_time": null</c> for an entry last modified in a ledger outside the history
///         it retains, and the 17.x properties that hold it are a non-nullable <see cref="DateTimeOffset" />. Making
///         them nullable changes their signature, which a patch release can't do, so 17.0.x reads the null as the
///         default value instead of failing the whole response. 18.0.0 makes the properties nullable and removes this
///         converter.
///     </para>
///     <para>
///         Kept <c>internal</c>, unlike most converters here, because a patch release can't add public API. The
///         System.Text.Json source generator can't use it, so a consumer's <see cref="JsonSerializerContext" /> over
///         one of these responses gets a <c>SYSLIB1220</c> warning and the default converter, which still rejects a
///         null.
///     </para>
/// </remarks>
internal sealed class NullAsDefaultDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    /// <inheritdoc />
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType == JsonTokenType.Null
            ? default
            : GetOptionsConverter(options).Read(ref reader, typeToConvert, options);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        if (value == default)
        {
            writer.WriteNullValue();
        }
        else
        {
            GetOptionsConverter(options).Write(writer, value, options);
        }
    }

    private static JsonConverter<DateTimeOffset> GetOptionsConverter(JsonSerializerOptions options)
    {
        return (JsonConverter<DateTimeOffset>)options.GetConverter(typeof(DateTimeOffset));
    }
}
