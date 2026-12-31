using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SchedulerCore.Infrastructure;

public static class OffsetTimestamp
{
    // GetDateTimeOffset alone silently supplies the local offset when it is missing.
    public static DateTimeOffset Parse(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String ||
            !Regex.IsMatch(value.GetString()!, @"T\d\d:\d\d:\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)\z") ||
            !value.TryGetDateTimeOffset(out var instant))
            throw new JsonException("Use ISO date-time with UTC offset or Z.");
        return instant;
    }
}

internal sealed class OffsetTimestampConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        OffsetTimestamp.Parse(JsonElement.ParseValue(ref reader));

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
