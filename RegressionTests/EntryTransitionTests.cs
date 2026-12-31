using MainApplication.ViewModels;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.IO;

internal static partial class Program
{
    private static void EntryTransitionTests(string folder)
    {
        var project = Guid.NewGuid();
        var task = Guid.NewGuid();
        string Snapshot(Guid id, string name)
        {
            var root = new RootSaveDataModel();
            ProjectChanges.AddProject(root, project, "入力保護");
            ProjectChanges.AddTask(root, project, id, name);
            return new JsonSerializerService().Serialize(root);
        }

        var path = Path.Combine(folder, "pending.json");
        var other = Path.Combine(folder, "replacement.json");
        var draft = ProjectStore.EditPath(path);
        File.WriteAllText(path, Snapshot(task, "対象"));
        File.WriteAllText(other, Snapshot(task, "別ファイル"));
        var vm = new SchedulerViewModel();
        vm.ConfirmExternalReload += _ => ExternalDecision.AcceptExternal;
        Check(vm.LoadFromFile(path), "entry transitions fixture");
        var overview = vm.Overview;
        ProgressEntryEditorViewModel Start()
        {
            vm.SelectedTab = vm.Tabs[2];
            overview.BeginEntryCommand.Execute(null);
            return overview.Editor!;
        }

        var pending = Start();
        Check(vm.PrepareToLeave(_ => throw new Exception("untouched form prompted")),
            "initial timestamp alone needs no close confirmation");
        pending.VerifiedAt = "2024/01/02 12:00:00 +00:00";
        vm.SelectedTab = vm.Tabs[0];
        Check(!vm.PrepareToLeave(_ => PendingEntryChoice.ContinueEditing) &&
            vm.SelectedTab == vm.Tabs[2] && overview.Editor == pending && !vm.IsDirty,
            "cancel close returns to timestamp-only draft without data changes");
        pending.Evidence = "未記録の根拠";
        Check(!vm.PrepareToLeave(_ => PendingEntryChoice.Record) && pending.PercentError != null &&
            overview.Editor == pending && !vm.IsDirty, "invalid record prevents close");
        Check(vm.Save() && overview.Editor == pending && pending.Evidence == "未記録の根拠" &&
            ProjectStore.Read(File.ReadAllText(path)).Projects.Single().TaskEditor.Nodes.Single()
                .Details.ProgressHistory == null, "save excludes pending entry and retains text");
        Check(!vm.LoadFromFile(other) && overview.Editor == pending, "unapproved file switch blocked");
        Check(vm.PrepareToLeave(_ => PendingEntryChoice.Discard) && overview.Editor == pending,
            "discard deferred until switch succeeds even when later dialog cancels");
        Check(!vm.LoadFromFile(other, expectedDraftRevision: "stale", discardOnSuccess: pending) &&
            overview.Editor == pending && vm.CurrentFilePath == path, "revision mismatch keeps editor");
        File.WriteAllText(other, "{}");
        Check(!vm.LoadFromFile(other, discardOnSuccess: pending) && overview.Editor == pending &&
            pending.Evidence == "未記録の根拠", "failed parse preserves pending input");
        File.WriteAllText(other, Snapshot(task, "別ファイル"));
        Check(vm.PrepareToLeave(_ => PendingEntryChoice.Discard) &&
            vm.LoadFromFile(other, discardOnSuccess: pending) && overview.Editor == null &&
            overview.SelectedTask?.Item.Name == "別ファイル", "successful switch retires editor even with identical IDs");
        var fresh = Start();
        pending.CancelCommand.Execute(null);
        Check(overview.Editor == fresh && !fresh.HasInput, "old command cannot close new editor");
        Check(vm.LoadFromFile(path) && overview.Editor == null, "untouched editor closed on switch");

        pending = Start();
        pending.Percent = "32";
        pending.Evidence = "単体試験";
        pending.Remaining = "結合試験";
        pending.VerifiedAt = "2024/01/02 12:00:00 +00:00";
        File.WriteAllText(draft, Snapshot(Guid.NewGuid(), "対象"));
        Check(vm.CheckExternalChanges() && pending.RequiresReview &&
            !pending.ConfirmCommand.CanExecute(null), "external replacement disables submit");
        pending.ReviewCommand.Execute(null);
        Check(pending.RequiresReview && pending.Error != null && !vm.PrepareToLeave(_ => PendingEntryChoice.Record)
            && overview.Editor == pending, "same name with wrong ID never receives input");
        File.WriteAllText(draft, Snapshot(task, "改名後"));
        Check(vm.CheckExternalChanges(), "accept replacement restoring original ID");
        pending.ReviewCommand.Execute(null);
        Check(!pending.RequiresReview && pending.Target.Contains("改名後") && pending.Percent == "32" &&
            pending.Evidence == "単体試験" && pending.Remaining == "結合試験" &&
            pending.VerifiedAt == "2024/01/02 12:00:00 +00:00" && overview.SelectedTask?.Item.Progress == null,
            "explicit reselection preserves raw fields without recording");
        Check(vm.PrepareToLeave(_ => PendingEntryChoice.Record) && overview.Editor == null && vm.IsDirty &&
            overview.SelectedTask?.Item.Progress is { Percent: 32, Source: "GUI" } &&
            ProjectStore.Read(File.ReadAllText(path)).Projects.Single().TaskEditor.Nodes.Single()
                .Details.ProgressHistory == null, "record on close enters normal dirty flow without formal save");
        Check(vm.Save() && vm.LoadFromFile(path) && overview.SelectedTask?.Item.History?.Length == 1,
            "explicit save after close confirmation persists exactly one entry");

        pending = Start();
        pending.Evidence = "追加の証跡";
        pending.Percent = "100";
        File.WriteAllText(draft, Snapshot(task, "確認中に更新"));
        Check(!vm.PrepareToLeave(_ => PendingEntryChoice.Record) && pending.RequiresReview &&
            overview.Editor == pending && pending.Evidence == "追加の証跡" &&
            overview.SelectedTask?.Item.Progress == null, "external adoption during close interrupts recording");
        Check(vm.PrepareToLeave(_ => PendingEntryChoice.Discard) &&
            overview.SelectedTask?.Item.Progress == null, "discard on exit never commits the pending record");
    }
}
