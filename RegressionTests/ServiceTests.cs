using SchedulerCore.Application;
using SchedulerCore.Domain;
using SchedulerCore.Models.SaveData;
using System.IO;
using System.Text.Json;

internal static partial class Program
{
    static void ServiceTests()
    {
        IdentityTests();
        DependencyGraphTests();
        var root = new RootSaveDataModel();
        var project = Guid.NewGuid();
        ProjectChanges.AddProject(root, project, "Fixture");
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        ProjectChanges.AddTask(root, project, a, "A");
        ProjectChanges.AddTask(root, project, b, "B");
        ProjectChanges.UpdateTask(root, project, b, new(Estimate: new(60), Predecessors: [a]));
        var editor = root.Projects.Single().TaskEditor;
        var original = JsonSerializer.Serialize(root);
        void Reject(TaskUpdate update, string label)
        {
            try { ProjectChanges.UpdateTask(root, project, a, update); }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                Check(original == JsonSerializer.Serialize(root), label);
                return;
            }
            throw new InvalidOperationException("Unexpected success: " + label);
        }
        Reject(new("changed", Predecessors: [Guid.NewGuid()]), "unknown dependency leaves DTO unchanged");
        Reject(new("changed", Predecessors: [b, b]), "duplicate dependency leaves DTO unchanged");
        Reject(new("changed", Predecessors: [b]), "cycle leaves DTO unchanged");
        Reject(new("changed", Assignee: new(Guid.NewGuid())), "unknown member leaves DTO unchanged");
        Reject(new("changed", Start: new(DateTime.Today), End: new(DateTime.Today.AddDays(-1))),
            "invalid dates leave DTO unchanged");
        ProjectChanges.UpdateTask(root, project, b, new(Name: "updated"));
        Check(editor.Nodes[1].Details.WorkEstimateMinutes == 60 && editor.Connections.Count == 1, "omission retains fields");
        ProjectChanges.UpdateTask(root, project, b, new(Estimate: new(null)));
        Check(editor.Nodes[1].Details.WorkEstimateMinutes == null, "explicit null clears estimate");
        var summary = ProjectProgress.Summary(root, DateTime.Today);
        var detail = ProjectProgress.Describe(root, project, DateTime.Today);
        Check(summary.Projects.Single().Done == detail.Done && detail.Tasks[1].Status == "Pending",
            "shared project counts and dependency state");

        var day = new DateTime(2030, 1, 1);
        SuspensionPeriodRange Pause(int from, int to) => new(day.AddMinutes(from), day.AddMinutes(to));
        SuspensionPeriodRange[] pauses = [Pause(70, 90), Pause(30, 60), Pause(50, 70), Pause(30, 60)];
        var invalidPauseRejected = false;
        try { ScheduleCalculator.NormalizePauses([Pause(30, 10)]); }
        catch (ArgumentException) { invalidPauseRejected = true; }
        Check(invalidPauseRejected, "reject backwards pause");
        var merged = ScheduleCalculator.NormalizePauses(pauses);
        Check(merged.Count == 1 && merged[0].StartDateTime == day.AddMinutes(30) &&
              merged[0].EndDateTime == day.AddMinutes(90), "merge adjacent, overlapping, duplicate and unordered pauses");
        var forward = new ScheduleInput(a, day, null, 90, false, [], pauses, _ => 480);
        var reverse = new ScheduleInput(b, null, day.AddMinutes(150), 90, false, [], pauses.Reverse().ToArray(), _ => 480);
        var plan = ScheduleCalculator.Calculate([forward, reverse], day);
        Check(plan[a].End == reverse.End && plan[b].Start == day, "pause order independent in both directions");
    }

    static void DependencyGraphTests()
    {
        int[] duplicateNodes = [1, 2, 2, 3];
        IEnumerable<int> NoPredecessors(int _) => [];
        Check(DependencyGraph.TryOrder(duplicateNodes, NoPredecessors) is null,
            "duplicate node keys return null");
        var duplicateRejected = false;
        try { DependencyGraph.Order(duplicateNodes, NoPredecessors); }
        catch (InvalidDataException) { duplicateRejected = true; }
        Check(duplicateRejected, "Order rejects duplicate node keys with InvalidDataException");

        int[] nodes = [3, 1, 2, 4];
        IEnumerable<int> Predecessors(int node) => node switch
        {
            2 => [1],
            4 => [1, 3],
            _ => []
        };
        Check(DependencyGraph.Order(nodes, Predecessors).SequenceEqual([3, 1, 2, 4]),
            "dependency graph preserves stable order and unique edges");
        Check(DependencyGraph.TryOrder(nodes, node => node == 2 ? [1, 1] : []) is null,
            "dependency graph rejects duplicate edges");
        Check(DependencyGraph.TryOrder(nodes, node => node == 2 ? [99] : []) is null,
            "dependency graph rejects missing predecessors");
        Check(DependencyGraph.TryOrder(nodes, node => node == 1 ? [2] : node == 2 ? [1] : []) is null,
            "dependency graph rejects cycles");
    }
}
