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

    public ProgressOverviewViewModel(Func<RootSaveDataModel> snapshot, Action<Guid, Guid?> navigate)
    {
        this.snapshot = snapshot;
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

    public void Refresh()
    {
        var projectId = SelectedProject?.ProjectId;
        var taskId = SelectedTask?.Item.TaskId;
        SelectedProject = null;
        data = snapshot();
        asOf = DateTime.Now;
        Projects = ProjectProgress.Summary(data, asOf).Projects;
        OnPropertyChangedA(nameof(AsOf));
        OnPropertyChangedA(nameof(Projects));
        SelectedProject = Projects.FirstOrDefault(p => p.ProjectId == projectId) ?? Projects.FirstOrDefault();
        SelectedTask = Tasks.FirstOrDefault(t => t.Item.TaskId == taskId) ?? SelectedTask;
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
