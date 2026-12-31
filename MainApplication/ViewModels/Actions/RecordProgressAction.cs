using MainApplication.ViewModels.Core;
using MainApplication.ViewModels.ProjectModel;
using SchedulerCore.Models.SaveData;

namespace MainApplication.ViewModels.Actions;

internal sealed class RecordProgressAction(TaskDetailViewModel detail, IReadOnlyList<ProgressEntry> after)
    : IUndoableAction
{
    private readonly IReadOnlyList<ProgressEntry>? before = detail.ProgressHistory;
    public string ActionType => "RecordProgress";
    public string Description { get; } = $"進捗を記録　{detail.TaskName}";
    public void Undo() => detail.ProgressHistory = before;
    public void Redo() => detail.ProgressHistory = after;
}
