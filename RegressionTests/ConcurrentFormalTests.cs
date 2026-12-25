using MainApplication.ViewModels;
using SchedulerCore.Infrastructure;
using System.IO;

internal static partial class Program
{
    private static void ConcurrentFormalTests(string folder)
    {
        var path = Path.Combine(folder, "concurrent-formal.json");
        var first = new SchedulerViewModel();
        first.TeamProjects.Projects.Single().ProjectName = "Initial";
        Check(first.SaveAs(path), "concurrent formal fixture saved");
        var second = new SchedulerViewModel();
        Check(second.LoadFromFile(path), "second editor opens common version");
        second.TeamProjects.Projects.Single().ProjectName = "Other editor saved";
        Check(second.Save(), "other editor saves new formal");
        second.DeleteEditFileIfClean();
        var edit = first.GetEditFilePathFor(path);
        var formal = File.ReadAllText(path);
        Check(!File.Exists(edit), "other editor removes clean draft");
        first.TeamProjects.Projects.Single().ProjectName = "Stale local change";
        first.RefreshDirtyStateAndAutoSave();
        Check(!File.Exists(edit) && File.ReadAllText(path) == formal && first.IsDirty &&
            first.TeamProjects.Projects.Single().ProjectName == "Stale local change" &&
            first.RequiresConflictRecovery &&
            first.StatusBar.Message.Contains("正式ファイル"), "stale autosave blocked without losing local or formal");
        Check(!first.Save() && File.ReadAllText(path) == formal && !File.Exists(edit),
            "stale manual save blocked without draft resurrection");
        var recovery = Path.Combine(folder, "concurrent-recovery.json");
        Check(first.SaveAs(recovery) && ProjectStore.Read(File.ReadAllText(recovery)).Projects.Single().ProjectName == "Stale local change" &&
            File.ReadAllText(path) == formal && !first.RequiresConflictRecovery, "save as protects both editors' versions");

        var deletion = Path.Combine(folder, "concurrent-deleted-draft.json");
        var vm = new SchedulerViewModel();
        Check(vm.SaveAs(deletion), "draft deletion fixture");
        var draft = vm.GetEditFilePathFor(deletion);
        File.Delete(draft);
        vm.TeamProjects.Projects.Single().ProjectName = "Local unsaved";
        vm.RefreshDirtyStateAndAutoSave();
        Check(!File.Exists(draft) && vm.IsDirty && vm.RequiresConflictRecovery && vm.StatusBar.Message.Contains("編集作業ファイル"),
            "externally deleted draft is not silently recreated");
        Check(vm.LoadFromFile(deletion) && !vm.RequiresConflictRecovery, "explicit reload recovers deleted draft");
        vm.DeleteEditFileIfClean();
        Check(!File.Exists(draft), "own clean draft deletion succeeds");
        vm.TeamProjects.Projects.Single().ProjectName = "New legitimate edit";
        vm.RefreshDirtyStateAndAutoSave();
        Check(File.Exists(draft) && ProjectStore.Read(File.ReadAllText(draft)).Projects.Single().ProjectName == "New legitimate edit",
            "own clean deletion may be followed by legitimate autosave");

        var race = Path.Combine(folder, "concurrent-dialog.json");
        var observed = new SchedulerViewModel();
        observed.TeamProjects.Projects.Single().ProjectName = "Initially shared";
        Check(observed.SaveAs(race), "dialog race fixture saved");
        var raceDraft = observed.GetEditFilePathFor(race);
        File.WriteAllText(raceDraft, File.ReadAllText(raceDraft).Replace("Initially shared", "AI draft"));
        observed.TeamProjects.Projects.Single().ProjectName = "Human edits";
        var aiDraft = File.ReadAllText(raceDraft);
        var newerFormal = File.ReadAllText(race).Replace("Initially shared", "External formal");
        observed.ConfirmExternalReload += _ =>
        {
            File.WriteAllText(race, newerFormal);
            return ExternalDecision.OverwriteDraft; // Keep the screen, but the formal base changed during the decision.
        };
        Check(!observed.CheckExternalChanges() && File.ReadAllText(raceDraft) == aiDraft &&
            File.ReadAllText(race) == newerFormal &&
            observed.TeamProjects.Projects.Single().ProjectName == "Human edits" && observed.RequiresConflictRecovery,
            "formal changed during conflict decision preserves both files and screen");
    }
}
