using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using MainApplication.ViewModels;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using MainApplication.Views.ProjectEditor.Sidebar;

internal static partial class Program
{
    private static void WorkEventTests(string path, Func<string, object, bool, JsonNode> call)
    {
        Guid Id(int n) => Guid.Parse($"e1000000-1111-2222-3333-{n:D12}");
        var project = Id(1);
        var task = Id(2);
        var other = Id(3);
        var root = new RootSaveDataModel();
        ProjectChanges.AddProject(root, project, "架空のWorkEvent案件");
        ProjectChanges.AddTask(root, project, task, "構成作業");
        ProjectChanges.AddTask(root, project, other, "比較対象");
        var formal = JsonSerializer.Serialize(root);
        var edit = ProjectStore.EditPath(path);
        File.WriteAllText(path, formal);
        File.WriteAllText(edit, formal);
        Check(ProjectStore.Read(formal).Projects[0].TaskEditor.Nodes[0].Details.WorkHistory == null &&
            !formal.Contains("work-history"), "legacy workspace omits work history");
        string Rev() => call("list_projects", new { }, false)["revision"]!.ToString();
        var revision = Rev();
        Dictionary<string, object?> Args(Guid entryId, string state = "Started") => new()
        {
            ["revision"] = Rev(), ["projectId"] = project, ["taskId"] = task, ["entryId"] = entryId,
            ["actor"] = "Codex", ["state"] = state, ["occurredAt"] = "2024-03-05T10:00:00+09:00",
            ["evidence"] = "thread opened", ["remaining"] = "RTL verification", ["reference"] = "local thread alpha"
        };
        var args = Args(Id(4));
        Check((bool)call("record_work_event", args, false)["changed"]!, "MCP first work event");
        var after = File.ReadAllText(edit);
        args["revision"] = Rev();
        Check(!(bool)call("record_work_event", args, false)["changed"]! && after == File.ReadAllText(edit),
            "MCP work event ID replay leaves revision");
        args["revision"] = revision;
        Check(call("record_work_event", args, true).ToString().Contains("Stale"), "MCP work event stale revision");
        args["revision"] = Rev();
        foreach (var (key, value) in new (string, object?)[]{("actor","   "),("state","Done"),
            ("evidence"," "),("remaining",""),("occurredAt","2024-03-05T10:00:00"),
            ("occurredAt","2024-03-05T10:00:00+15:00"),("occurredAt","2099-01-01T00:00:00Z"),
            ("reference"," "),("source","GUI"),("percent",0),("entryId",Guid.Empty),
            ("taskId",other),("entryId",project)})
        {
            var bad = Args(key == "entryId" || key == "taskId" ? Id(4) : Id(5));
            bad[key] = value;
            call("record_work_event", bad, true);
            Check(File.ReadAllText(edit) == after, "MCP rejects work event " + key + " " + value);
        }
        foreach (var (key, value) in new (string, object?)[]{("actor","Gemma"),("evidence","different"),
            ("occurredAt","2024-03-05T01:00:00Z"),("state","Updated"),("reference",null)})
        {
            var bad = Args(Id(4)); bad[key] = value;
            call("record_work_event", bad, true);
            Check(File.ReadAllText(edit) == after, "MCP work event conflict " + key);
        }
        call("record_progress", new { revision = Rev(), projectId = project, taskId = other,
            entryId = Id(4), percent = 100, evidence = "colliding progress", verifiedAt = "2024-03-05T00:00:00Z", remaining = ""}, true);
        Check(File.ReadAllText(edit) == after, "work event IDs share workspace namespace");
        var completed = Args(Id(5), "Completed");
        completed["occurredAt"] = "2024-03-05T10:01:00+09:00";
        completed["remaining"] = "";
        completed.Remove("reference");
        call("record_work_event", completed, false);
        var rows = call("list_tasks", new { projectId = project }, false)["project"]!["tasks"]!;
        Check(rows[0]!["progress"] == null && rows[0]!["history"] == null &&
            rows[0]!["status"]!.ToString() == "Ready" && rows[0]!["workEvent"]!["state"]!.ToString() == "Completed" &&
            rows[0]!["workHistory"]!.AsArray().Count == 2 && rows[1]!["workHistory"] == null,
            "MCP complete observation is not verified or scheduled done");
        var matches = call("search_tasks", new { projectId = project, query = "Codex", verification = "Unrecorded" }, false);
        Check((int)matches["total"]! == 1 && matches["tasks"]![0]!["workEvent"]!["state"]!.ToString() == "Completed",
            "search work observations without fabricating verification");
        var data = ProjectStore.Read(File.ReadAllText(edit));
        var history = data.Projects[0].TaskEditor.Nodes[0].Details.WorkHistory!;
        Check(history[0].OccurredAt.Offset == TimeSpan.FromHours(9) && history[0].Source == "MCP" &&
            history[1].Reference == null && File.ReadAllText(path) == formal, "event offset, origin, optional reference and draft only");

        // Reject invalid persisted records independently of MCP parameter checks.
        var validDraft = File.ReadAllText(edit);
        foreach (var (label, corrupt) in new (string, Action<JsonObject>)[]
        {
            ("missing actor", entry => entry.Remove("actor")),
            ("unknown property", entry => entry["extra"] = 1),
            ("percent", entry => entry["percent"] = 0),
            ("invalid state", entry => entry["state"] = "Done"),
            ("null source", entry => entry["source"] = null),
            ("bad offset", entry => entry["occurred-at"] = "2024-03-05T10:00:00"),
            ("future", entry => entry["occurred-at"] = "2099-01-01T00:00:00Z"),
            ("blank reference", entry => entry["reference"] = "  "),
            ("duplicate ID", entry => entry["id"] = Id(5).ToString())
        })
        {
            var document = JsonNode.Parse(validDraft)!;
            var entry = document["projects"]![0]!["task-editor"]!["nodes"]![0]!["details"]!["work-history"]![0]!.AsObject();
            corrupt(entry);
            var invalid = document.ToJsonString();
            bool rejected = false;
            try { ProjectStore.Read(invalid); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { rejected = true; }
            Check(rejected, "stored work event rejects " + label);
        }
        // Appending an older observation or a same-instant observation retains
        // insertion order but neither replaces the most recent observation.
        var older = Args(Id(9), "Failed");
        older["occurredAt"] = "2024-03-05T09:00:00+09:00";
        call("record_work_event", older, false);
        var tied = Args(Id(10), "Waiting");
        tied["occurredAt"] = "2024-03-05T01:01:00Z";
        call("record_work_event", tied, false);
        var ordered = call("list_tasks", new { projectId = project }, false)["project"]!["tasks"]![0]!;
        Check(ordered["workHistory"]!.AsArray().Select(e => e!["id"]!.ToString()).SequenceEqual(
            new[] { Id(4), Id(5), Id(9), Id(10) }.Select(g => g.ToString())) &&
            ordered["workEvent"]!["id"]!.ToString() == Id(5).ToString(),
            "work history append order, latest by occurrence and stable ties");

        // Use fixed IDs and expected sequences independently of the merge implementation.
        var baseline = ProjectStore.Read(formal);
        var first = history[0];
        ProjectWorkEvents.Record(baseline, project, task, first);
        string Before() => JsonSerializer.Serialize(baseline);
        RootSaveDataModel Copy() => ProjectStore.Read(Before());
        List<WorkEventEntry> Work(RootSaveDataModel r) => r.Projects[0].TaskEditor.Nodes[0].Details.WorkHistory!;
        var noHistory = ProjectStore.Read(formal);
        var firstExternal = ProjectStore.Read(formal);
        ProjectWorkEvents.Record(firstExternal, project, task, first);
        Check(WorkspaceComparison.Compare(noHistory, noHistory, firstExternal).Single() is
            { Kind: ChangeKind.IndependentAppend, Field: "work-history" }, "legacy baseline recognizes first event as append");
        Check(ProgressImport.Plan(noHistory, noHistory, firstExternal).Candidate?.Projects[0].TaskEditor.Nodes[0]
            .Details.WorkHistory?.Single().Id == first.Id, "legacy baseline imports first work event");
        var left = Copy();
        left.Projects[0].TaskEditor.Nodes[0].Details.TaskName = "人間側の編集中名称";
        var localEvent = first with { Id = Id(6), Actor = "人間", State = "Waiting" };
        ProjectWorkEvents.Record(left, project, task, localEvent);
        var right = Copy();
        var diskEvent = history[1];
        ProjectWorkEvents.Record(right, project, task, diskEvent);
        ProjectProgress.Record(right, project, task, new(Id(7), 25, "独立した検証", first.OccurredAt, "残件", "MCP"));
        var comparison = WorkspaceComparison.Compare(baseline, left, right);
        Check(comparison.Count(c => c.Field == "work-history" && c.Kind == ChangeKind.IndependentAppend) == 2 &&
            comparison.Any(c => c.Field == "progress-history" && c.Kind == ChangeKind.IndependentAppend),
            "work observations are independent append rows");
        var result = ProgressImport.Plan(baseline, left, right);
        Check(result.Candidate != null &&
            Work(result.Candidate).Select(x => x.Id).SequenceEqual([Id(4), Id(6), Id(5)]) &&
            result.Candidate.Projects[0].TaskEditor.Nodes[0].Details.TaskName == "人間側の編集中名称" &&
            result.Candidate.Projects[0].TaskEditor.Nodes[0].Details.ProgressHistory!.Single().Id == Id(7) &&
            result.Targets.Single().AddedWork!.Count == 1 && result.Targets.Single().Added.Count == 1,
            "mixed work and verification import preserves independently edited name and histories");
        var replay = ProgressImport.Plan(baseline, result.Candidate!, right);
        Check(replay.Candidate != null && replay.Targets.Single().ReplayedWork == 1 &&
            replay.Targets.Single().Replayed == 1 && Work(replay.Candidate).Count == 3, "mixed import replay once");

        void Reject(string label, Action<RootSaveDataModel> change, bool local = false)
        {
            var a = ProjectStore.Read(JsonSerializer.Serialize(left));
            var b = ProjectStore.Read(JsonSerializer.Serialize(right));
            change(local ? a : b);
            var aText = JsonSerializer.Serialize(a);
            var bText = JsonSerializer.Serialize(b);
            var plan = ProgressImport.Plan(baseline, a, b);
            Check(plan.Candidate == null && plan.Targets.Count == 0 && !string.IsNullOrEmpty(plan.Rejection) &&
                JsonSerializer.Serialize(a) == aText && JsonSerializer.Serialize(b) == bText, "work import rejects " + label);
        }
        Reject("changed original", r => Work(r)[0] = first with { Evidence = "modified" });
        Reject("changed offset", r => Work(r)[0] = first with { OccurredAt = first.OccurredAt.ToOffset(TimeSpan.Zero) });
        Reject("deleted original", r => Work(r).RemoveAt(0));
        Reject("reordered prefix", r => Work(r).Reverse());
        Reject("external unrelated edit", r => r.Projects[0].TaskEditor.Nodes[0].Details.Comment = "edited");
        Reject("local prefix edit", r => Work(r)[0] = first with { Actor = "changed" }, true);
        Reject("different retry", r => Work(r).Add(diskEvent with { Actor = "other" }), true);
        Reject("missing target", r => r.Projects[0].TaskEditor.Nodes.RemoveAt(0), true);
        Reject("cross-task collision", r => r.Projects[0].TaskEditor.Nodes[1].Details.WorkHistory = [diskEvent], true);
        Reject("cross-history collision", r => ProjectProgress.Record(r, project, other,
            new(diskEvent.Id, 100, "not the same event", first.OccurredAt, "", "MCP")), true);
        var right2 = Copy();
        ProjectWorkEvents.Record(right2, project, task, diskEvent);
        var last = diskEvent with { Id = Id(8), State = "Resumed", Remaining = "new run" };
        ProjectWorkEvents.Record(right2, project, task, last);
        var local2 = Copy();
        ProjectWorkEvents.Record(local2, project, task, last);
        Check(ProgressImport.Plan(baseline, local2, right2).Candidate == null, "work event replay rejects reversed suffix");
        var guiPath = Path.Combine(Path.GetDirectoryName(path)!, "workEventFixture.json");
        var baselineText = Before();
        File.WriteAllText(guiPath, baselineText);
        File.WriteAllText(ProjectStore.EditPath(guiPath), baselineText);
        var gui = new SchedulerViewModel();
        Check(gui.LoadFromFile(guiPath), "GUI loads work event");
        gui.TeamProjects.Projects[0].DependencyEditor.Nodes.Nodes[0].Detail.TaskName = "GUI edit";
        File.WriteAllText(ProjectStore.EditPath(guiPath), JsonSerializer.Serialize(right));
        gui.ConfirmExternalReload += p => p.CanImport ? ExternalDecision.ImportProgress : ExternalDecision.Defer;
        gui.CheckExternalChanges();
        var detail = gui.TeamProjects.Projects[0].DependencyEditor.Nodes.Nodes[0].Detail;
        Check(detail.TaskName == "GUI edit" && detail.WorkNewestFirst.Select(e => e.Id).SequenceEqual([Id(5), Id(4)]) &&
            detail.ProgressHistory!.Single().Id == Id(7) && File.ReadAllText(guiPath) == baselineText,
            "GUI imports mixed work and verification histories, preserving local edits and formal file");
        var control = new TaskDetailControl { DataContext = gui.TeamProjects.Projects[0].DependencyEditor.Nodes.Nodes[0] };
        control.Measure(new Size(390, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));
        control.UpdateLayout();
        var workExpander = Descendants(control).OfType<Expander>().Single(e =>
            AutomationProperties.GetAutomationId(e) == "TaskWorkHistory");
        Check(!workExpander.IsExpanded, "WPF work history is separate, collapsed initially");
        workExpander.IsExpanded = true;
        control.Measure(new Size(390, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));
        control.UpdateLayout();
        var texts = Descendants(control).OfType<TextBlock>()
            .Select(t => new TextRange(t.ContentStart, t.ContentEnd).Text).ToList();
        Check(texts.Any(t => t.Contains("25%")) && texts.Any(t => t.Contains("独立した検証")) &&
            texts.Any(t => t.Contains("作業者（申告）") && t.Contains("Codex")) &&
            texts.Any(t => t.Contains("Completed")) && texts.Any(t => t.Contains("Started")) &&
            texts.Any(t => t.Contains("thread opened")) &&
            texts.Any(t => t.Contains("local thread alpha")), "WPF preserves verified evidence and separately renders observed work");
        Check(gui.Save() && ProjectStore.Read(File.ReadAllText(guiPath)).Projects[0].TaskEditor.Nodes[0].Details.WorkHistory!.Count == 2,
            "GUI persists work history after explicit save");
    }
}
