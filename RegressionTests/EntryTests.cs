using MainApplication.Mappers;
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
using System.Windows.Input;

internal static partial class Program
{
    // Uses the already initialized stdio client and the isolated WPF application.
    private static void EntryTests(string path, Func<string, object, bool, JsonNode> call)
    {
        var project = Guid.Parse("02eb79cf-0721-437b-a43c-82d6f6cc58c0");
        var first = Guid.Parse("c9425e7b-1057-422d-bc37-a1b201072b25");
        var second = Guid.Parse("8ecc7e0a-01f0-430f-b144-8edc2de93085");
        var legacy = Guid.NewGuid();
        var root = new RootSaveDataModel();
        ProjectChanges.AddProject(root, project, "共同検証");
        ProjectChanges.AddTask(root, project, first, "試験");
        ProjectChanges.AddTask(root, project, second, "試験");
        ProjectProgress.Record(root, project, first, new(legacy, 20, "旧記録",
            DateTimeOffset.Parse("2024-01-01T00:00:00Z"), "再検証"));
        var json = new JsonSerializerService().Serialize(root);
        var edit = ProjectStore.EditPath(path);
        File.WriteAllText(path, json);
        File.WriteAllText(edit, json);
        var vm = new SchedulerViewModel();
        vm.ConfirmExternalReload += _ => ExternalDecision.AcceptExternal;
        Check(!json.Contains("\"source\"") && vm.LoadFromFile(path), "read pre-source JSON");
        var missingEvidence = JsonNode.Parse(json)!;
        var legacyDetail = missingEvidence["projects"]![0]!["task-editor"]!["nodes"]![0]!["details"]!;
        legacyDetail["progress-history"]![0]!.AsObject().Remove("evidence");
        bool rejected = false;
        try { ProjectStore.Read(missingEvidence.ToJsonString()); }
        catch (System.Text.Json.JsonException) { rejected = true; }
        Check(rejected, "legacy source exemption does not relax required evidence");
        var overview = vm.Overview;
        vm.SelectedTab = vm.Tabs[2];
        var editor = vm.TeamProjects.Projects.Single().DependencyEditor;
        var nodes = editor.Nodes.Nodes;
        var copy = NodeMapper.ToDataModel(nodes[0]);
        var copiedNode = NodeMapper.ToViewModel(copy, new());
        copy.Details.ProgressHistory!.Clear();
        Check(nodes[0].Detail.ProgressHistory!.Count == 1 && copiedNode.Detail.ProgressHistory!.Count == 1,
            "both mapper directions isolate history");
        string Revision() => call("list_projects", new { }, false)["revision"]!.ToString();
        object Retry(string evidence) => new { projectId = project, taskId = first, entryId = legacy,
            percent = 20, evidence, remaining = "再検証", verifiedAt = "2024-01-01T00:00:00Z", revision = Revision() };
        Check(!(bool)call("record_progress", Retry("旧記録"), false)["changed"]!, "legacy retry is idempotent");
        call("record_progress", Retry("変更"), true);
        Check(File.ReadAllText(edit) == json && overview.Tasks[0].Item.Progress!.Source == null,
            "legacy retry preserves unknown origin and rejects changed evidence");

        var view = new ProgressOverviewView { DataContext = overview };
        void Layout()
        {
            var size = new Size(370, 440);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
        }
        void Invoke(string id)
        {
            var button = Descendants(view).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);
            if (!button.Command.CanExecute(null)) throw new Exception("Disabled: " + id);
            button.Command.Execute(null);
            Layout();
        }
        Layout();
        overview.SelectedTask = overview.Tasks.Single(t => Guid.Parse(t.Item.TaskId) == second);
        Invoke("BeginProgress");
        var draft = overview.Editor!;
        Check(draft.Target.Contains("試験") && draft.Target.Contains("8ecc7e0a") &&
            DateTimeOffset.TryParse(draft.VerifiedAt, out var initial) &&
            Math.Abs((DateTimeOffset.Now - initial).TotalSeconds) < 60, "draft pins selected task and defaults to now");
        var form = Descendants(view).OfType<ProgressEntryForm>().Single();
        Check(form.ActualWidth <= 370 && form.ActualWidth > 0 && form.InputBindings.OfType<KeyBinding>()
            .Any(b => b.Key == Key.Escape), "narrow form and keyboard cancel");
        void Input(string name, string text)
        {
            var box = (TextBox)form.FindName(name);
            box.SetCurrentValue(TextBox.TextProperty, text);
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        }
        Check(Descendants(form).OfType<TextBlock>().Any(t => t.Text.Contains("共同検証") && t.Text.Contains("試験")),
            "form names the selected project and task");
        Input("VerifiedAt", "");
        Invoke("ConfirmProgress");
        Check(new[] { draft.PercentError, draft.VerifiedAtError, draft.EvidenceError, draft.RemainingError }
            .All(error => !string.IsNullOrEmpty(error)), "empty draft has per-field errors");
        var issues = Descendants(form).OfType<TextBlock>().Select(t => t.Text).ToArray();
        Check(issues.Contains(draft.PercentError!) && issues.Contains(draft.EvidenceError!) &&
              issues.Contains(draft.RemainingError!) && issues.Contains(draft.VerifiedAtError!),
            "all field errors appear in the form");
        Input("Percent", "101");
        Input("Evidence", "試験 4 件");
        Input("Remaining", "修正");
        Input("VerifiedAt", "2099/01/01 10:00:00 +09:00");
        Invoke("ConfirmProgress");
        Check(overview.Editor == draft && draft.PercentError != null && draft.VerifiedAtError != null &&
            draft.Evidence == "試験 4 件" && nodes[1].Detail.ProgressHistory == null &&
            !editor.UndoRedo.CanUndo && File.ReadAllText(edit) == json, "invalid draft preserved without mutation");
        draft.CancelCommand.Execute(null);
        Layout();
        Check(overview.Editor == null && !vm.IsDirty && nodes[1].Detail.ProgressHistory == null, "cancel leaves state unchanged");

        Invoke("BeginProgress");
        form = Descendants(view).OfType<ProgressEntryForm>().Single();
        Input("Percent", "0");
        Input("Evidence", "試験 4 件");
        Input("Remaining", "修正");
        Input("VerifiedAt", "2024/02/01 13:00:00 +09:00");
        vm.SelectedTab = vm.Tabs[1];
        vm.SelectedTab = vm.Tabs[2];
        Check(overview.Editor is { Evidence: "試験 4 件", Percent: "0", Remaining: "修正" },
            "tab switch preserves pending progress");
        var staleRevision = Revision();
        Invoke("ConfirmProgress");
        var entry = nodes[1].Detail.ProgressHistory!.Single();
        Check(entry is { Percent: 0, Source: "GUI", Evidence: "試験 4 件", Remaining: "修正" } &&
            entry.VerifiedAt == DateTimeOffset.Parse("2024-02-01T04:00:00Z") &&
            nodes[0].Detail.ProgressHistory!.Single().Id == legacy && vm.IsDirty && overview.Editor == null,
            "GUI records zero on the right same-name task");
        overview.OpenTaskCommand.Execute(null);
        editor.UndoCommand.Execute(null);
        vm.RefreshDirtyState();
        Check(nodes[1].Detail.ProgressHistory == null && !vm.IsDirty, "undo restores absent history");
        editor.RedoCommand.Execute(null);
        vm.RefreshDirtyStateAndAutoSave();
        Check(nodes[1].Detail.ProgressHistory!.Single() == entry && File.ReadAllText(path) == json &&
            File.ReadAllText(edit).Contains("GUI"), "redo preserves identity and autosave writes only draft");

        object Remote(string revision, Guid entryId) => new { revision, projectId = project, taskId = second,
            entryId, percent = 100, verifiedAt = "2024-02-03T00:00:00Z", evidence = "全試験合格", remaining = "" };
        var remoteId = Guid.NewGuid();
        var spoof = new { revision = Revision(), projectId = project, taskId = second,
            entryId = remoteId, percent = 100, verifiedAt = "2024-02-03T00:00:00Z",
            evidence = "全試験合格", remaining = "", source = "GUI" };
        var draftBeforeSpoof = File.ReadAllText(edit);
        call("record_progress", spoof, true);
        Check(File.ReadAllText(edit) == draftBeforeSpoof, "MCP cannot supply a GUI source");
        call("record_progress", Remote(staleRevision, remoteId), true);
        Check(vm.Save() && vm.LoadFromFile(path), "GUI save and reload");
        var listed = call("list_tasks", new { projectId = project }, false)["project"]!["tasks"]!;
        Check(!listed[0]!["history"]![0]!.AsObject().ContainsKey("source"),
            "saving a GUI entry preserves legacy unknown source");
        var history = listed[1]!["history"]!;
        Check(history.AsArray().Count == 1 && history[0]!["source"]!.ToString() == "GUI" &&
            history[0]!["id"]!.ToString() == entry.Id.ToString(), "stdio sees GUI entry after save");
        vm.SelectedTab = vm.Tabs[2];
        overview.SelectedTask = overview.Tasks[1];
        overview.BeginEntryCommand.Execute(null);
        var pending = overview.Editor!;
        pending.Percent = "100";
        pending.Evidence = "入力中";
        call("record_progress", Remote(Revision(), remoteId), false);
        Check(vm.CheckExternalChanges() && overview.Tasks[1].Item.Progress is { Source: "MCP", Percent: 100 },
            "GUI accepts MCP entry");
        pending.ConfirmCommand.Execute(null);
        Check(pending.Error != null && pending.Evidence == "入力中" && overview.Tasks[1].Item.History!.Length == 2 &&
            !vm.TeamProjects.Projects.Single().DependencyEditor.UndoRedo.CanUndo,
            "draft cannot apply to replaced project with same IDs");
        pending.CancelCommand.Execute(null);
        overview.BeginEntryCommand.Execute(null);
        var complete = overview.Editor!;
        complete.VerifiedAt = "2024/02/04 00:00:00 +00:00";
        complete.Percent = "100";
        complete.Evidence = "追試合格";
        complete.ConfirmCommand.Execute(null);
        Check(overview.Tasks[1].Item.Progress is { Percent: 100, Remaining: "", Source: "GUI" } &&
              overview.Tasks[1].Item.History!.Length == 3, "GUI accepts 100 percent without remaining work");
        var current = vm.TeamProjects.Projects.Single().DependencyEditor;
        current.UndoCommand.Execute(null);
        Check(current.Nodes.Nodes[1].Detail.ProgressHistory!.Last().Id == remoteId,
            "undo leaves accepted MCP history intact");
        Check(!(bool)call("record_progress", Remote(Revision(), remoteId), false)["changed"]!, "new MCP retry is idempotent");
    }
}
