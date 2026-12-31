using MainApplication.ViewModels;
using MainApplication.ViewModels.GanttChartModel;
using MainApplication.ViewModels.TeamModel;
using SchedulerCore.Domain;
using System.IO;

internal static partial class Program
{
    private static void CalendarPauseRecalculation(string folder)
    {
        var vm = new SchedulerViewModel();
        var team = vm.TeamSettings;
        var project = vm.TeamProjects.Projects.Single();
        var member = new TeamMemberViewModel
        {
            PrimaryName = "架空担当",
            SundayWorkTimeMinutes = 0, SaturdayWorkTimeMinutes = 0,
            MondayWorkTimeMinutes = 240, TuesdayWorkTimeMinutes = 240,
            WednesdayWorkTimeMinutes = 240, ThursdayWorkTimeMinutes = 240,
            FridayWorkTimeMinutes = 240, SpecialHolidayWorkTimeMinutes = 0
        };
        // Friday 25 is a holiday. Monday consumes 240 minutes,
        // then Tuesday consumes 60 minutes (or 180 with a two-hour pause).
        var friday = new DateTime(2026, 12, 25);
        var sunday = new DateTime(2026, 12, 27);
        var monday = new DateTime(2026, 12, 28);
        var tuesday = new DateTime(2026, 12, 29);
        team.Members.Add(member);
        team.SpecialHolidays.Add(DateOnly.FromDateTime(friday));
        project.DependencyEditor.Nodes.AddNode();
        var detail = project.DependencyEditor.Nodes.Nodes.Single().Detail;
        detail.AssigneeMemberId = member.MemberId;
        detail.StartDateTime = friday;
        detail.WorkEstimateMinutes = 300;
        void Expect(DateTime end, double width, string label)
        {
            var chart = vm.TeamProjects.Projects.Single().GanttChart;
            chart.Refresh();
            var row = chart.Tasks.Single();
            Check(row.HasSchedule && !row.HasWarning && row.StartDateTime == friday &&
                  row.EndDateTime == end && Math.Abs(row.ScheduleBarWidth - width) < 0.000001 &&
                  row.Node.Detail.EndDateTime == null, label);
        }

        Expect(tuesday.AddHours(1), 291, "300-minute estimate crosses holiday and weekend");
        var pause = detail.CreateSuspensionPeriod(sunday.AddHours(10), sunday.AddHours(12));
        detail.SuspensionPeriods.Add(pause);
        Expect(tuesday.AddHours(1), 291, "pause entirely in nonworking day does not delay estimate");
        pause.EndDateTime = monday.AddHours(3);
        Expect(tuesday.AddHours(4), 300, "pause crosses into the first three working hours");
        pause.StartDateTime = monday.AddHours(1);
        Expect(tuesday.AddHours(3), 297, "two-hour working pause delays the estimated end by two hours");
        var path = Path.Combine(folder, "calendar-pause.json");
        Check(vm.SaveAs(path) && vm.LoadFromFile(path) && !vm.IsDirty, "estimated calendar saves and reloads");
        Expect(tuesday.AddHours(3), 297, "estimated end recalculates after formal reload");
        var restored = vm.TeamProjects.Projects.Single().DependencyEditor.Nodes.Nodes.Single().Detail;
        restored.DeleteSuspensionPeriod(restored.SuspensionPeriods.Single());
        Expect(tuesday.AddHours(1), 291, "removing a working pause restores the original estimated end");
    }

    private static void BoundaryTests(string folder)
    {
        ConcurrentFormalTests(folder);
        CalendarPauseRecalculation(folder);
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
        Check(Math.Abs(item.ScheduleBarWidth - 151.04166666666667) < 0.000001 &&
              item.OutOfParticipationPeriods.Single().Left == 0 &&
              item.OutOfParticipationPeriods.Single().Width == 50 &&
              item.NonWorkingPeriods.Single().Left == 50 &&
              item.NonWorkingPeriods.Single().Width == 50,
            "calendar gaps align with fixed fifty-unit daily geometry");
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
        // A project consisting entirely of old, completed tasks must still
        // allow the user to return to the current date.
        var historic = new SchedulerViewModel().TeamProjects.Projects.Single();
        historic.DependencyEditor.Nodes.AddNode();
        var historicTask = historic.DependencyEditor.Nodes.Nodes.Single();
        var today = DateOnly.FromDateTime(DateTime.Today);
        historicTask.Detail.StartDateTime = today.AddDays(-45).ToDateTime(new TimeOnly(8, 0));
        historicTask.Detail.EndDateTime = today.AddDays(-45).ToDateTime(new TimeOnly(8, 1));
        var chart = historic.GanttChart;
        chart.SetViewportChartWidth(144);
        chart.Refresh();
        Check(chart.TimelineDays.Any(day => day.Date == today),
            "historic-only project includes current day");
        chart.ScrollToToday();
        var todayColumn = chart.TimelineDays.Single(day => day.Date == today);
        Check(chart.HorizontalOffset <= todayColumn.Left &&
              todayColumn.Left + todayColumn.Width <= chart.HorizontalOffset + chart.ViewportChartWidth,
            "historic-only project current day is reachable");
        var shortBar = chart.Tasks.Single();
        Check(Math.Abs(shortBar.ScheduleBarWidth - 0.05) < 0.000001 && shortBar.BarWidth == 1,
            "one-minute task preserves actual duration independently of minimum visual width");
        var oldAnchor = (chart.HorizontalOffset + 36) / chart.DayWidth;
        chart.ZoomHorizontal(2, 36);
        Check(Math.Abs((chart.HorizontalOffset + 36) / chart.DayWidth - oldAnchor) < 0.000001 &&
              Math.Abs(chart.Tasks.Single().ScheduleBarWidth - 0.1) < 0.000001,
            "zoom preserves anchor and doubles true one-minute duration");
        historic.DependencyEditor.Nodes.AddNode();
        var following = historic.DependencyEditor.Nodes.Nodes.Last();
        following.Detail.StartDateTime = historicTask.Detail.EndDateTime;
        following.Detail.EndDateTime = following.Detail.StartDateTime!.Value.AddMinutes(30);
        historic.DependencyEditor.RequestCreateConnection(
            historicTask.OutputPorts.Single(), following.InputPorts.Single());
        chart.Refresh();
        var dependency = chart.DependencyLines.Single();
        Check(Math.Abs(dependency.StartX - dependency.EndX) < 0.000001,
            "adjacent tasks connect at the same actual timestamp even with minimum display width");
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
