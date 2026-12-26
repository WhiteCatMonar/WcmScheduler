using MainApplication.ViewModels;
using MainApplication.Views;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
    private static void PreviewTests(string folder)
    {
        static Guid Key(int n) => Guid.Parse($"{n:X8}-1111-2222-3333-444444444444");
        var project = Key(1);
        var first = Key(2);
        var second = Key(3);
        var member = Key(4);
        var root = new RootSaveDataModel();
        root.Members.Add(new() { MemberId = member, PrimaryName = "担当A" });
        ProjectChanges.AddProject(root, project, "比較");
        ProjectChanges.AddTask(root, project, first, "同名");
        ProjectChanges.AddTask(root, project, second, "同名");
        var port = 10;
        foreach (var node in root.Projects[0].TaskEditor.Nodes)
            foreach (var p in node.Ports) p.Id = Key(port++).ToString();
        static ProgressEntry Evidence(Guid id, string text, string? source = null) =>
            new(id, 40, text, DateTimeOffset.Parse("2024-01-03T12:00:00Z"), "再検証", source);
        ProjectProgress.Record(root, project, first, Evidence(Key(5), "以前"));
        var json = new JsonSerializerService().Serialize(root);
        RootSaveDataModel Copy() => ProjectStore.Read(json);
        var local = Copy();
        var remote = Copy();
        IReadOnlyList<WorkspaceChange> Compare() => WorkspaceComparison.Compare(root, local, remote);
        Check(Compare().Count == 0, "identical snapshots with legacy source have no delta");
        remote.Projects[0].TaskEditor.Nodes.Reverse();
        Check(Compare() is [{ Field: "nodes.order", Kind: ChangeKind.ExternalOnly }],
            "reordering identical names is an order-only change");
        remote = Copy();
        ProjectProgress.Record(local, project, first, Evidence(Key(6), "画面で確認", "GUI"));
        ProjectProgress.Record(remote, project, second, Evidence(Key(7), "外部で確認", "MCP"));
        var entries = Compare();
        Check(entries.Count == 2 && entries.All(x => x.Kind == ChangeKind.IndependentAppend) &&
            entries.Single(x => x.Id == Key(6)).Local.GetProperty("parent").GetGuid() == first &&
            entries.Single(x => x.Id == Key(7)).External.GetProperty("parent").GetGuid() == second,
            "independent evidence on same-named tasks stays attached to distinct IDs");
        WorkspaceFileDialogTests(folder);
        PreviewLayout(entries);
        LongPreviewSummary(entries);
        remote = Copy();
        ProjectProgress.Record(remote, project, first, Evidence(Key(6), "画面で確認", "GUI"));
        Check(Compare() is [{ Kind: ChangeKind.SameChange }], "identical append recognized once");
        remote = Copy();
        ProjectProgress.Record(remote, project, first, Evidence(Key(6), "異なる証拠", "GUI"));
        Check(Compare() is [{ Kind: ChangeKind.Conflict }], "entry ID with different content conflicts");
        remote = Copy();
        ProjectProgress.Record(remote, project, second, Evidence(Key(6), "画面で確認", "GUI"));
        Check(Compare() is [{ Kind: ChangeKind.Conflict }], "same entry ID on different tasks conflicts");
        remote = Copy();
        remote.Projects[0].TaskEditor.Nodes.RemoveAt(0);
        Check(Compare().Any(x => x.Id == first && x.Kind == ChangeKind.Conflict),
            "task deletion conflicts with nested progress append");
        Check(Compare().Single(x => x.Id == Key(6)).Kind == ChangeKind.Conflict,
            "append into deleted task is not marked independent");
        var old = new ExternalUpdatePreview(Compare(), true).Rows.Single(x => x.Field == "検証進捗" && x.Baseline.Contains("以前"));
        Check(old.Baseline.Contains("不明"), "preview never invents origin for legacy progress");
        remote = Copy();
        remote.Projects.Clear();
        Check(Compare().Any(x => x.Id == project && x.Kind == ChangeKind.Conflict),
            "project deletion conflicts with nested task edit");

        local = Copy();
        remote = Copy();
        remote.Projects[0].TaskEditor.Nodes.RemoveAt(1);
        ProjectChanges.UpdateTask(local, project, first, new(Predecessors: [second]));
        Check(Compare().Any(x => x.Id == second && x.Kind == ChangeKind.Conflict),
            "outgoing dependency change conflicts with deleted predecessor");

        local = Copy();
        remote = Copy();
        ProjectChanges.UpdateTask(local, project, first, new(Name: "画面", Estimate: new(60), Assignee: new(member)));
        ProjectChanges.UpdateTask(remote, project, first, new(Name: "外部", Estimate: new(60), Predecessors: [second]));
        remote.Projects[0].TaskEditor.Nodes[0].Details.Comment = "注記";
        remote.Members[0].PrimaryName = "担当B";
        var fields = Compare();
        ChangeKind Kind(string key) => fields.Single(x => x.Field == key).Kind;
        Check(Kind("task-name") == ChangeKind.Conflict && Kind("work-estimate-minutes") == ChangeKind.SameChange &&
            Kind("assignee-member-id") == ChangeKind.LocalOnly && Kind("predecessors") == ChangeKind.ExternalOnly,
            "task fields are classified independently");
        Check(Kind("comment") == ChangeKind.ExternalOnly && Kind("primary-name") == ChangeKind.ExternalOnly &&
            Kind("connections") == ChangeKind.ExternalOnly, "other fields and dependency metadata remain visible");
        Check(new JsonSerializerService().Serialize(root) == json, "comparison leaves baseline unchanged");
        OrderAndReferenceTests();
        PreviewDecisionTests(Path.Combine(folder, "preview.json"));
    }

    private static void WorkspaceFileDialogTests(string folder)
    {
        var directory = Path.GetFullPath(Path.Combine(folder, "dialog-current"));
        Directory.CreateDirectory(directory);
        var current = Path.Combine(directory, "schedule.json");
        var open = WorkspaceFileDialogs.Open(current);
        var save = WorkspaceFileDialogs.SaveAs(current);
        Check(open.InitialDirectory == directory && save.InitialDirectory == directory &&
              open.Filter == save.Filter && string.IsNullOrEmpty(save.FileName),
            "file dialogs start in current workspace without preselecting an overwrite");
        foreach (var path in new string?[] { null, "", "relative.json", Path.Combine(directory, "missing", "schedule.json") })
            Check(WorkspaceFileDialogs.Open(path).InitialDirectory == "" &&
                  WorkspaceFileDialogs.SaveAs(path).InitialDirectory == "",
                "file dialogs use system fallback for absent or invalid workspace");
    }

    private static void PreviewLayout(IReadOnlyList<WorkspaceChange> entries)
    {
        var model = new ExternalUpdatePreview(entries, true);
        var view = new ExternalUpdateView { DataContext = model };
        var size = new Size(560, 415);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        var grid = Descendants(view).OfType<DataGrid>().Single();
        Check(grid.IsReadOnly && grid.Items.Count == 2 && grid.SelectedIndex == 0 &&
            model.Impact.Contains("未保存") && model.Summary.Contains("独立した追記 2"),
            "offscreen preview opens with selected read-only row and impact");
        grid.SelectedIndex = 1;
        view.UpdateLayout();
        var values = Descendants(view).OfType<TextBox>().Where(t => t.IsReadOnly && t.Name is not ("ComparisonSummary" or "ImportSummaryText")).ToList();
        Check(values.Count == 3 && values.All(t => t.ActualWidth > 80 && t.ActualHeight > 30) &&
            values.Any(t => t.Text.Contains("外部で確認") && t.Text.Contains("MCP") && t.Text.Contains("再検証")),
            "narrow WPF selection shows three values and evidence");
        var impact = Descendants(view).OfType<TextBlock>().Single(t => t.Name == "ImpactText");
        Check(impact.Text.Contains("保留 → ファイル → 名前を付けて保存（別ファイル名）") &&
              impact.Text.Contains("自動保存を停止") && impact.Visibility == Visibility.Visible &&
              impact.ActualHeight > 0 &&
              impact.TranslatePoint(new Point(0, impact.ActualHeight), view).Y <= size.Height,
            "narrow preview shows the route to preserve both workspaces");
        var buttons = Descendants(view).OfType<Button>().Where(b => b.Content is string).ToList();
        Check(buttons.All(b => b.ActualWidth > 36 && b.ActualHeight > 15 &&
            b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), view).Y <= size.Height),
            "narrow preview keeps actions in bounds");
        var choices = new List<ExternalDecision>();
        model.Decided += choices.Add;
        foreach (var button in buttons) button.Command.Execute(null);
        Check(buttons.Single(b => b.IsDefault && b.IsCancel).Content.ToString() == "保留" &&
            choices.SequenceEqual([ExternalDecision.OverwriteDraft, ExternalDecision.AcceptExternal, ExternalDecision.Defer]), "preview commands request overwrite, accept or default defer");
    }

    private static void LongPreviewSummary(IReadOnlyList<WorkspaceChange> entries)
    {
        static Guid Id(int n) => Guid.Parse($"b0000000-1111-2222-3333-{n:D12}");
        var targets = Enumerable.Range(1, 20).Select(n => new ImportTarget(
            Id(1), "観測所", Id(n + 20), $"検査 {n:D2}",
            [new ProgressEntry(Id(n + 100), 25, "確認", DateTimeOffset.Parse("2024-01-01T00:00:00Z"), "再試験", "MCP")], 0)).ToArray();
        var plan = new ProgressImportPlan(new RootSaveDataModel(), targets, null);
        var preview = new ExternalUpdatePreview(entries, true, import: plan);
        var longError = string.Join(" ", Enumerable.Repeat("外部版の解析に失敗しました。", 30)) + " 最終エラー";
        var error = new ExternalUpdatePreview([], true, longError);
        foreach (var model in new[] { preview, error })
        {
            var view = new ExternalUpdateView { DataContext = model };
            var size = new Size(560, 475);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            var text = Descendants(view).OfType<TextBox>().SingleOrDefault(t =>
                t.Name == (model.CanImport ? "ImportSummaryText" : "ComparisonSummary"));
            var expected = model.CanImport ? model.ImportSummary : model.Summary;
            Check(text != null && text.IsReadOnly && text.IsTabStop && text.Focusable &&
                text.Text == expected && text.VerticalScrollBarVisibility == ScrollBarVisibility.Auto &&
                text.ExtentHeight > text.ViewportHeight && text.ViewportHeight > 0,
                model.CanImport ? "long import target list is keyboard-readable" : "long comparison error is keyboard-readable");
            text!.SelectAll();
            Check(text.SelectedText == expected, "preview summary supports copying all text");
            var buttons = Descendants(view).OfType<Button>().Where(b => b.Content is string).ToArray();
            Check(buttons.All(b => b.ActualWidth > 36 && b.ActualHeight > 15 &&
                b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), view).Y <= size.Height) &&
                buttons.Single(b => b.IsDefault && b.IsCancel).Content.ToString() == "保留",
                "long preview summaries preserve actions and safe default");
        }
    }

    private static void PreviewDecisionTests(string path)
    {
        var vm = new SchedulerViewModel();
        vm.TeamProjects.Projects.Single().ProjectName = "Formal";
        Check(vm.SaveAs(path), "preview race fixture");
        var edit = ProjectStore.EditPath(path);
        var formal = File.ReadAllText(path);
        string Version(string name) => formal.Replace("Formal", name);
        Func<ExternalUpdatePreview, bool?> decide = _ => true;
        vm.ConfirmExternalReload += preview => decide(preview) switch
        {
            true => ExternalDecision.AcceptExternal,
            false => ExternalDecision.OverwriteDraft,
            null => ExternalDecision.Defer
        };
        File.WriteAllText(edit, Version("Accepted"));
        Check(vm.CheckExternalChanges(), "accept first draft as baseline");
        vm.TeamProjects.Projects.Single().ProjectName = "Local";
        File.WriteAllText(edit, Version("Incoming"));
        ExternalUpdatePreview? observed = null;
        decide = preview => { observed = preview; return null; };
        Check(!vm.CheckExternalChanges() && observed!.Rows.Any(row => row.Baseline == "Accepted" &&
            row.Local == "Local" && row.External == "Incoming" && row.Classification == "競合") &&
            File.ReadAllText(edit) == Version("Incoming"), "defer compares against last accepted draft and writes nothing");
        foreach (var choice in new[] { true, false })
        {
            File.WriteAllText(edit, Version("Incoming"));
            var unlocked = false;
            decide = _ =>
            {
                unlocked = Task.Run(() =>
                {
                    using var transaction = new WorkspaceTransaction(path);
                    transaction.WriteDraft(Version("Newer"));
                    return true;
                }).GetAwaiter().GetResult();
                return choice;
            };
            Check(!vm.CheckExternalChanges() && unlocked && File.ReadAllText(edit) == Version("Newer") &&
                vm.TeamProjects.Projects.Single().ProjectName == "Local",
                "dialog outside lock rejects concurrent draft change on " + (choice ? "accept" : "overwrite"));
        }
        decide = _ => { vm.TeamProjects.Projects.Single().ProjectName = "Revised"; return false; };
        Check(!vm.CheckExternalChanges() && File.ReadAllText(edit) == Version("Newer"),
            "screen changed while deciding blocks stale overwrite");
        decide = _ => false;
        Check(vm.CheckExternalChanges(), "explicit overwrite synchronizes the current draft");
        vm.TeamProjects.Projects.Single().ProjectName = "Autosaved";
        vm.RefreshDirtyStateAndAutoSave();
        File.WriteAllText(edit, Version("After autosave"));
        decide = preview => { observed = preview; return null; };
        Check(!vm.CheckExternalChanges() && observed!.Rows.Any(row => row.Baseline == "Autosaved" &&
            row.Local == "Autosaved" && row.External == "After autosave" && row.Classification == "外部のみ"),
            "autosave advances preview baseline independently from formal save");
        var unknown = JsonNode.Parse(formal)!;
        unknown["future-field"] = 5;
        File.WriteAllText(edit, unknown.ToJsonString());
        decide = preview => { observed = preview; return true; };
        Check(!vm.CheckExternalChanges() && observed is { CanAcceptExternal: false } &&
            !observed.AcceptCommand.CanExecute(null) && observed.Summary.Contains("future-field") &&
            File.ReadAllText(edit) == unknown.ToJsonString() && File.ReadAllText(path) == formal,
            "unknown property reported and cannot be adopted");
        Check(observed!.Summary.StartsWith("比較不可"), "unknown property is not an empty diff");
        File.WriteAllText(edit, "{");
        observed = null;
        Check(!vm.CheckExternalChanges() && observed is { CanAcceptExternal: false } &&
            observed.Summary.StartsWith("比較不可") && File.ReadAllText(edit) == "{",
            "broken JSON explicitly unavailable and protected");
    }
}
