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
        PauseBoundaryTests();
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

    static void PauseBoundaryTests()
    {
        var day = new DateTime(2030, 1, 1);
        var begin = day.AddHours(1);
        var resume = day.AddHours(2);
        var finish = day.AddHours(4);
        (DateTime? Start, DateTime? End)[] interval = [(begin, resume)];

        TaskState State(DateTime now, IEnumerable<(DateTime? Start, DateTime? End)> ranges,
            IEnumerable<DateTime?> predecessors) =>
            TaskStateRules.Evaluate(day, finish, now, ranges, predecessors);

        Check(State(begin.AddTicks(-1), interval, []) == TaskState.InProgress,
            "pause status just before start");
        Check(State(begin, interval, []) == TaskState.Pending, "pause status includes start");
        Check(State(resume.AddTicks(-1), interval, []) == TaskState.Pending,
            "pause status just before end");
        Check(State(resume, interval, []) == TaskState.InProgress, "pause status excludes end");
        Check(State(resume.AddTicks(1), interval, []) == TaskState.InProgress,
            "pause status after end");
        Check(State(begin, [(begin, begin)], []) == TaskState.InProgress,
            "zero-duration pause has no pending instant");
        Check(State(begin, [(null, resume), (begin, null)], []) == TaskState.InProgress,
            "incomplete pause excluded");
        Check(State(resume, [(begin, resume), (resume, finish)], []) == TaskState.Pending,
            "adjacent pause starts at previous end");
        Check(State(resume, interval, [resume.AddTicks(1)]) == TaskState.Pending,
            "unfinished predecessor remains pending at pause end");
        Check(State(resume, interval, [resume]) == TaskState.InProgress,
            "completed predecessor no longer blocks at pause end");
        Check(State(resume, interval, [null]) == TaskState.Pending,
            "unknown predecessor end remains pending");
        Check(State(finish, [(begin, finish.AddHours(1))], [finish.AddHours(1)]) == TaskState.Done,
            "done precedence preserved over pause and predecessor");
        Check(TaskStateRules.Evaluate(finish, null, resume, interval, []) == TaskState.Ready,
            "not started status remains ready at pause end");

        var data = new RootSaveDataModel();
        var project = Guid.NewGuid();
        var task = Guid.NewGuid();
        ProjectChanges.AddProject(data, project, "Pause boundary fixture");
        ProjectChanges.AddTask(data, project, task, "Task");
        ProjectChanges.UpdateTask(data, project, task, new(Start: new(day), End: new(finish)));
        var d = data.Projects.Single().TaskEditor.Nodes.Single().Details;
        d.SuspensionPeriods.Add(new() { StartDateTime = begin, EndDateTime = resume });
        var before = ProjectProgress.Summary(data, resume.AddTicks(-1)).Projects.Single();
        var at = ProjectProgress.Summary(data, resume).Projects.Single();
        var detail = ProjectProgress.Describe(data, project, resume).Tasks.Single();
        Check(before.Pending == 1 && before.InProgress == 0, "summary pending before pause end");
        Check(at.Pending == 0 && at.InProgress == 1 && detail.Status == "InProgress",
            "shared summary and task detail resume at exact end");
        d.SuspensionPeriods.Add(new() { StartDateTime = resume, EndDateTime = resume });
        Check(ProjectProgress.Describe(data, project, resume).Tasks.Single().Status == "InProgress",
            "zero-duration DTO pause does not block shared status");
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
