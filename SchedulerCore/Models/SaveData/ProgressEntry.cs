using System.Text.Json.Serialization;

namespace SchedulerCore.Models.SaveData;

public sealed record ProgressEntry(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("percent")] int Percent,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("verified-at")] DateTimeOffset VerifiedAt,
    [property: JsonPropertyName("remaining")] string Remaining);
