using MainApplication.ViewModels;
using MainApplication.Views;
using SchedulerCore.Application;
using SchedulerCore.Domain;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
    private static void TaskSearchTests(string path, Func<string, object, bool, JsonNode> call)
    {
        static Guid Id(int key) => Guid.Parse($"12345678-aaaa-bbbb-cccc-{key:D12}");
        static Guid TaskId(int i) => Id(1000 + i);
        var data = new RootSaveDataModel();
        var time = DateTimeOffset.Parse("2024-01-01T10:00:00Z");
        for (int p = 0; p < 4; p++)
        {
            ProjectChanges.AddProject(data, Id(p + 1), p == 3 ? "工場" : "同名");
            var nodes = data.Projects[p].TaskEditor.Nodes;
            for (int n = 0; n < 250; n++)
            {
                int i = p * 250 + n;
                var task = ProjectChanges.CreateTask(TaskId(i), $"試験 {n:D3}", n);
                nodes.Add(task);
                var detail = task.Details;
                if (i % 4 == 1) detail.EndDateTime = new DateTime(2020, 1, 1);
                if (i % 4 == 2) detail.StartDateTime = new DateTime(2020, 1, 1);
                if (i % 4 == 3)
                    detail.SuspensionPeriods.Add(new() { StartDateTime = new DateTime(2020, 1, 1),
                        EndDateTime = new DateTime(2099, 1, 1) });
                if (i % 4 == 1) continue;
                detail.ProgressHistory =
                [
                    new(Id(3000 + i), i % 4 == 0 ? 100 : i % 4 == 2 ? 0 : 55,
                        $"BUILD-{i:D4}", time, i % 4 == 0 ? "" : $"修正-{i:D4}", "MCP"),
                    new(Id(5000 + i), 20, "旧根拠", time.AddDays(-1), "旧残件")
                ];
            }
        }
        var json = new JsonSerializerService().Serialize(data);
        var edit = ProjectStore.EditPath(path);
        File.WriteAllText(path, json);
        File.WriteAllText(edit, json);
        var gui = new SchedulerViewModel();
        Check(gui.LoadFromFile(path), "search fixture loads 1000 tasks");
        gui.SelectedTab = gui.Tabs[2];
        var vm = gui.Overview;
        Check(vm.Tasks.Count == 250 && !vm.AllProjects, "initial scope is selected project");
        var timer = Stopwatch.StartNew();
        vm.AllProjects = true;
        for (var i = 0; i < 100; i++) vm.Query = $"build-{i:D4}";
        vm.ClearCommand.Execute(null);
        timer.Stop();
        Console.WriteLine($"SEARCH 1000 tasks, 100 filters + reset: {timer.ElapsedMilliseconds} ms");
        Check(vm.Tasks.Count == 1000 && vm.Tasks.Select(t => t.Item.TaskId).SequenceEqual(
            Enumerable.Range(0, 1000).Select(i => TaskId(i).ToString())), "cross-project saved order");
        JsonNode Read(object fields) => call("search_tasks", fields, false);
        static string[] Ids(JsonNode result) => result["tasks"]!.AsArray().Select(t => t!["taskId"]!.ToString()).ToArray();
        var first = Read(new { pageSize = 100 });
        var revision = first["revision"]!.ToString();
        var asOf = first["asOf"]!.ToString();
        Check((int)first["total"]! == 1000 && (int)first["nextPage"]! == 2 && Ids(first).Length == 100,
            "MCP search totals and upper bound");
        var seen = new List<string>(Ids(first));
        for (int page = 2; page <= 10; page++)
        {
            var result = Read(new { pageSize = 100, page, revision, asOf });
            seen.AddRange(Ids(result));
            if ((int)result["page"]! != page || result["revision"]!.ToString() != revision ||
                (page == 10) != (result["nextPage"] == null)) throw new Exception("invalid page metadata");
        }
        Check(seen.SequenceEqual(vm.Tasks.Select(t => t.Item.TaskId)), "all ten pages match GUI without omissions");
        foreach (var (state, verification, residue) in new[]
        {
            (TaskState.Ready, VerificationFilter.Verified, 0),
            (TaskState.Done, VerificationFilter.Unrecorded, 1),
            (TaskState.InProgress, VerificationFilter.Partial, 2),
            (TaskState.Pending, VerificationFilter.Partial, 3)
        })
        {
            vm.Schedule = vm.Schedules.Single(c => c.Value == state);
            vm.Verification = vm.Verifications.Single(c => c.Value == verification);
            var result = Read(new { status = state.ToString(), verification = verification.ToString() });
            var expected = Enumerable.Range(0, 250).Select(n => TaskId(n * 4 + residue).ToString()).ToArray();
            Check(vm.Tasks.Select(t => t.Item.TaskId).SequenceEqual(expected) &&
                (int)result["total"]! == 250 && Ids(result).SequenceEqual(expected.Take(50)), "schedule vs verification " + state);
        }
        vm.ClearCommand.Execute(null);
        foreach (var (query, expected) in new[] { ("工場", 250), ("試験 002", 4), ("build-0502", 1),
            ("修正-0502", 1), ("旧根拠", 0), ("旧残件", 0), (TaskId(502).ToString(), 1), (Id(3).ToString(), 250) })
        {
            vm.Query = query;
            var result = Read(new { query });
            Check(vm.Tasks.Count == expected && (int)result["total"]! == expected &&
                Ids(result).SequenceEqual(vm.Tasks.Take(50).Select(t => t.Item.TaskId)), "latest search " + query);
        }
        vm.Query = "試験 002";
        vm.SelectedTask = vm.Tasks[2];
        vm.Query = "build-0002";
        vm.BeginEntryCommand.Execute(null);
        Check(vm.Tasks.Count == 1 && vm.SelectedTask == null && vm.Editor == null &&
            !vm.OpenTaskCommand.CanExecute(null) && !vm.BeginEntryCommand.CanExecute(null),
            "a single different match never becomes a recording target");
        vm.Query = "no match";
        Check(vm.Tasks.Count == 0 && vm.SelectionLabel.Contains("ありません"), "zero results message");
        vm.ClearCommand.Execute(null);
        vm.Refresh();
        Check(vm.SelectedTask?.Item.TaskId == TaskId(502).ToString() && vm.SelectedTask.ProjectId == Id(3) &&
            vm.SelectedProject?.ProjectId == Id(1), "restore original result by project/task IDs independently of project list");
        vm.OpenTaskCommand.Execute(null);
        Check(gui.TeamProjects.SelectedProject?.ProjectId == Id(3) &&
            gui.TeamProjects.SelectedProject.DependencyEditor.Nodes.SelectedNode?.NodeGuid == TaskId(502),
            "cross-project result opens exact detail");
        gui.SelectedTab = gui.Tabs[2];
        vm.BeginEntryCommand.Execute(null);
        Check(vm.Editor!.Target.Contains(TaskId(502).ToString()), "cross-project result opens correct progress editor");
        vm.Editor.CancelCommand.Execute(null);
        vm.AllProjects = false;
        Check(vm.Tasks.Count == 250 && vm.SelectedTask == null &&
            Ids(Read(new { projectId = Id(1) })).SequenceEqual(vm.Tasks.Take(50).Select(t => t.Item.TaskId)),
            "selected scope hides foreign task and agrees with MCP");

        var view = new ProgressOverviewView { DataContext = vm };
        var size = new Size(510, 550);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        var box = (TextBox)view.FindName("Search");
        var label = Descendants(view).OfType<Label>().Single(l => l.Target == box);
        Check(box.IsTabStop && label.Content.ToString()!.Contains("_F") &&
            Descendants(view).OfType<ComboBox>().Count(c => c.ActualWidth > 100 && c.IsTabStop) == 2,
            "narrow WPF search has keyboard label and two filters");
        box.Text = "build-0002";
        view.UpdateLayout();
        var grid = Descendants(view).OfType<DataGrid>().Last();
        Check(grid.Items.Count == 1 && grid.ActualHeight >= 85 && vm.SelectedTask == null &&
            grid.Columns.Any(c => c.Header.ToString() == "タスクID"), "WPF filtering leaves different row unselected");
        var recordButton = Descendants(view).OfType<Button>().Single(b =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "BeginProgress");
        Check(recordButton.Content.ToString()!.Contains("_E") &&
            ReferenceEquals(recordButton.Command, vm.BeginEntryCommand) && !recordButton.IsEnabled,
            "progress access key uses the same guarded command");
        using (var inputSource = new System.Windows.Interop.HwndSource(
            new System.Windows.Interop.HwndSourceParameters("WcmScheduler keyboard regression") { WindowStyle = 0, Width = 1, Height = 1 }))
        {
            var cell = Descendants(grid).OfType<DataGridCell>().First(c => ReferenceEquals(c.DataContext, vm.Tasks[0]));
            var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                inputSource, 0, System.Windows.Input.Key.Space)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            cell.RaiseEvent(key);
            view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(key.Handled && vm.SelectedTask?.Item.TaskId == TaskId(2).ToString() && recordButton.IsEnabled,
                "explicit Space selects the focused single result, not the hidden bookmark");
            recordButton.Command.Execute(null);
            Check(vm.Editor?.Target.Contains(TaskId(2).ToString()) == true,
                "keyboard-selected result opens the exact progress editor");
            vm.Editor!.CancelCommand.Execute(null);
            view.UpdateLayout();
            vm.ClearCommand.Execute(null);
            vm.SelectedTask = vm.Tasks.Single(t => t.Item.TaskId == TaskId(5).ToString());
            box.Text = "build-0002";
            view.UpdateLayout();
            Check(vm.SelectedTask == null && !recordButton.Command.CanExecute(null), "refiltering still requires explicit selection");
            cell = Descendants(grid).OfType<DataGridCell>().First(c => ReferenceEquals(c.DataContext, vm.Tasks[0]));
            key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                inputSource, 0, System.Windows.Input.Key.Enter)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            cell.RaiseEvent(key);
            view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(key.Handled && vm.SelectedTask?.Item.TaskId == TaskId(2).ToString(),
                "explicit Enter selects the correct filtered result");
        }
        vm.ClearCommand.Execute(null);
        Check(box.Text == "" && grid.Items.Count == 250, "clear restores scoped WPF list");
        var scope = Descendants(view).OfType<CheckBox>().Single(c => c.Content?.ToString() == "全プロジェクト");
        scope.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
        view.UpdateLayout();
        var visible = Descendants(grid).OfType<DataGridRow>().Count();
        Console.WriteLine($"SEARCH WPF rows realized: {visible}/{grid.Items.Count}");
        Check(vm.AllProjects && grid.Items.Count == 1000 && visible is > 0 and < 100,
            "cross-project WPF grid virtualizes 1000 matches");
        grid.SelectedIndex = 502;
        box.Text = "build-0002";
        view.UpdateLayout();
        Check(vm.SelectedTask == null && grid.SelectedIndex == -1 && !vm.BeginEntryCommand.CanExecute(null),
            "filtering a selected WPF row never selects its namesake");
        vm.ClearCommand.Execute(null);
        view.UpdateLayout();
        Check(vm.SelectedTask?.Item.TaskId == TaskId(502).ToString() && grid.SelectedIndex == 502,
            "WPF restores the selected ID when clearing filters");
        var combined = Read(new { query = "build-0502", verification = "Partial", status = "InProgress", projectId = Id(3) });
        var match = combined["tasks"]![0]!;
        Check((int)combined["total"]! == 1 && match["taskId"]!.ToString() == TaskId(502).ToString() &&
            match["projectId"]!.ToString() == Id(3).ToString() && (int)match["progress"]!["percent"]! == 0 &&
            match["progress"]!["remaining"]!.ToString() == "修正-0502", "combined search returns actual zero and exact IDs");

        foreach (var invalid in new object[] { new { page = 0 }, new { pageSize = 0 }, new { pageSize = 101 },
            new { page = 2 }, new { page = 2, revision }, new { page = 2, asOf }, new { status = "0" }, new { verification = "Unknown" }, new { status = 0 },
            new { projectId = Guid.Empty }, new { projectId = Id(99) }, new { query = " " },
            new { unknown = true }, new { revision = "stale" }, new { page = 2, revision, asOf = "yesterday" } })
            call("search_tasks", invalid, true);
        Check(File.ReadAllText(edit) == json && File.ReadAllText(path) == json &&
            Read(new { })["revision"]!.ToString() == revision, "invalid criteria rejected and search leaves files and revision unchanged");
        File.WriteAllText(edit, json + " ");
        Check(call("search_tasks", new { page = 2, revision, asOf }, true).ToString().Contains("Stale") &&
            File.ReadAllText(edit) == json + " ", "page 2 rejects concurrent edit without writing");
        using (var session = new WorkspaceTransaction(path)) session.DiscardDraft();
        var noDraft = Read(new { status = "Done", verification = "Unrecorded" });
        Check((int)noDraft["total"]! == 250 && !File.Exists(edit) && File.ReadAllText(path) == json,
            "read-only search creates no draft when only the formal file exists");
    }
}
