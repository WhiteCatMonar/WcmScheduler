using System.Text.Json.Serialization;

namespace SchedulerCore.Models.SaveData;

public sealed record ProgressEntry(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("percent")] int Percent,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("verified-at")] DateTimeOffset VerifiedAt,
    [property: JsonPropertyName("remaining")] string Remaining,
    [property: JsonPropertyName("source"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Source = null)
{
    public const string Gui = "GUI";
    public const string Mcp = "MCP";
}
