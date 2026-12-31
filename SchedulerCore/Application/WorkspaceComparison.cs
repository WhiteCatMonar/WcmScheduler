using SchedulerCore.Models.SaveData;
using System.Text.Json;

namespace SchedulerCore.Application;

public enum ChangeKind { Conflict, IndependentAppend, LocalOnly, ExternalOnly, SameChange, OrderReview }

public sealed record WorkspaceChange(Guid Id, string Target, string Field, ChangeKind Kind,
    JsonElement Baseline, JsonElement Local, JsonElement External, IReadOnlyList<Guid>? DeletedMembers = null);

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
                    _ when a == null && (item.Type is "progress-history" or "work-history") =>
                        before.ContainsKey(item.Parent) && (!screen.ContainsKey(item.Parent) || !disk.ContainsKey(item.Parent))
                            ? ChangeKind.Conflict : ChangeKind.IndependentAppend,
                    (true, _) => ChangeKind.LocalOnly,
                    _ => ChangeKind.ExternalOnly
                };
                rows.Add(new(id, item.Target, field, kind, original, left, right));
            }

            // Whole-object comparison detects deletion vs nested edits, including
            // changes to a child entry. Progress entries are indivisible evidence.
            if (a == null || b == null || c == null || (item.Type is "progress-history" or "work-history") ||
                a.Type != b.Type || a.Type != c.Type || a.Parent != b.Parent || a.Parent != c.Parent)
            {
                CompareValue(item.Type, a?.Whole ?? default, b?.Whole ?? default, c?.Whole ?? default);
                continue;
            }

            foreach (var field in a.Fields.Keys.Union(b.Fields.Keys).Union(c.Fields.Keys))
                CompareValue(field, a.Fields.GetValueOrDefault(field), b.Fields.GetValueOrDefault(field),
                    c.Fields.GetValueOrDefault(field));

            foreach (var (key, ids) in a.Order)
            {
                var left = b.Order[key];
                var right = c.Order[key];
                var kind = CompareOrder(ids, left, right, key is "progress-history" or "work-history");
                if (kind == null) continue;
                rows.Add(new(id, item.Target, key + ".order", kind.Value,
                    JsonSerializer.SerializeToElement(ids), JsonSerializer.SerializeToElement(left),
                    JsonSerializer.SerializeToElement(right)));
            }
        }

        MemberReferenceConflicts.Mark(rows, baseline, local, external);
        return rows.AsReadOnly();
    }

    private static ChangeKind? CompareOrder(Guid[] original, Guid[] left, Guid[] right, bool history)
    {
        var localChanged = !original.SequenceEqual(left);
        var externalChanged = !original.SequenceEqual(right);
        if (!localChanged && !externalChanged) return null;

        if (left.SequenceEqual(right))
            return history && left.AsSpan().StartsWith(original) ? null : ChangeKind.SameChange;

        // A shared new ID at two different positions is an incompatible placement.
        var old = original.ToHashSet();
        var positions = left.Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index);
        for (var i = 0; i < right.Length; i++)
            if (!old.Contains(right[i]) && positions.TryGetValue(right[i], out var index) && i != index)
                return ChangeKind.Conflict;

        // Entry rows already describe plain history appends. Other collections
        // retain their entire order, including IDs deleted by the opposite side.
        if (history && left.AsSpan().StartsWith(original) && right.AsSpan().StartsWith(original))
            return null;
        if (!externalChanged) return ChangeKind.LocalOnly;
        if (!localChanged) return ChangeKind.ExternalOnly;
        return positions.Keys.ToHashSet().SetEquals(right) ? ChangeKind.Conflict : ChangeKind.OrderReview;
    }

    private static bool Equal(JsonElement x, JsonElement y) =>
        x.ValueKind == JsonValueKind.Undefined || y.ValueKind == JsonValueKind.Undefined
            ? x.ValueKind == y.ValueKind : JsonElement.DeepEquals(x, y);
}
