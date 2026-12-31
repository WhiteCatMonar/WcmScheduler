using MainApplication.ViewModels.Core;
using SchedulerCore.Application;
using SchedulerCore.Domain;
using SchedulerCore.Models.SaveData;
using System.Windows.Input;

namespace MainApplication.ViewModels;

public sealed record FilterChoice<T>(string Label, T? Value) where T : struct;

public sealed class ProgressOverviewViewModel : ViewModelBase
{
    private readonly Func<RootSaveDataModel> snapshot;
    private TaskSearch? search;
    private ProjectSummary? selectedProject;
    private OverviewTask? selectedTask;
    private (Guid Project, Guid Task)? preferred;
    private bool refreshing;
    private bool allProjects;
    private string query = "";
    private FilterChoice<VerificationFilter> verification;
    private FilterChoice<TaskState> schedule;

    public IReadOnlyList<FilterChoice<VerificationFilter>> Verifications { get; } =
    [
        new("確認状況・すべて", null), new("未記録", VerificationFilter.Unrecorded),
        new("記録あり・100%未満", VerificationFilter.Partial), new("検証100%", VerificationFilter.Verified)
    ];
    public IReadOnlyList<FilterChoice<TaskState>> Schedules { get; } =
    [
        new("予定・すべて", null), new("着手可", TaskState.Ready), new("進行中", TaskState.InProgress),
        new("保留", TaskState.Pending), new("完了", TaskState.Done)
    ];

    public bool AllProjects
    {
        get => allProjects;
        set { if (SetProperty(ref allProjects, value)) Filter(); }
    }
    public string Query
    {
        get => query;
        set { if (SetProperty(ref query, value)) Filter(); }
    }
    public FilterChoice<VerificationFilter> Verification
    {
        get => verification;
        set { if (value != null && SetProperty(ref verification, value)) Filter(); }
    }
    public FilterChoice<TaskState> Schedule
    {
        get => schedule;
        set { if (value != null && SetProperty(ref schedule, value)) Filter(); }
    }
    public string ResultLabel => !AllProjects && SelectedProject == null ? "プロジェクトを選択してください" :
        $"{(AllProjects ? "全プロジェクト" : "選択プロジェクト")}　{Tasks.Count}件";
    public string SelectionLabel => SelectedTask == null ?
        (Tasks.Count == 0 ? "該当するタスクはありません。" : "操作するタスクを選択してください。") :
        $"{SelectedTask.ProjectName} / {SelectedTask.Item.Name}　{SelectedTask.Item.TaskId}";

    private ProgressEntryEditorViewModel? editor;
    public ProgressEntryEditorViewModel? Editor
    {
        get => editor;
        private set => SetProperty(ref editor, value, [nameof(IsBrowsing)]);
    }
    public bool IsBrowsing => Editor == null;
    public ICommand BeginEntryCommand { get; }

    public ProgressOverviewViewModel(Func<RootSaveDataModel> snapshot, Action<Guid, Guid?> navigate,
        Func<ProjectSummary, TaskSummary, Action, ProgressEntryEditorViewModel> createEditor)
    {
        this.snapshot = snapshot;
        verification = Verifications[0];
        schedule = Schedules[0];
        ClearCommand = new RelayCommand(ClearFilters);
        BeginEntryCommand = new RelayCommand(() =>
        {
            if (!IsBrowsing || SelectedTask is not { } task) return;
            var project = Projects.Single(p => p.ProjectId == task.ProjectId);
            Editor = createEditor(project, task.Item, () =>
            {
                Editor = null;
                Refresh();
            });
        }, () => IsBrowsing && SelectedTask != null);
        RefreshCommand = new RelayCommand(Refresh);
        OpenProjectCommand = new RelayCommand(() =>
        {
            if (SelectedProject is { } project) navigate(project.ProjectId, null);
        }, () => SelectedProject != null);
        OpenTaskCommand = new RelayCommand(() =>
        {
            if (SelectedTask is { } task) navigate(task.ProjectId, Guid.Parse(task.Item.TaskId));
        }, () => SelectedTask != null);
    }

    public ICommand ClearCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand OpenProjectCommand { get; }
    public ICommand OpenTaskCommand { get; }
    public DateTime AsOf { get; private set; }
    public IReadOnlyList<ProjectSummary> Projects { get; private set; } = [];
    public IReadOnlyList<OverviewTask> Tasks { get; private set; } = [];

    public ProjectSummary? SelectedProject
    {
        get => selectedProject;
        set
        {
            if (!SetProperty(ref selectedProject, value) || refreshing || AllProjects) return;
            preferred = null;
            Filter(selectDefault: true);
        }
    }

    public OverviewTask? SelectedTask
    {
        get => selectedTask;
        set
        {
            if (value != null && !Tasks.Contains(value)) return;
            if (!SetProperty(ref selectedTask, value, [nameof(SelectionLabel)])) return;
            if (value != null) preferred = (value.ProjectId, Guid.Parse(value.Item.TaskId));
        }
    }

    private void Filter(bool selectDefault = false)
    {
        if (refreshing || search == null) return;
        var criteria = new TaskQuery(AllProjects ? null : SelectedProject?.ProjectId,
            Query, Verification.Value, Schedule.Value);
        var previous = preferred;
        SelectedTask = null;
        Tasks = !AllProjects && SelectedProject == null ? [] :
            search.Find(criteria).Select(m => new OverviewTask(m.ProjectId, m.ProjectName, m.Item)).ToArray();
        OnPropertyChangedA(nameof(Tasks));
        OnPropertyChangedA(nameof(ResultLabel));
        OnPropertyChangedA(nameof(SelectionLabel));

        // A hidden selection remains a bookmark, never an actionable fallback.
        if (previous is { } key)
            SelectedTask = Tasks.FirstOrDefault(t => t.ProjectId == key.Project && Guid.Parse(t.Item.TaskId) == key.Task);
        else if (selectDefault && string.IsNullOrWhiteSpace(Query) && Verification.Value == null && Schedule.Value == null)
            SelectedTask = Tasks.FirstOrDefault(t => t.Item.TaskId == SelectedProject?.LatestVerification?.TaskId)
                ?? Tasks.FirstOrDefault();
    }

    private void ClearFilters()
    {
        Query = "";
        Verification = Verifications[0];
        Schedule = Schedules[0];
    }

    internal OverviewTask? RevealTask(Guid projectId, Guid taskId)
    {
        SelectedProject = Projects.FirstOrDefault(p => p.ProjectId == projectId);
        if (SelectedProject == null) return null;
        OverviewTask? Find() => Tasks.FirstOrDefault(t => t.ProjectId == projectId && Guid.Parse(t.Item.TaskId) == taskId);
        if (Find() == null) ClearFilters();
        return SelectedTask = Find();
    }

    internal void StartFromTask(Guid projectId, Guid taskId, Action back)
    {
        bool resume = Editor != null;
        if (!resume && RevealTask(projectId, taskId) != null)
            BeginEntryCommand.Execute(null);
        Editor?.SetReturn(back, resume);
    }

    internal void ResetForFile()
    {
        Editor?.ClearReturn();
        Editor?.CancelCommand.Execute(null);
        AllProjects = false;
        ClearFilters();
        preferred = null;
        Refresh(selectDefault: true);
    }

    public void Refresh() => Refresh(selectDefault: Projects.Count == 0);

    private void Refresh(bool selectDefault)
    {
        var projectId = SelectedProject?.ProjectId;
        var data = snapshot();
        AsOf = DateTime.Now;
        search = new TaskSearch(data, AsOf);
        refreshing = true;
        try
        {
            SelectedProject = null;
            Projects = ProjectProgress.Summary(data, AsOf).Projects;
            OnPropertyChangedA(nameof(AsOf));
            OnPropertyChangedA(nameof(Projects));
            SelectedProject = selectDefault ? Projects.FirstOrDefault() :
                Projects.FirstOrDefault(p => p.ProjectId == projectId);
        }
        finally { refreshing = false; }
        Filter(selectDefault);
    }
}

public sealed record OverviewTask(Guid ProjectId, string? ProjectName, TaskSummary Item)
{
    public string Status => Item.Status switch
    {
        "Ready" => "着手可",
        "InProgress" => "進行中",
        "Pending" => "保留",
        "Done" => "完了",
        _ => Item.Status
    };
}
