using System.Text.Json.Serialization;

namespace SchedulerCore.Models.SaveData;

/// <summary>An observed work event, not a verified achievement or a schedule change.</summary>
public sealed record WorkEventEntry(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("actor")] string Actor,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("occurred-at")] DateTimeOffset OccurredAt,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("remaining")] string Remaining,
    [property: JsonPropertyName("reference"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Reference,
    [property: JsonPropertyName("source")] string Source)
{
    public const string Mcp = "MCP";
    public const string Gui = "GUI";
}
