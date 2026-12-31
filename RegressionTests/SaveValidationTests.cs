using MainApplication.ViewModels;
using SchedulerCore.Infrastructure;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static void SaveValidationTests(string path, Func<string, object, bool, JsonNode> call)
    {
        using var sample = typeof(Program).Assembly.GetManifestResourceStream("trial.json")!;
        var document = JsonNode.Parse(sample)!;
        var node = document["projects"]![0]!["task-editor"]!["nodes"]![0]!;
        var details = node["details"]!;
        var entry = details["progress-history"]![0]!.AsObject();
        entry.Remove("source");
        details["start-date-time"] = "2024-03-04T09:00:00"; // Local scheduling remains valid.
        var edit = ProjectStore.EditPath(path);
        var gui = new SchedulerViewModel();

        foreach (var time in new[] { "2024-03-04T01:00:00Z", "2024-03-04T10:00:00.0000000+09:00" })
        {
            entry["verified-at"] = time;
            var json = document.ToJsonString();
            var task = ProjectStore.Read(json).Projects[0].TaskEditor.Nodes[0].Details;
            File.WriteAllText(path, json);
            File.WriteAllText(edit, json);
            var progress = task.ProgressHistory!.Single();
            Check(progress.Source == null && progress.VerifiedAt.UtcDateTime == new DateTime(2024, 3, 4, 1, 0, 0, DateTimeKind.Utc) &&
                task.StartDateTime?.Kind == DateTimeKind.Unspecified && gui.LoadFromFile(path, true) &&
                call("list_projects", new { }, false)["projects"]!.AsArray().Count == 2,
                "legacy record and local schedule " + time);
        }

        var valid = document.ToJsonString();
        var selected = gui.TeamProjects.Projects[0];
        void Reject(string label, Action<JsonNode, JsonObject> change)
        {
            var copy = document.DeepClone();
            var task = copy["projects"]![0]!["task-editor"]!["nodes"]![0]!;
            change(task, task["details"]!["progress-history"]![0]!.AsObject());
            var bad = copy.ToJsonString();
            try
            {
                ProjectStore.Read(bad);
                throw new InvalidOperationException("Unexpected acceptance: " + label);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                foreach (var badDraft in new[] { false, true })
                {
                    var formal = badDraft ? valid : bad;
                    var draft = badDraft ? bad : valid;
                    File.WriteAllText(path, formal);
                    File.WriteAllText(edit, draft);
                    string revision;
                    using (var files = new WorkspaceTransaction(path)) revision = files.Revision;
                    var read = call("list_projects", new { }, true);
                    var write = call("add_project", new { revision, projectId = "99999999-9999-9999-9999-999999999999", name = "new" }, true);
                    Check(read.ToString() == ex.Message && write.ToString() == ex.Message &&
                        !gui.LoadFromFile(path, true) && !gui.LoadFromFile(path, false) &&
                        gui.TeamProjects.Projects[0] == selected &&
                        File.ReadAllText(path) == formal && File.ReadAllText(edit) == draft,
                        $"reject {label} without mutation ({(badDraft ? "draft" : "formal")})");
                }
            }
        }
        Reject("unsupported node", (task, _) => task["type"] = "UnexpectedNode");
        Reject("missing offset", (_, record) => record["verified-at"] = "2024-03-04T01:00:00");
        Reject("invalid offset", (_, record) => record["verified-at"] = "2024-03-04T01:00:00+15:00");
        Reject("blank evidence", (_, record) => record["evidence"] = "　\t");
        Reject("blank remaining", (_, record) => record["remaining"] = " ");
        Reject("unknown property", (_, record) => record["extra"] = true);
        Reject("missing remaining", (_, record) => record.Remove("remaining"));
        Reject("null entry", (task, _) => task["details"]!["progress-history"]![0] = null);

        Reject("partial remaining", (_, record) =>
        {
            record["percent"] = 25;
            record["remaining"] = "";
        });

        entry["source"] = null;
        entry["percent"] = 100;
        entry["remaining"] = "";
        Check(ProjectStore.Read(document.ToJsonString()).Projects[0].TaskEditor.Nodes[0].Details
            .ProgressHistory!.Single().Source == null, "explicit null source and complete record");
        details["progress-history"] = null;
        Check(ProjectStore.Read(document.ToJsonString()).Projects[0].TaskEditor.Nodes[0].Details
            .ProgressHistory == null, "explicit null history");
        File.WriteAllText(path, valid);
        File.WriteAllText(edit, valid);
        var revision = call("list_projects", new { }, false)["revision"]!.ToString();
        object Record(string verifiedAt) => new
        {
            revision, projectId = "11111111-1111-1111-1111-111111111111",
            taskId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", entryId = "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee",
            percent = 100, evidence = "verified", remaining = "", verifiedAt
        };
        foreach (var time in new[] { "2024-03-05T10:00:00", "2024-03-05T10:00:00+15:00" })
        {
            call("record_progress", Record(time), true);
            Check(File.ReadAllText(path) == valid && File.ReadAllText(edit) == valid,
                "MCP rejects invalid verification timestamp " + time);
        }
        call("record_progress", Record("2024-03-05T10:00:00+09:00"), false);
        var history = ProjectStore.Read(File.ReadAllText(edit)).Projects[0].TaskEditor.Nodes[0].Details.ProgressHistory!;
        Check(history.Count == 2 && history[0].Source == null && history[1].Source == "MCP" &&
            history[1].VerifiedAt.Offset == TimeSpan.FromHours(9) && File.ReadAllText(path) == valid &&
            gui.LoadFromFile(path, true), "MCP explicit offset round trip preserves legacy origin");
    }
}
