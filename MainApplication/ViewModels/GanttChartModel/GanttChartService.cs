using SchedulerCore.Domain;
using MainApplication.ViewModels.DependencyEditorModel;
using MainApplication.ViewModels.ProjectModel;
using MainApplication.ViewModels.TeamModel;

namespace MainApplication.ViewModels.GanttChartModel
{
    /// <summary>
    /// ガントチャート表示用データ生成サービス
    /// </summary>
    public class GanttChartService
    {
        /// <summary>
        /// プロジェクト内ノードから表示可能なガントタスクを生成する
        /// </summary>
        /// <param name="dependencyEditor">対象依存関係編集</param>
        /// <param name="projectId">対象プロジェクトID</param>
        /// <param name="memberAvailabilityProvider">プロジェクト内メンバー稼働条件提供元</param>
        /// <param name="dayWidth">1日分の表示幅</param>
        /// <param name="rowHeight">1行分の表示高さ</param>
        /// <param name="specialHolidays">特別休日一覧</param>
        /// <param name="displaySettings">表示設定</param>
        /// <returns>表示開始日とガントタスク一覧</returns>
        public (DateOnly StartDate, List<GanttTaskItemViewModel> Tasks) CreateProjectTasks(
            DependencyEditorViewModel dependencyEditor,
            Guid projectId,
            IProjectMemberAvailabilityProvider? memberAvailabilityProvider,
            double dayWidth,
            double rowHeight,
            IEnumerable<DateOnly> specialHolidays,
            GanttChartDisplaySettingsViewModel displaySettings
        )
        {
            var holidays = specialHolidays.ToHashSet();
            var schedules = CalculateSchedules(dependencyEditor, (member, date) =>
                memberAvailabilityProvider?.GetEffectiveWorkTimeMinutes(projectId, member, date)
                ?? member.GetDefaultWorkTimeMinutes(date, holidays));
            // 逆算で入力済みの終了日時より前に延びるバーも表示領域に含める。
            var earliest = schedules.Where(s => s.HasSchedule)
                .Select(s => DateOnly.FromDateTime(s.StartDateTime))
                .Append(DateOnly.FromDateTime(DateTime.Today)).Min();
            var timelineStartDate = earliest == DateOnly.MinValue ? earliest : earliest.AddDays(-1);
            var dependencyOrder = schedules.Select((s, i) => (s.Node, i)).ToDictionary(x => x.Node, x => x.i);
            var result = new List<GanttTaskItemViewModel>();
            var index = 0;

            foreach (var schedule in SortSchedules(schedules.Where(item => displaySettings.IsTaskVisible(item.Node)), displaySettings.SelectedSortKey, dependencyOrder))
            {
                var left = schedule.HasSchedule ? CalculateLeft(timelineStartDate, schedule.StartDateTime, dayWidth) : 0.0;
                var scheduleWidth = schedule.HasSchedule
                    ? CalculateWidth(schedule.StartDateTime, schedule.EndDateTime, dayWidth)
                    : 0.0;
                var width = schedule.HasSchedule
                    ? Math.Max(1.0, scheduleWidth)
                    : 0.0;
                var task = new GanttTaskItemViewModel
                {
                    Node = schedule.Node,
                    AssigneeName = ResolveAssigneeName(dependencyEditor, schedule.Node.Detail.AssigneeMemberId),
                    AssigneeInitials = ResolveAssigneeInitials(dependencyEditor, schedule.Node.Detail.AssigneeMemberId),
                    StartDateTime = schedule.StartDateTime,
                    EndDateTime = schedule.EndDateTime,
                    HasWarning = schedule.HasWarning,
                    HasSchedule = schedule.HasSchedule,
                    ErrorText = schedule.ErrorText,
                    RowTop = index * rowHeight,
                    BarLeft = left,
                    BarWidth = width,
                    ScheduleBarWidth = scheduleWidth
                };

                if (schedule.HasSchedule)
                {
                    AddUnavailablePeriods(
                        task,
                        schedule,
                        projectId,
                        ResolveAssignee(dependencyEditor, schedule.Node.Detail.AssigneeMemberId),
                        memberAvailabilityProvider,
                        timelineStartDate,
                        dayWidth,
                        left,
                        holidays
                    );

                    foreach (var period in schedule.Node.Detail.NormalizedSuspensionPeriods)
                    {
                        var overlapStart = period.StartDateTime > schedule.StartDateTime ? period.StartDateTime : schedule.StartDateTime;
                        var overlapEnd = period.EndDateTime < schedule.EndDateTime ? period.EndDateTime : schedule.EndDateTime;
                        if (overlapStart < overlapEnd)
                        {
                            task.Suspensions.Add(
                                new GanttSuspensionItemViewModel(
                                    CalculateLeft(timelineStartDate, overlapStart, dayWidth) - left,
                                    Math.Max(2.0, CalculateWidth(overlapStart, overlapEnd, dayWidth))
                                )
                            );
                        }
                    }
                }

                result.Add(task);
                index++;
            }

            return (timelineStartDate, result);
        }

        /// <summary>
        /// 参加期間外と作業不可日の表示区間を追加する
        /// </summary>
        /// <param name="task">追加対象ガントタスク</param>
        /// <param name="schedule">予定期間</param>
        /// <param name="projectId">対象プロジェクトID</param>
        /// <param name="assignee">担当者</param>
        /// <param name="memberAvailabilityProvider">プロジェクト内メンバー稼働条件提供元</param>
        /// <param name="timelineStartDate">表示開始日</param>
        /// <param name="dayWidth">1日分の表示幅</param>
        /// <param name="barLeft">タスクバー左位置</param>
        /// <param name="specialHolidays">特別休日一覧</param>
        private static void AddUnavailablePeriods(
            GanttTaskItemViewModel task,
            GanttTaskSchedule schedule,
            Guid projectId,
            TeamMemberViewModel? assignee,
            IProjectMemberAvailabilityProvider? memberAvailabilityProvider,
            DateOnly timelineStartDate,
            double dayWidth,
            double barLeft,
            IReadOnlySet<DateOnly> specialHolidays
        )
        {
            if (assignee == null)
            {
                return;
            }

            var startDate = DateOnly.FromDateTime(schedule.StartDateTime.Date);
            var endDate = DateOnly.FromDateTime(schedule.EndDateTime.Date);
            for (var date = startDate; date <= endDate && date < DateOnly.MaxValue; date = date.AddDays(1))
            {
                var segmentStart = Max(schedule.StartDateTime, date.ToDateTime(TimeOnly.MinValue));
                var segmentEnd = Min(schedule.EndDateTime, date.AddDays(1).ToDateTime(TimeOnly.MinValue));
                if (segmentStart >= segmentEnd)
                {
                    continue;
                }

                if (memberAvailabilityProvider?.IsParticipating(projectId, assignee.MemberId, date) == false)
                {
                    task.OutOfParticipationPeriods.Add(CreateUnavailablePeriod(timelineStartDate, segmentStart, segmentEnd, dayWidth, barLeft));
                    continue;
                }

                var workMinutes = memberAvailabilityProvider?.GetEffectiveWorkTimeMinutes(projectId, assignee, date)
                                  ?? assignee.GetDefaultWorkTimeMinutes(date, specialHolidays);
                if (workMinutes <= 0)
                {
                    task.NonWorkingPeriods.Add(CreateUnavailablePeriod(timelineStartDate, segmentStart, segmentEnd, dayWidth, barLeft));
                }
            }
        }

        /// <summary>
        /// 稼働不可区間表示を生成する
        /// </summary>
        /// <param name="timelineStartDate">表示開始日</param>
        /// <param name="start">区間開始日時</param>
        /// <param name="end">区間終了日時</param>
        /// <param name="dayWidth">1日分の表示幅</param>
        /// <param name="barLeft">タスクバー左位置</param>
        /// <returns>稼働不可区間表示</returns>
        private static GanttUnavailablePeriodItemViewModel CreateUnavailablePeriod(
            DateOnly timelineStartDate,
            DateTime start,
            DateTime end,
            double dayWidth,
            double barLeft
        )
        {
            return new GanttUnavailablePeriodItemViewModel(
                CalculateLeft(timelineStartDate, start, dayWidth) - barLeft,
                Math.Max(2.0, CalculateWidth(start, end, dayWidth))
            );
        }

        private static List<GanttTaskSchedule> CalculateSchedules(
            DependencyEditorViewModel editor, Func<TeamMemberViewModel, DateOnly, int> workMinutes)
        {
            var nodes = editor.Nodes.Nodes.ToDictionary(n => n.NodeGuid);
            var owners = nodes.Values.SelectMany(n => n.AllPorts.Select(port => (port, n.NodeGuid)))
                .ToDictionary(pair => pair.port, pair => pair.NodeGuid);
            var links = editor.Connections.Connections.ToLookup(c => owners[c.ToPort], c => owners[c.FromPort]);
            var inputs = nodes.Values.Select(node =>
            {
                var detail = node.Detail;
                var member = ResolveAssignee(editor, detail.AssigneeMemberId);
                return new ScheduleInput(node.NodeGuid, detail.StartDateTime, detail.EndDateTime,
                    detail.WorkEstimateMinutes.GetValueOrDefault(), node.Status == TaskNodeViewModel.TaskStatus.Ready,
                    links[node.NodeGuid].ToArray(), detail.NormalizedSuspensionPeriods,
                    date => member == null ? 480 : workMinutes(member, date));
            });
            return ScheduleCalculator.Calculate(inputs, DateTime.Now).Select(pair =>
            {
                var node = nodes[pair.Key];
                var result = pair.Value;
                return result.Error == null
                    ? GanttTaskSchedule.CreateSchedule(node, result.Start, result.End,
                        node.Detail.StartDateTime == null && node.Detail.EndDateTime != null)
                    : GanttTaskSchedule.CreateError(node, result.Start, result.Error);
            }).ToList();
        }

        /// <summary>
        /// ガントチャート表示用予定を指定キーで並び替える
        /// </summary>
        /// <param name="schedules">予定一覧</param>
        /// <param name="sortKey">並び替えキー</param>
        /// <param name="dependencyOrder">依存順インデックス</param>
        /// <returns>並び替え済み予定一覧</returns>
        private static IEnumerable<GanttTaskSchedule> SortSchedules(
            IEnumerable<GanttTaskSchedule> schedules,
            GanttSortKey sortKey,
            IReadOnlyDictionary<TaskNodeViewModel, int> dependencyOrder
        )
        {
            return sortKey switch
            {
                GanttSortKey.TaskName => schedules
                    .OrderBy(item => item.Node.Detail.TaskName)
                    .ThenBy(item => dependencyOrder.GetValueOrDefault(item.Node, int.MaxValue)),
                GanttSortKey.StartDateTime => schedules
                    .OrderBy(item => item.HasSchedule ? item.StartDateTime : DateTime.MaxValue)
                    .ThenBy(item => item.Node.Detail.TaskName),
                GanttSortKey.EndDateTime => schedules
                    .OrderBy(item => item.HasSchedule ? item.EndDateTime : DateTime.MaxValue)
                    .ThenBy(item => item.Node.Detail.TaskName),
                _ => schedules
                    .OrderBy(item => dependencyOrder.GetValueOrDefault(item.Node, int.MaxValue))
                    .ThenBy(item => item.Node.Detail.TaskName)
            };
        }

        /// <summary>
        /// 担当者を解決する
        /// </summary>
        /// <param name="dependencyEditor">対象依存関係編集</param>
        /// <param name="memberId">担当者ID</param>
        /// <returns>担当者</returns>
        private static TeamMemberViewModel? ResolveAssignee(DependencyEditorViewModel dependencyEditor, Guid? memberId)
        {
            if (memberId == null || dependencyEditor.TeamMembers == null)
            {
                return null;
            }

            return dependencyEditor.TeamMembers.FirstOrDefault(member => member.MemberId == memberId.Value);
        }

        /// <summary>
        /// 担当者名を解決する
        /// </summary>
        /// <param name="dependencyEditor">対象依存関係編集</param>
        /// <param name="memberId">担当者ID</param>
        /// <returns>担当者名</returns>
        private static string ResolveAssigneeName(DependencyEditorViewModel dependencyEditor, Guid? memberId)
        {
            return ResolveAssignee(dependencyEditor, memberId)?.DisplayText ?? "(未担当)";
        }

        /// <summary>
        /// 担当者イニシャルを解決する
        /// </summary>
        /// <param name="dependencyEditor">対象依存関係編集</param>
        /// <param name="memberId">担当者ID</param>
        /// <returns>担当者イニシャル</returns>
        private static string ResolveAssigneeInitials(DependencyEditorViewModel dependencyEditor, Guid? memberId)
        {
            return ResolveAssignee(dependencyEditor, memberId)?.Initials ?? "";
        }

        /// <summary>
        /// 表示左位置を計算する
        /// </summary>
        /// <param name="timelineStartDate">表示開始日</param>
        /// <param name="dateTime">対象日時</param>
        /// <param name="dayWidth">1日分の表示幅</param>
        /// <returns>表示左位置</returns>
        private static double CalculateLeft(DateOnly timelineStartDate, DateTime dateTime, double dayWidth)
        {
            var days = (DateOnly.FromDateTime(dateTime.Date).DayNumber - timelineStartDate.DayNumber);
            return (days * dayWidth) + (dateTime.TimeOfDay.TotalMinutes / 1440.0 * dayWidth);
        }

        /// <summary>
        /// 表示幅を計算する
        /// </summary>
        /// <param name="start">開始日時</param>
        /// <param name="end">終了日時</param>
        /// <param name="dayWidth">1日分の表示幅</param>
        /// <returns>表示幅</returns>
        private static double CalculateWidth(DateTime start, DateTime end, double dayWidth)
        {
            return Math.Max(1.0, (end - start).TotalDays * dayWidth);
        }

        /// <summary>
        /// 遅い日時を取得する
        /// </summary>
        /// <param name="left">比較対象日時1</param>
        /// <param name="right">比較対象日時2</param>
        /// <returns>遅い日時</returns>
        private static DateTime Max(DateTime left, DateTime right)
        {
            return left >= right ? left : right;
        }

        /// <summary>
        /// 早い日時を取得する
        /// </summary>
        /// <param name="left">比較対象日時1</param>
        /// <param name="right">比較対象日時2</param>
        /// <returns>早い日時</returns>
        private static DateTime Min(DateTime left, DateTime right)
        {
            return left <= right ? left : right;
        }

        /// <summary>
        /// 内部算定済み予定
        /// </summary>
        private sealed record GanttTaskSchedule(
            TaskNodeViewModel Node,
            DateTime StartDateTime,
            DateTime EndDateTime,
            bool HasSchedule,
            bool HasWarning,
            string ErrorText
        )
        {
            /// <summary>
            /// 並び替え用日時
            /// </summary>
            public DateTime SortDateTime => HasSchedule ? StartDateTime : DateTime.MaxValue;

            /// <summary>
            /// 予定ありの算定結果を作成する
            /// </summary>
            /// <param name="node">対象ノード</param>
            /// <param name="start">開始日時</param>
            /// <param name="end">終了日時</param>
            /// <param name="isEndOnly">終了日時のみ設定されているか</param>
            /// <returns>算定結果</returns>
            public static GanttTaskSchedule CreateSchedule(TaskNodeViewModel node, DateTime start, DateTime end, bool isEndOnly)
            {
                return new GanttTaskSchedule(
                    node,
                    start,
                    end,
                    true,
                    isEndOnly,
                    isEndOnly ? "終了日時のみ設定されています" : ""
                );
            }

            /// <summary>
            /// 予定なしの算定結果を作成する
            /// </summary>
            /// <param name="node">対象ノード</param>
            /// <param name="baseDateTime">基準日時</param>
            /// <param name="errorText">エラー表示文字列</param>
            /// <returns>算定結果</returns>
            public static GanttTaskSchedule CreateError(TaskNodeViewModel node, DateTime baseDateTime, string errorText)
            {
                return new GanttTaskSchedule(
                    node,
                    baseDateTime,
                    baseDateTime,
                    false,
                    true,
                    errorText
                );
            }
        }
    }
}

/* --- End of file --- */
