using System.IO;
using MainApplication.ViewModels;
using MainApplication.ViewModels.TeamModel;
using MainApplication.ViewModels.GanttChartModel;

internal static partial class Program
{
    static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0) return RunIsolated();
        if (args.Length != 2 || args[0] != "--isolated" ||
            !File.Exists(Path.Combine(AppContext.BaseDirectory, ".fixture")))
            throw new InvalidOperationException("Run RegressionTests without arguments");

        ServiceTests();
        RunTests(args[1]);
        return 0;
    }

    private static void RunTests(string server)
    {
        var app = new SchedulerViewModel();
        var p = app.TeamProjects.Projects.Single();
        var editor = p.DependencyEditor;
        editor.Nodes.AddNode();
        editor.Nodes.AddNode();
        var a = editor.Nodes.Nodes[0];
        var b = editor.Nodes.Nodes[1];
        var output = a.OutputPorts.Single();
        var input = b.InputPorts.Single();
        editor.RequestCreateConnection(output, input);
        editor.RequestCreateConnection(output, input);
        editor.RequestCreateConnection(b.OutputPorts.Single(), a.InputPorts.Single());
        Check(editor.Connections.Connections.Count == 1, "reject duplicate and cycle");
        editor.UndoRedo.Undo();
        Check(output.ConnectedConnections.Count == 0 && input.ConnectedConnections.Count == 0, "undo connection");
        editor.UndoRedo.Redo();
        editor.Nodes.SelectNode(a);
        editor.Nodes.DeleteSelectedNodeCommand.Execute(null);
        Check(editor.Connections.Connections.Count == 0, "delete node and incident edges");
        editor.UndoRedo.Undo();
        Check(editor.NodePorts.ContainsKey(a) && input.ConnectedConnections.Count == 1 &&
              editor.Nodes.Nodes[0] == a, "restore node order and edges");

        var member = new TeamMemberViewModel();
        app.TeamSettings.Members.Add(member);
        var start = new DateTime(2032, 3, 1);
        a.Detail.TaskName = "Fixture-A";
        a.Detail.AssigneeMemberId = member.MemberId;
        a.Detail.StartDateTime = start;
        a.Detail.WorkEstimateMinutes = 120;
        b.Detail.WorkEstimateMinutes = 30;
        foreach (var offset in new[] { 15, 30 })
            a.Detail.SuspensionPeriods.Add(a.Detail.CreateSuspensionPeriod(start.AddMinutes(offset), start.AddMinutes(offset + 30)));
        var calendar = new Calendar(start, p.ProjectId);
        List<GanttTaskItemViewModel> Tasks() => new GanttChartService().CreateProjectTasks(
            editor, p.ProjectId, calendar, 50, 20, [], new(() => {})).Tasks;
        var tasks = Tasks();
        var end = start.AddDays(3).AddMinutes(60);
        Check(tasks[0].EndDateTime == end && tasks[0].Suspensions.Count == 1, "daily limit, merged pauses and skipped days");
        Check(tasks[1].StartDateTime == end, "dependency start");
        a.Detail.StartDateTime = null;
        a.Detail.EndDateTime = end;
        Check(Tasks()[0].StartDateTime == start, "reverse working time");
        calendar.Closed = true;
        Check(Tasks().All(t => !t.HasSchedule), "no availability propagates");
        var folder = Directory.CreateTempSubdirectory("WcmScheduler-");
        try
        {
            var path = Path.Combine(folder.FullName, "fixture.json");
            Check(app.SaveAs(path), "save");
            var edit = app.GetEditFilePathFor(path);
            Check(app.LoadFromFile(path) && !app.IsDirty, "reload clean");
            var loaded = app.TeamProjects.Projects.Single().DependencyEditor;
            Check(loaded.Nodes.Nodes[0].OutputPorts.Single().ConnectedConnections.Count == 1 &&
                  loaded.Nodes.Nodes[0].Detail.AssigneeMemberId == member.MemberId &&
                  loaded.Nodes.Nodes[0].Detail.SuspensionPeriods.Count == 2, "reload links, member, pauses");
            var decision = ExternalDecision.Defer;
            app.ConfirmExternalReload += _ => decision;
            loaded.Nodes.Nodes[0].Detail.TaskName = "Local";
            var external = File.ReadAllText(edit).Replace("Fixture-A", "External");
            File.WriteAllText(edit, external);
            app.RefreshDirtyStateAndAutoSave();
            app.RefreshDirtyStateAndAutoSave();
            Check(File.ReadAllText(edit) == external && app.IsDirty, "defer conflict");
            decision = ExternalDecision.AcceptExternal;
            Check(app.CheckExternalChanges() && app.IsDirty &&
                  app.TeamProjects.Projects.Single().DependencyEditor.Nodes.Nodes[0].Detail.TaskName == "External",
                  "accept external");
            File.WriteAllText(edit, "{");
            Check(!app.CheckExternalChanges() && File.ReadAllText(edit) == "{", "preserve invalid external data");
            decision = ExternalDecision.OverwriteDraft;
            Check(app.Save() && File.ReadAllText(path).Contains("External") &&
                  File.ReadAllText(Path.Combine(folder.FullName, "fixture.backup.json")).Contains("Fixture-A"),
                  "keep local and retain backup");
            Check(!app.SaveAs(Path.Combine(path, "fail.json")) && app.CurrentFilePath == path, "failed save as");
            decision = ExternalDecision.AcceptExternal;
            BoundaryTests(folder.FullName);
            McpTests(path, app, server);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private sealed class Calendar(DateTime start, Guid project) : IProjectMemberAvailabilityProvider
    {
        public bool Closed { get; set; }
        public bool IsParticipating(Guid id, Guid member, DateOnly date) =>
            !Closed && id == project && date != DateOnly.FromDateTime(start.AddDays(1));
        public int GetEffectiveWorkTimeMinutes(Guid id, TeamMemberViewModel member, DateOnly date) =>
            !IsParticipating(id, member.MemberId, date) ? 0 :
            (date.DayNumber - DateOnly.FromDateTime(start).DayNumber) switch { 0 => 105, 2 => 0, _ => 480 };
    }
}
