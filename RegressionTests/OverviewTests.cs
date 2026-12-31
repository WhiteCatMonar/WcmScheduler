using MainApplication.ViewModels;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static void OverviewTests(SchedulerViewModel gui, string edit, Func<JsonNode> list, Func<Guid, JsonNode> tasks)
    {
        gui.SelectedTab = gui.Tabs[2];
        var overview = gui.Overview;
        Check(overview.Projects.Count == 2 && overview.Projects[0].LatestVerification == null &&
            overview.Projects[1].Pending == 1, "overview distinguishes unverified and blocked work");

        var root = ProjectStore.Read(File.ReadAllText(edit));
        var id = Guid.NewGuid();
        ProjectChanges.AddProject(root, id, "架空の気象台");
        var editor = root.Projects.Last().TaskEditor;
        for (int i = 0; i < 120; i++)
            ProjectChanges.AddTask(root, id, Guid.NewGuid(), $"観測 {i + 1}");
        var first = Guid.Parse(editor.Nodes[0].Id);
        var last = Guid.Parse(editor.Nodes[^1].Id);
        editor.Nodes[1].Details.EndDateTime = DateTime.Today.AddDays(-1);
        editor.Nodes[2].Details.StartDateTime = DateTime.Today.AddDays(-1);
        ProjectChanges.UpdateTask(root, id, last, new(Predecessors: [first]));
        var latest = new DateTimeOffset(2024, 3, 4, 9, 15, 0, TimeSpan.FromHours(9));
        ProjectProgress.Record(root, id, last, new(Guid.NewGuid(), 0, "校正失敗", latest, "センサー交換"));
        ProjectProgress.Record(root, id, first, new(Guid.NewGuid(), 75, "途中結果", latest.ToUniversalTime().AddMinutes(-5), "再試験"));
        ProjectProgress.Record(root, id, last, new(Guid.NewGuid(), 10, "旧結果", latest.AddDays(-1), "旧作業"));
        File.WriteAllText(edit, new JsonSerializerService().Serialize(root));
        Check(gui.CheckExternalChanges() && gui.SelectedTab == gui.Tabs[2] && overview.Projects.Count == 3,
            "overview refreshes after accepted external change");
        var summary = overview.Projects.Single(p => p.ProjectId == id);
        Check(summary is { Total: 120, Done: 1, Pending: 1, InProgress: 1, Ready: 117, VerifiedTasks: 2 } &&
              summary.LatestVerification is { Percent: 0, Remaining: "センサー交換" } &&
              summary.LatestVerification.VerifiedAt == latest, "latest by instant, actual zero, no averaging");

        var wire = list()["projects"]!;
        Check(JsonNode.DeepEquals(wire, JsonSerializer.SerializeToNode(overview.Projects, JsonSerializerOptions.Web)),
            "MCP and GUI agree on every project field");
        overview.SelectedProject = summary;
        var wireTasks = tasks(id)["project"]!["tasks"];
        Check(JsonNode.DeepEquals(wireTasks, JsonSerializer.SerializeToNode(overview.Tasks.Select(t => t.Item), JsonSerializerOptions.Web)),
            "MCP and GUI agree on all 120 tasks");
        Check(overview.SelectedTask?.Item.TaskId == last.ToString(), "most recently verified task selected");
        overview.OpenTaskCommand.Execute(null);
        Check(gui.SelectedTab == gui.Tabs[0] && gui.TeamProjects.SelectedProject?.ProjectId == id &&
              gui.TeamProjects.SelectedProject.DependencyEditor.Nodes.SelectedNode?.NodeGuid == last,
            "navigate to exact task in editor");
        gui.SelectedTab = gui.Tabs[2];
        overview.SelectedProject = overview.Projects[1];
        overview.OpenProjectCommand.Execute(null);
        Check(gui.SelectedTab == gui.Tabs[0] && gui.TeamProjects.SelectedProject?.ProjectId == root.Projects[1].ProjectId,
            "navigate to selected project");
    }

    private static void IdentityTests()
    {
        var root = new RootSaveDataModel();
        var member = Guid.NewGuid();
        root.Members.Add(new() { MemberId = member });
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        ProjectChanges.AddProject(root, one, "one");
        ProjectChanges.AddProject(root, two, "two");
        ProjectChanges.AddTask(root, one, a, "A");
        ProjectChanges.AddTask(root, two, b, "B");
        var evidence = new ProgressEntry(Guid.NewGuid(), 80, "fixture", DateTimeOffset.UtcNow.AddDays(-1), "finish");
        ProjectProgress.Record(root, one, a, evidence);
        var before = JsonSerializer.Serialize(root);
        bool Rejects(Action operation)
        {
            try { operation(); }
            catch (InvalidDataException) { return before == JsonSerializer.Serialize(root); }
            return false;
        }
        var port = Guid.Parse(root.Projects[0].TaskEditor.Nodes[0].Ports[0].Id);
        Guid[] collisions = [Guid.Empty, member, a, port, evidence.Id];
        Check(collisions.All(key => Rejects(() => ProjectChanges.AddProject(root, key, "third"))),
            "project rejects empty and cross-kind IDs without mutation");
        Check(collisions.Append(one).All(key => Rejects(() => ProjectChanges.AddTask(root, two, key, "new"))),
            "task rejects foreign IDs without mutation");
        Check(collisions.Append(two).All(key => Rejects(() =>
            ProjectProgress.Record(root, two, b, evidence with { Id = key }))),
            "progress rejects foreign IDs without creating history");
        ProjectChanges.AddProject(root, one, "one");
        ProjectChanges.AddTask(root, one, a, "A");
        ProjectProgress.Record(root, one, a, evidence);
        Check(before == JsonSerializer.Serialize(root), "same-owner retries remain idempotent");
    }
}
