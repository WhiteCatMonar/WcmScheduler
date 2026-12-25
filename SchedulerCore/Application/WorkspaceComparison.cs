using SchedulerCore.Models.SaveData;
using System.Text.Json;

namespace SchedulerCore.Application;

public enum ChangeKind { Conflict, IndependentAppend, LocalOnly, ExternalOnly, SameChange }

public sealed record WorkspaceChange(Guid Id, string Target, string Field, ChangeKind Kind,
    JsonElement Baseline, JsonElement Local, JsonElement External);

// Missing objects use JsonValueKind.Undefined, distinct from an explicit JSON null.
// No merge plan is implied by a non-conflicting row.
public static class WorkspaceComparison
{
    public static IReadOnlyList<WorkspaceChange> Compare(
        RootSaveDataModel baseline, RootSaveDataModel local, RootSaveDataModel external)
    {
        var before = ComparisonIndex.Build(baseline);
        var screen = ComparisonIndex.Build(local);
        var disk = ComparisonIndex.Build(external);
        var rows = new List<WorkspaceChange>();
        foreach (var id in before.Keys.Union(screen.Keys).Union(disk.Keys))
        {
            var a = before.GetValueOrDefault(id);
            var b = screen.GetValueOrDefault(id);
            var c = disk.GetValueOrDefault(id);
            var item = c ?? b ?? a!;
            void CompareValue(string field, JsonElement original, JsonElement left, JsonElement right)
            {
                var onScreen = !Equal(original, left);
                var onDisk = !Equal(original, right);
                if (!onScreen && !onDisk) return;
                var kind = (onScreen, onDisk) switch
                {
                    (true, true) => Equal(left, right) ? ChangeKind.SameChange : ChangeKind.Conflict,
                    _ when a == null && item.Type == "progress-history" =>
                        before.ContainsKey(item.Parent) && (!screen.ContainsKey(item.Parent) || !disk.ContainsKey(item.Parent))
                            ? ChangeKind.Conflict : ChangeKind.IndependentAppend,
                    (true, _) => ChangeKind.LocalOnly,
                    _ => ChangeKind.ExternalOnly
                };
                rows.Add(new(id, item.Target, field, kind, original, left, right));
            }

            // Whole-object comparison detects deletion vs nested edits, including
            // changes to a child entry. Progress entries are indivisible evidence.
            if (a == null || b == null || c == null || item.Type == "progress-history" ||
                a.Type != b.Type || a.Type != c.Type || a.Parent != b.Parent || a.Parent != c.Parent)
            {
                CompareValue(item.Type, a?.Whole ?? default, b?.Whole ?? default, c?.Whole ?? default);
                continue;
            }

            foreach (var field in a.Fields.Keys.Union(b.Fields.Keys).Union(c.Fields.Keys))
                CompareValue(field, a.Fields.GetValueOrDefault(field), b.Fields.GetValueOrDefault(field),
                    c.Fields.GetValueOrDefault(field));

            // Exclude simple insertions/deletions from relative ordering comparisons.
            foreach (var (key, ids) in a.Order)
            {
                var left = b.Order[key];
                var right = c.Order[key];
                if (ids.SequenceEqual(left) && ids.SequenceEqual(right)) continue;
                var common = ids.Intersect(left).Intersect(right).ToHashSet();
                // Both sides may add the very same IDs but place them differently.
                var shared = left.Intersect(right).ToHashSet();
                if (shared.Count != common.Count && !left.Where(shared.Contains).SequenceEqual(right.Where(shared.Contains)))
                    common = shared;
                JsonElement Relative(Guid[] values) => JsonSerializer.SerializeToElement(values.Where(common.Contains));
                CompareValue(key + ".order", Relative(ids), Relative(left), Relative(right));
            }
        }
        return rows.AsReadOnly();
    }

    private static bool Equal(JsonElement x, JsonElement y) =>
        x.ValueKind == JsonValueKind.Undefined || y.ValueKind == JsonValueKind.Undefined
            ? x.ValueKind == y.ValueKind : JsonElement.DeepEquals(x, y);
}
