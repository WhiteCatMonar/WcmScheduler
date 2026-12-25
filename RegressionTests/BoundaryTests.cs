using MainApplication.ViewModels;
using MainApplication.ViewModels.GanttChartModel;
using MainApplication.ViewModels.TeamModel;
using SchedulerCore.Domain;
using System.IO;

internal static partial class Program
{
    private static void BoundaryTests(string folder)
    {
        ConcurrentFormalTests(folder);
        var vm = new SchedulerViewModel();
        var team = vm.TeamSettings;
        var project = vm.TeamProjects.Projects.Single();
        var editor = project.DependencyEditor;
        var member = new TeamMemberViewModel { PrimaryName = "架空担当", SpecialHolidayWorkTimeMinutes = 0 };
        team.Members.Add(member);
        team.SelectedMember = member;
        var date = new DateOnly(2032, 3, 1);
        team.CalendarStartDate = date;
        team.SpecialHolidays.Add(date.AddDays(1));
        team.ProjectParticipations.Single().ParticipationStartDate = date.AddDays(1);
        var day = team.WorkCalendarDays.Single(d => d.WorkDate == date.AddDays(2));
        day.ProjectWorkTimes.Single().WorkTimeMinutes = 60;
        editor.Nodes.AddNode();
        var task = editor.Nodes.Nodes.Single();
        task.Detail.AssigneeMemberId = member.MemberId;
        task.Detail.StartDateTime = date.ToDateTime(TimeOnly.MinValue);
        task.Detail.WorkEstimateMinutes = 90;
        GanttTaskItemViewModel Compute() => new GanttChartService().CreateProjectTasks(
            editor, project.ProjectId, team, 50, 20, team.SpecialHolidays, new(() => {})).Tasks.Single();
        var item = Compute();
        Check(item.EndDateTime == date.AddDays(3).ToDateTime(new TimeOnly(0, 30)) &&
              item.OutOfParticipationPeriods.Count == 1 && item.NonWorkingPeriods.Count == 1,
              "real calendar participation, special holiday and override");
        day.ProjectWorkTimes.Single().WorkTimeMinutes = null;
        Check(Compute().EndDateTime == date.AddDays(2).ToDateTime(new TimeOnly(1, 30)), "clear daily override");

        var path = Path.Combine(folder, "calendar.json");
        Check(vm.SaveAs(path) && vm.LoadFromFile(path) && !vm.IsDirty &&
            vm.TeamSettings.SpecialHolidays.Single() == date.AddDays(1) &&
            !vm.TeamSettings.IsParticipating(project.ProjectId, member.MemberId, date), "calendar round trip");

        var revision = vm.InspectRevision(path);
        var draft = vm.GetEditFilePathFor(path);
        var original = File.ReadAllText(path);
        File.WriteAllText(draft, original + " ");
        Check(!vm.LoadFromFile(path, false, revision) && File.ReadAllText(draft) == original + " ",
            "GUI rejects edits made during open confirmation");
        File.WriteAllText(draft, original);
        File.WriteAllText(path, original + " ");
        Check(!vm.Save() && File.ReadAllText(path) == original + " " && File.ReadAllText(draft) == original,
            "GUI rejects stale formal file");
        File.WriteAllText(path, original);
        vm.TeamProjects.Projects.Single().ProjectName = "未保存";
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Check(!vm.Save() && File.ReadAllText(path) == original && File.ReadAllText(draft) == original,
                "failed formal replacement rolls back draft");
        }
        File.WriteAllText(draft, "{}");
        Check(!vm.LoadFromFile(path, true) && vm.TeamProjects.Projects.Single().ProjectId == project.ProjectId &&
            File.ReadAllText(draft) == "{}", "GUI retains current state on invalid restore");

        var reverse = new SchedulerViewModel().TeamProjects.Projects.Single();
        reverse.DependencyEditor.Nodes.AddNode();
        var late = reverse.DependencyEditor.Nodes.Nodes.Single();
        late.Detail.EndDateTime = DateTime.Today.AddDays(-2);
        late.Detail.WorkEstimateMinutes = 3 * 480;
        reverse.GanttChart.Refresh();
        var bar = reverse.GanttChart.Tasks.Single();
        Check(bar.StartDateTime == DateTime.Today.AddDays(-5) && bar.BarLeft >= 0 &&
            reverse.GanttChart.TimelineStartDate < DateOnly.FromDateTime(bar.StartDateTime),
            "reverse-calculated bar fits timeline");
        var now = date.ToDateTime(TimeOnly.MinValue);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var last = Guid.NewGuid();
        ScheduleInput Task(Guid id, int minutes, params Guid[] predecessors) =>
            new(id, null, null, minutes, false, predecessors, [], _ => 1440);
        var schedule = ScheduleCalculator.Calculate(
            [Task(last, 15, first, second), Task(first, 60), Task(second, 1440)], now);
        Check(schedule[last].Start == now.AddDays(1) && schedule[last].End == now.AddDays(1).AddMinutes(15),
            "latest predecessor and midnight");
    }
}
