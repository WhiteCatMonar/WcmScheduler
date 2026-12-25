using MainApplication.ViewModels.Core;
using SchedulerCore.Application;
using SchedulerCore.Models.SaveData;
using System.Windows.Input;

namespace MainApplication.ViewModels;

public sealed class ProgressOverviewViewModel : ViewModelBase
{
    private readonly Func<RootSaveDataModel> snapshot;
    private RootSaveDataModel data = new();
    private DateTime asOf;
    private ProjectSummary? selectedProject;
    private OverviewTask? selectedTask;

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
        BeginEntryCommand = new RelayCommand(() =>
        {
            if (IsBrowsing && SelectedProject is { } project && SelectedTask is { } task)
                Editor = createEditor(project, task.Item, () =>
                {
                    Editor = null;
                    Refresh();
                });
        }, () => IsBrowsing && SelectedTask != null && SelectedProject != null);
        RefreshCommand = new RelayCommand(Refresh);
        OpenProjectCommand = new RelayCommand(() =>
        {
            if (SelectedProject is { } project) navigate(project.ProjectId, null);
        }, () => SelectedProject != null);
        OpenTaskCommand = new RelayCommand(() =>
        {
            if (SelectedProject is { } project && SelectedTask is { } task)
                navigate(project.ProjectId, Guid.Parse(task.Item.TaskId));
        }, () => SelectedProject != null && SelectedTask != null);
    }

    public ICommand RefreshCommand { get; }
    public ICommand OpenProjectCommand { get; }
    public ICommand OpenTaskCommand { get; }
    public DateTime AsOf => asOf;
    public IReadOnlyList<ProjectSummary> Projects { get; private set; } = [];
    public IReadOnlyList<OverviewTask> Tasks { get; private set; } = [];

    public ProjectSummary? SelectedProject
    {
        get => selectedProject;
        set
        {
            if (!SetProperty(ref selectedProject, value)) return;
            SelectedTask = null;
            Tasks = value == null ? [] : ProjectProgress.Describe(data, value.ProjectId, asOf).Tasks
                .Select(item => new OverviewTask(item)).ToList();
            OnPropertyChangedA(nameof(Tasks));
            SelectedTask = Tasks.FirstOrDefault(t => t.Item.TaskId == value?.LatestVerification?.TaskId)
                ?? Tasks.FirstOrDefault();
        }
    }

    public OverviewTask? SelectedTask
    {
        get => selectedTask;
        set => SetProperty(ref selectedTask, value);
    }

    internal void StartFromTask(Guid projectId, Guid taskId, Action back)
    {
        bool resume = Editor != null;
        if (!resume)
        {
            SelectedProject = Projects.FirstOrDefault(p => p.ProjectId == projectId);
            SelectedTask = Tasks.FirstOrDefault(t => Guid.Parse(t.Item.TaskId) == taskId);
            BeginEntryCommand.Execute(null);
        }
        Editor?.SetReturn(back, resume);
    }

    internal void ResetForFile()
    {
        Editor?.ClearReturn();
        Editor?.CancelCommand.Execute(null);
        Refresh(selectDefault: true);
    }

    public void Refresh() => Refresh(selectDefault: Projects.Count == 0);

    private void Refresh(bool selectDefault)
    {
        var projectId = SelectedProject?.ProjectId;
        var taskId = SelectedTask?.Item.TaskId;
        SelectedProject = null;
        data = snapshot();
        asOf = DateTime.Now;
        Projects = ProjectProgress.Summary(data, asOf).Projects;
        OnPropertyChangedA(nameof(AsOf));
        OnPropertyChangedA(nameof(Projects));
        SelectedProject = selectDefault ? Projects.FirstOrDefault() :
            Projects.FirstOrDefault(p => p.ProjectId == projectId);
        if (!selectDefault)
            SelectedTask = Guid.TryParse(taskId, out var id)
                ? Tasks.FirstOrDefault(t => Guid.Parse(t.Item.TaskId) == id) : null;
    }
}

public sealed record OverviewTask(TaskSummary Item)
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
