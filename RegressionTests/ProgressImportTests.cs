using MainApplication.ViewModels;
using MainApplication.Views;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

internal static partial class Program
{
    private static void ProgressImportTests(string path, Func<string, object, bool, JsonNode> call)
    {
        static Guid Id(int n) => Guid.Parse($"abc00000-1111-2222-3333-{n:D12}");
        var project = Id(1);
        var first = Id(2);
        var second = Id(3);
        var baseline = new RootSaveDataModel();
        ProjectChanges.AddProject(baseline, project, "共同作業");
        ProjectChanges.AddTask(baseline, project, first, "検査");
        ProjectChanges.AddTask(baseline, project, second, "検査");
        static ProgressEntry Entry(Guid id, string? source) =>
            new(id, 25, "測定完了", DateTimeOffset.Parse("2024-01-01T00:00:00Z"), "再試験", source);
        var old = Entry(Id(4), null);
        var gui = Entry(Id(5), "GUI");
        var mcp = Entry(Id(6), "MCP");
        ProjectProgress.Record(baseline, project, first, old);
        ProjectProgress.Record(baseline, project, first, Entry(Id(7), "GUI"));
        var codec = new JsonSerializerService();
        var original = codec.Serialize(baseline);
        RootSaveDataModel Copy() => ProjectStore.Read(original);
        static List<NodeDataModel> Nodes(RootSaveDataModel root) => root.Projects[0].TaskEditor.Nodes;
        static List<ProgressEntry> History(RootSaveDataModel root) => Nodes(root)[0].Details.ProgressHistory!;
        var local = Copy();
        local.Projects[0].ProjectName = "画面";
        ProjectProgress.Record(local, project, first, gui);
        var external = Copy();
        ProjectProgress.Record(external, project, first, mcp);
        ProjectProgress.Record(external, project, second, Entry(Id(8), null));
        var beforeLocal = codec.Serialize(local);
        var beforeDisk = codec.Serialize(external);
        var plan = ProgressImport.Plan(baseline, local, external);
        Check(plan.Candidate is { } result && result.Projects.Single().ProjectName == "画面" &&
            History(result).Select(e => e.Id).SequenceEqual([Id(4), Id(7), Id(5), Id(6)]) &&
            History(result)[0].Source == null && Nodes(result)[1].Details.ProgressHistory!.Single().Id == Id(8),
            "import preserves local edits, legacy source and both append sequences");
        History(plan.Candidate!).Clear();
        Check(codec.Serialize(local) == beforeLocal && codec.Serialize(external) == beforeDisk &&
            codec.Serialize(baseline) == original, "plan owns an isolated candidate");
        var replay = ProjectStore.Read(beforeDisk);
        var repeated = ProgressImport.Plan(baseline, replay, external);
        Check(repeated.Targets.Sum(t => t.Replayed) == 2 && codec.Serialize(repeated.Candidate!) == beforeDisk,
            "identical entry IDs replay once on original targets");

        // Fixed independent expectations, including partial replay and reversals.
        var one = Entry(Id(51), "MCP");
        var two = Entry(Id(52), "MCP");
        var three = Entry(Id(53), "GUI");
        var orderCases = new (ProgressEntry[] Screen, ProgressEntry[]? Expected)[]
        {
            ([], [one, two]),
            ([one], [one, two]),
            ([two], null),
            ([two, one], null),
            ([one, two], [one, two]),
            ([three, one], [three, one, two]),
            ([one, three, two], [one, three, two]),
            ([one, three], [one, three, two])
        };
        for (var i = 0; i < orderCases.Length; i++)
        {
            var (screenEntries, expected) = orderCases[i];
            var screen = Copy();
            var disk = Copy();
            foreach (var entry in screenEntries) ProjectProgress.Record(screen, project, first, entry);
            foreach (var entry in new[] { one, two }) ProjectProgress.Record(disk, project, first, entry);
            var leftBefore = codec.Serialize(screen);
            var rightBefore = codec.Serialize(disk);
            var orderPlan = ProgressImport.Plan(baseline, screen, disk);
            Check((expected == null
                ? orderPlan is { Candidate: null, Targets.Count: 0, Rejection.Length: > 0 }
                : orderPlan.Candidate != null && History(orderPlan.Candidate).SequenceEqual(
                    History(baseline).Concat(expected))) &&
                codec.Serialize(screen) == leftBefore && codec.Serialize(disk) == rightBefore &&
                codec.Serialize(baseline) == original, "append order fixture " + i);
        }

        void Reject(string label, Action<RootSaveDataModel> edit, bool onScreen = false)
        {
            var screen = ProjectStore.Read(beforeLocal);
            var disk = ProjectStore.Read(beforeDisk);
            edit(onScreen ? screen : disk);
            var left = codec.Serialize(screen);
            var right = codec.Serialize(disk);
            var rejected = ProgressImport.Plan(baseline, screen, disk);
            Check(rejected is { Candidate: null, Targets.Count: 0, Rejection.Length: > 0 } &&
                codec.Serialize(screen) == left && codec.Serialize(disk) == right &&
                codec.Serialize(baseline) == original, "import rejects " + label);
        }
        Reject("edited evidence", r => History(r)[0] = old with { Evidence = "別結果" });
        Reject("changed offset at same instant", r => History(r)[0] = old with
            { VerifiedAt = old.VerifiedAt.ToOffset(TimeSpan.FromHours(9)) });
        Reject("retroactive source", r => History(r)[0] = old with { Source = "MCP" });
        Reject("history deletion", r => History(r).RemoveAt(0));
        Reject("history reorder", r => History(r).Reverse(0, 2));
        Reject("external task addition", r => ProjectChanges.AddTask(r, project, Id(9), "検査"));
        Reject("task order change", r => Nodes(r).Reverse());
        Reject("other field", r => Nodes(r)[1].Details.Comment = "変更");
        Reject("invalid entry", r => History(r)[2] = mcp with { Percent = 101 });
        Reject("modified local prefix", r => History(r).RemoveAt(0), true);
        Reject("missing second target after staging first", r => Nodes(r).RemoveAt(1), true);
        Reject("local target moved to other project", r =>
        {
            ProjectChanges.AddProject(r, Id(10), "共同作業");
            r.Projects[1].TaskEditor.Nodes.Add(Nodes(r)[1]);
            Nodes(r).RemoveAt(1);
        }, true);
        Reject("same entry ID different target", r => Nodes(r)[1].Details.ProgressHistory = [mcp], true);
        Reject("entry ID collision with project", r => ProjectChanges.AddProject(r, mcp.Id, "同名"), true);
        Reject("different retry contents", r => History(r).Add(mcp with { Percent = 26 }), true);
        Reject("retry with missing source", r => History(r).Add(mcp with { Source = null }), true);

        File.WriteAllText(path, original);
        var editPath = ProjectStore.EditPath(path);
        File.WriteAllText(editPath, original);
        var vm = new SchedulerViewModel();
        Check(vm.LoadFromFile(path), "import GUI fixture");
        vm.SelectedTab = vm.Tabs[2];
        var overview = vm.Overview;
        overview.SelectedTask = overview.Tasks[0];
        overview.BeginEntryCommand.Execute(null);
        var input = overview.Editor!;
        input.Percent = "100";
        input.Evidence = "ローカル確認";
        input.ConfirmCommand.Execute(null);
        var previous = vm.TeamProjects.Projects.Single();
        previous.ProjectName = "画面の名前";
        overview.BeginEntryCommand.Execute(null);
        var pending = overview.Editor!;
        pending.Evidence = "入力保持";
        var revision = call("list_projects", new { }, false)["revision"]!.ToString();
        call("record_progress", new { revision, projectId = project, taskId = first, entryId = mcp.Id,
            percent = 25, verifiedAt = "2024-01-01T00:00:00Z", evidence = "測定完了", remaining = "再試験" }, false);
        var incoming = File.ReadAllText(editPath);
        Func<ExternalUpdatePreview, ExternalDecision> decide = _ => ExternalDecision.Defer;
        vm.ConfirmExternalReload += preview => decide(preview);
        bool Intact() => vm.TeamProjects.Projects.Single() == previous &&
            previous.DependencyEditor.UndoRedo.CanUndo && overview.Editor == pending &&
            pending.Evidence == "入力保持" && !pending.RequiresReview &&
            previous.DependencyEditor.Nodes.Nodes[0].Detail.ProgressHistory!.Count == 3;
        Check(!vm.CheckExternalChanges() && Intact() && File.ReadAllText(editPath) == incoming,
            "no automatic import or history reset on defer");
        decide = _ => { File.WriteAllText(editPath, incoming + " "); return ExternalDecision.ImportProgress; };
        Check(!vm.CheckExternalChanges() && Intact() && File.ReadAllText(editPath) == incoming + " ",
            "draft race prevents import");
        File.WriteAllText(editPath, incoming);
        decide = _ => { File.WriteAllText(path, original + " "); return ExternalDecision.ImportProgress; };
        Check(!vm.CheckExternalChanges() && Intact() && vm.RequiresConflictRecovery &&
            File.ReadAllText(editPath) == incoming, "formal race prevents import");
        File.WriteAllText(path, original);
        decide = _ => { previous.ProjectName = "表示中の変更"; return ExternalDecision.ImportProgress; };
        Check(!vm.CheckExternalChanges() && Intact() && File.ReadAllText(editPath) == incoming &&
            previous.ProjectName == "表示中の変更", "screen race prevents import");
        decide = _ => ExternalDecision.ImportProgress;
        using (File.Open(editPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!vm.CheckExternalChanges() && Intact() && File.ReadAllText(editPath) == incoming,
                "failed atomic replacement preserves screen and undo");
        ExternalUpdatePreview? blocked = null;
        decide = preview => { blocked = preview; return ExternalDecision.ImportProgress; };
        File.WriteAllText(editPath, incoming.Replace("共同作業", "別名"));
        Check(!vm.CheckExternalChanges() && blocked is { CanImport: false } && !blocked.ImportCommand.CanExecute(null)
            && Intact(), "non-history change blocks forced import");
        var unknown = JsonNode.Parse(incoming)!;
        unknown["unknown-field"] = true;
        File.WriteAllText(editPath, unknown.ToJsonString());
        Check(!vm.CheckExternalChanges() && blocked is { CanImport: false } &&
            File.ReadAllText(editPath) == unknown.ToJsonString() && Intact(), "unknown field blocks import");
        File.WriteAllText(editPath, "{");
        Check(!vm.CheckExternalChanges() && blocked is { CanImport: false, CanAcceptExternal: false } &&
            Intact() && File.ReadAllText(editPath) == "{", "invalid draft cannot be imported");
        File.WriteAllText(editPath, incoming);
        decide = SelectImport;
        vm.Save();
        var merged = ProjectStore.Read(File.ReadAllText(editPath));
        Check(File.ReadAllText(path) == original && merged.Projects[0].ProjectName == "表示中の変更" &&
            History(merged).Count == 4 && History(merged)[2].Evidence == "ローカル確認" && History(merged)[3] == mcp &&
            Nodes(merged)[1].Details.ProgressHistory == null, "import through save writes only merged draft");
        Check(vm.IsDirty && !vm.TeamProjects.Projects.Single().DependencyEditor.UndoRedo.CanUndo &&
            overview.Editor == pending && pending.RequiresReview && pending.Evidence == "入力保持" &&
            overview.Tasks[0].Item.History?.Length == 4, "import resets undo, retains input and refreshes overview");
        decide = _ => throw new Exception("stale import baseline");
        Check(vm.CheckExternalChanges(), "merged draft is synchronized baseline");
        var after = File.ReadAllText(editPath);
        vm.RefreshDirtyStateAndAutoSave();
        Check(File.ReadAllText(editPath) == after && File.ReadAllText(path) == original,
            "autosave after import preserves both revisions");
        pending.ReviewCommand.Execute(null);
        Check(!pending.RequiresReview && pending.Evidence == "入力保持", "input can reselect imported target");
        Check(call("list_tasks", new { projectId = project }, false)["project"]!["tasks"]![0]!["history"]!.AsArray().Count == 4,
            "MCP reads all four entries after GUI import");
    }

    private static ExternalDecision SelectImport(ExternalUpdatePreview preview)
    {
        var view = new ExternalUpdateView { DataContext = preview };
        var size = new Size(560, 475);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        var button = Descendants(view).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "ImportProgress");
        Check(button.Command.CanExecute(null) && button.ActualWidth > 120 && preview.ImportSummary.Contains("MCP 1件") &&
            preview.ImportSummary.Contains("表示中の変更") && preview.ImportSummary.Contains("検査") &&
            preview.ImportSummary.Contains("Undo/Redo"), "WPF explicit import shows source, target, count and history reset");
        var result = ExternalDecision.Defer;
        preview.Decided += choice => result = choice;
        button.Command.Execute(null);
        return result;
    }
}
