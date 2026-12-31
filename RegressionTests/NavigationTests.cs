using MainApplication.ViewModels;
using MainApplication.Views;
using MainApplication.Views.ProjectEditor.Sidebar;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

internal static partial class Program
{
    private static void NavigationTests(string folder)
    {
        static Guid Id(int n) => Guid.Parse($"12345678-1111-2222-3333-{n:D12}");
        var root = new RootSaveDataModel();
        foreach (var key in new[] { 1, 2 })
        {
            root.Members.Add(new() { MemberId = Id(100 + key), PrimaryName = "同名" });
            ProjectChanges.AddProject(root, Id(key), "同名");
            foreach (var i in new[] { 1, 2, 3 })
                ProjectChanges.AddTask(root, Id(key), Id(key * 10 + i), "同名");
        }
        var path = Path.Combine(folder, "navigation.json");
        var edit = ProjectStore.EditPath(path);
        var codec = new JsonSerializerService();
        var json = codec.Serialize(root);
        File.WriteAllText(path, json);
        var decision = ExternalDecision.AcceptExternal;
        var vm = new SchedulerViewModel();
        vm.ConfirmExternalReload += _ => decision;
        Check(vm.LoadFromFile(path), "navigation fixture loaded");
        vm.TeamProjects.SelectedTab = vm.TeamProjects.Tabs[1];
        vm.TeamSettings.SelectedMember = vm.TeamSettings.Members[1];
        var project = vm.TeamProjects.SelectedProject!;
        var canvas = project.DependencyEditor;
        var selected = canvas.Nodes.Nodes[1];
        canvas.Nodes.SelectNode(selected);
        canvas.Nodes.Nodes[2].IsSelected = true;
        canvas.Zoom = 1.5;
        canvas.Pan = new Point(33, -76);
        project.SelectedEditorTabIndex = 1;
        var chart = project.GanttChart;
        chart.SetViewportChartWidth(140);
        chart.SetViewportChartHeight(30);
        chart.ZoomHorizontal(1.5, 0);
        chart.ScrollBy(100, 12);
        vm.RefreshDirtyState();
        Check(!vm.IsDirty && chart.HorizontalOffset == 100 && chart.VerticalOffset == 12,
            "navigation changes do not dirty schedule");
        root.Projects.Reverse();
        root.Projects[0].TaskEditor.Nodes.Reverse();
        root.Members.Reverse();
        File.WriteAllText(edit, codec.Serialize(root));
        Check(vm.CheckExternalChanges() && vm.SelectedTab == vm.Tabs[0] &&
            vm.TeamProjects.SelectedProject?.ProjectId == Id(2) && vm.TeamSettings.SelectedMember?.MemberId == Id(102),
            "external reorder restores same-name project and member by ID");
        project = vm.TeamProjects.SelectedProject!;
        canvas = project.DependencyEditor;
        Check(canvas.Nodes.SelectedNode?.NodeGuid == Id(22) && canvas.Nodes.SelectedNode != selected &&
            canvas.Nodes.Nodes.Where(n => n.IsSelected).Select(n => n.NodeGuid).ToHashSet().SetEquals([Id(22), Id(23)]),
            "restores surviving primary and multiple selections on new instances");
        Check(project.SelectedEditorTabIndex == 1 && canvas.Zoom == 1.5 && canvas.Pan == new Point(33, -76) &&
            project.GanttChart.DayWidth == 108 && project.GanttChart.HorizontalOffset == 100 &&
            project.GanttChart.VerticalOffset == 12, "restores gantt and diagram viewports");
        Check(!vm.RecordTaskProgressCommand.CanExecute(selected), "stale task instance cannot start recording");

        var node = canvas.Nodes.SelectedNode!;
        var detail = new TaskDetailControl { DataContext = node };
        var host = new Window { DataContext = vm, Content = detail };
        detail.Measure(new Size(310, double.PositiveInfinity));
        detail.Arrange(new Rect(detail.DesiredSize));
        detail.UpdateLayout();
        var button = Descendants(detail).OfType<Button>().Single(b =>
            AutomationProperties.GetAutomationId(b) == "RecordTaskProgress");
        Check(button.Command == vm.RecordTaskProgressCommand && button.CommandParameter == node &&
            button.IsTabStop && button.ActualWidth is > 50 and < 310 && button.Content.ToString()!.Contains("_P"),
            "narrow WPF task detail binds keyboard-accessible progress command");
        button.Command.Execute(button.CommandParameter);
        var pending = vm.Overview.Editor!;
        Check(vm.SelectedTab == vm.Tabs[2] && vm.Overview.SelectedProject?.ProjectId == Id(2) &&
            vm.Overview.SelectedTask?.Item.TaskId == Id(22).ToString() && pending.Target.Contains(Id(22).ToString()),
            "detail opens correct task even with duplicate names and ID prefixes");
        pending.Evidence = "保持する証拠";
        var form = new ProgressEntryForm { DataContext = pending };
        form.Measure(new Size(310, 380));
        form.Arrange(new Rect(0, 0, 310, 380));
        form.UpdateLayout();
        var back = Descendants(form).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "BackToTask");
        Check(back.Command.CanExecute(null) && back.IsTabStop && back.ActualWidth > 50,
            "offscreen narrow form has accessible return");
        back.Command.Execute(null);
        Check(vm.SelectedTab == vm.Tabs[0] && vm.TeamProjects.SelectedProject == project &&
            project.SelectedEditorTabIndex == 1 && vm.Overview.Editor == pending &&
            pending.Evidence == "保持する証拠", "back retains input and gantt location");
        vm.RecordTaskProgressCommand.Execute(canvas.Nodes.Nodes[0]);
        Check(vm.Overview.Editor == pending && pending.ReturnNotice.Length > 0 &&
            vm.Overview.SelectedTask?.Item.TaskId == Id(22).ToString(), "another task resumes existing entry without retargeting");
        pending.CancelCommand.Execute(null);
        Check(vm.Overview.Editor == null && vm.SelectedTab == vm.Tabs[0] && node.Detail.ProgressHistory == null,
            "explicit cancel returns without recording");
        host.Content = null;
        vm.RecordTaskProgressCommand.Execute(node);
        pending = vm.Overview.Editor!;
        pending.Percent = "100";
        pending.Evidence = "検証済み";
        pending.ConfirmCommand.Execute(null);
        Check(vm.SelectedTab == vm.Tabs[0] && node.Detail.ProgressHistory?.Single().Evidence == "検証済み",
            "confirm returns to project and records on original node");

        decision = ExternalDecision.ImportProgress;
        ProjectProgress.Record(root, Id(2), Id(23), new(Id(200), 100, "外部",
            DateTimeOffset.Parse("2024-03-01T00:00:00Z"), "", "MCP"));
        File.WriteAllText(edit, codec.Serialize(root));
        using (File.Open(edit, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!vm.CheckExternalChanges() && vm.TeamProjects.SelectedProject == project &&
                canvas.Nodes.SelectedNode == node && canvas.Zoom == 1.5, "failed import keeps original navigation");
        vm.CheckExternalChanges();
        var imported = vm.TeamProjects.SelectedProject!;
        Check(imported != project && imported.ProjectId == Id(2) && imported.SelectedEditorTabIndex == 1 &&
            imported.DependencyEditor.Nodes.SelectedNode?.NodeGuid == Id(22) &&
            imported.DependencyEditor.Nodes.Nodes.Count(n => n.IsSelected) == 2 &&
            imported.DependencyEditor.Nodes.Nodes[0].Detail.ProgressHistory?.Single().Id == Id(200),
            "progress import preserves active gantt and selection");
        decision = ExternalDecision.AcceptExternal;
        vm.SelectedTab = vm.Tabs[1];
        root = ProjectStore.Read(File.ReadAllText(edit));
        root.Members.Reverse();
        File.WriteAllText(edit, codec.Serialize(root));
        Check(vm.CheckExternalChanges() && vm.SelectedTab == vm.Tabs[1] &&
            vm.TeamSettings.SelectedMember?.MemberId == Id(102), "settings remains open on selected member");
        root.Members.RemoveAll(m => m.MemberId == Id(102));
        root.Projects[0].TaskEditor.Nodes.RemoveAll(n => n.Id == Id(22).ToString());
        File.WriteAllText(edit, codec.Serialize(root));
        Check(vm.CheckExternalChanges() && vm.TeamSettings.SelectedMember == null &&
            vm.TeamProjects.SelectedProject!.DependencyEditor.Nodes.SelectedNode == null &&
            vm.TeamProjects.SelectedProject.DependencyEditor.Nodes.Nodes.Single(n => n.IsSelected).NodeGuid == Id(23),
            "missing member and task clear primary selections without guessing");
        vm.SelectedTab = vm.Tabs[0];
        root.Projects.RemoveAt(0);
        File.WriteAllText(edit, codec.Serialize(root));
        Check(vm.CheckExternalChanges() && vm.SelectedTab == vm.Tabs[2] && vm.Overview.SelectedProject == null,
            "deleted project returns to unselected overview");
        vm.Overview.Refresh();
        Check(vm.Overview.SelectedProject == null && vm.TeamProjects.SelectedProject == null,
            "refresh does not silently replace a deleted project with a namesake");
        Check(vm.LoadFromFile(path), "open original file for isolated navigation reset");
        vm.TeamProjects.SelectedTab = vm.TeamProjects.Tabs[1];
        var prior = vm.TeamProjects.SelectedProject!;
        prior.SelectedEditorTabIndex = 1;
        prior.DependencyEditor.Zoom = 2;
        prior.DependencyEditor.Nodes.SelectNode(prior.DependencyEditor.Nodes.Nodes[1]);
        vm.RecordTaskProgressCommand.Execute(prior.DependencyEditor.Nodes.SelectedNode);
        var obsolete = vm.Overview.Editor!;
        var other = Path.Combine(folder, "navigation-other.json");
        File.WriteAllText(other, json);
        Check(vm.LoadFromFile(other) && vm.Overview.Editor == null &&
            vm.Overview.SelectedProject?.ProjectId == Id(1) && vm.SelectedTab == vm.Tabs[0] &&
            vm.TeamProjects.SelectedProject?.ProjectId == Id(1) &&
            vm.TeamProjects.Projects[1].DependencyEditor.Nodes.SelectedNode == null &&
            vm.TeamProjects.Projects[1].DependencyEditor.Zoom == 1 &&
            vm.TeamProjects.Projects[1].SelectedEditorTabIndex == 0, "another file starts with fresh navigation");
        obsolete.BackCommand.Execute(null);
        Check(vm.TeamProjects.SelectedProject?.ProjectId == Id(1), "old return command cannot navigate in another file");

        vm.TeamProjects.SelectedTab = vm.TeamProjects.Tabs[1];
        var diagram = vm.TeamProjects.SelectedProject!.DependencyEditor;
        diagram.Pan = new Point(-80, 90);
        diagram.Zoom = 1.75;
        diagram.Nodes.SelectNode(diagram.Nodes.Nodes[2]);
        vm.RecordTaskProgressCommand.Execute(diagram.Nodes.SelectedNode);
        var draft = vm.Overview.Editor!;
        draft.Evidence = "継続中";
        draft.BackCommand.Execute(null);
        var next = ProjectStore.Read(json);
        next.Projects[1].TaskEditor.Nodes.Reverse();
        File.WriteAllText(ProjectStore.EditPath(other), codec.Serialize(next));
        Check(vm.CheckExternalChanges() && vm.SelectedTab == vm.Tabs[0] &&
            vm.TeamProjects.SelectedProject is { SelectedEditorTabIndex: 0 } shown &&
            shown.DependencyEditor.Pan == new Point(-80, 90) && shown.DependencyEditor.Zoom == 1.75 &&
            shown.DependencyEditor.Nodes.SelectedNode?.NodeGuid == Id(23) && draft.RequiresReview &&
            draft.Evidence == "継続中", "external adoption preserves diagram and suspended input");
        vm.RecordTaskProgressCommand.Execute(vm.TeamProjects.SelectedProject!.DependencyEditor.Nodes.SelectedNode);
        draft.ReviewCommand.Execute(null);
        draft.BackCommand.Execute(null);
        Check(!draft.RequiresReview && draft.Evidence == "継続中" && vm.SelectedTab == vm.Tabs[0] &&
            vm.TeamProjects.SelectedProject?.DependencyEditor.Nodes.SelectedNode?.NodeGuid == Id(23),
            "review and return retain the reloaded diagram selection");
        RestoredGanttLayout(folder);
    }

    private static void RestoredGanttLayout(string folder)
    {
        var root = new RootSaveDataModel();
        var projectId = Guid.Parse("81760000-0000-0000-0000-000000000001");
        ProjectChanges.AddProject(root, projectId, "架空の予定表");
        var today = DateTime.Today;
        for (var i = 0; i < 20; i++)
        {
            var id = Guid.Parse($"81760000-0000-0000-0000-{i + 10:D12}");
            ProjectChanges.AddTask(root, projectId, id, $"架空 {i + 1:D2}");
            var node = root.Projects[0].TaskEditor.Nodes.Last();
            node.Details.StartDateTime = today.AddDays(i - 10).AddHours(9);
            node.Details.EndDateTime = today.AddDays(i - 9).AddHours(9);
        }
        var path = Path.Combine(folder, "gantt-restore.json");
        var codec = new JsonSerializerService();
        File.WriteAllText(path, codec.Serialize(root));
        var vm = new SchedulerViewModel();
        vm.ConfirmExternalReload += _ => ExternalDecision.ImportProgress;
        Check(vm.LoadFromFile(path), "gantt restore fixture");
        var project = vm.TeamProjects.SelectedProject!;
        project.SelectedEditorTabIndex = 1;
        var chart = project.GanttChart;
        chart.Refresh();
        chart.SetViewportChartWidth(556);
        chart.SetViewportChartHeight(163);
        chart.HorizontalOffset = 720;
        chart.VerticalOffset = 797;
        Console.WriteLine($"Gantt fixture: height={chart.ChartHeight} h={chart.HorizontalOffset} v={chart.VerticalOffset}");
        Check(chart.ChartHeight == 960 && chart.HorizontalOffset == 720 && chart.VerticalOffset == 797,
            "original gantt bottom viewport");
        ProjectProgress.Record(root, projectId, Guid.Parse("81760000-0000-0000-0000-000000000029"),
            new(Guid.Parse("81760000-0000-0000-0000-000000000099"), 35, "架空試験",
                DateTimeOffset.Parse("2024-01-01T00:00:00Z"), "再試験", "MCP"));
        File.WriteAllText(ProjectStore.EditPath(path), codec.Serialize(root));
        vm.CheckExternalChanges();
        var restored = vm.TeamProjects.SelectedProject!.GanttChart;
        Check(restored != chart && restored.HorizontalOffset == 720 && restored.VerticalOffset == 797,
            "import stages original viewport before layout");
        var view = new MainApplication.Views.ProjectEditor.GanttChart.GanttChartView { DataContext = restored };
        // WPF can publish a temporarily larger viewport while the replacement
        // visual tree is being built, then settle back to the original size.
        restored.SetViewportChartWidth(1200);
        restored.SetViewportChartHeight(262);
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        // Nested tab templates can raise Loaded twice before queued restoration.
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        restored.SetViewportChartWidth(556);
        restored.SetViewportChartHeight(163);
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        Check(restored.HorizontalOffset == 720 && restored.VerticalOffset == 797,
            "restore viewport after transient larger layout and queued refresh");
        restored.ScrollBy(-100, -100);
        restored.SetViewportChartHeight(262);
        restored.SetViewportChartHeight(163);
        Check(restored.HorizontalOffset == 620 && restored.VerticalOffset == 697,
            "normal scrolling after restoration does not reapply the old position");
    }
}
