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

        var restorePath = Path.Combine(folder, "restore-selection.json");
        var opener = new SchedulerViewModel();
        opener.TeamProjects.Projects.Single().ProjectName = "正式";
        Check(opener.SaveAs(restorePath), "restore selection fixture");
        var restoreDraft = opener.GetEditFilePathFor(restorePath);
        var restoreFormal = File.ReadAllText(restorePath);
        var restoreContents = restoreFormal.Replace("正式", "作業版");
        File.WriteAllText(restoreDraft, restoreContents);
        var formalTime = new DateTime(2025, 3, 4, 10, 0, 0);
        var draftTime = new DateTime(2025, 3, 4, 11, 0, 0);
        File.SetLastWriteTime(restorePath, formalTime);
        File.SetLastWriteTime(restoreDraft, draftTime);
        var inspection = opener.InspectOpen(restoreDraft);
        Check(inspection is { HasDraft: true } && inspection.FormalPath == restorePath &&
              inspection.DraftPath == restoreDraft && inspection.FormalLastWriteTime == formalTime &&
              inspection.DraftLastWriteTime == draftTime &&
              inspection.RestorePrompt.Contains("2025/03/04 10:00:00") &&
              inspection.RestorePrompt.Contains("2025/03/04 11:00:00") &&
              inspection.RestorePrompt.Contains("上書き") &&
              File.ReadAllText(restorePath) == restoreFormal && File.ReadAllText(restoreDraft) == restoreContents,
            "restore inspection resolves draft alias to distinct timestamps and explicit overwrite warning");
        var revision = inspection!.Revision;
        Check(opener.LoadFromFile(restoreDraft, true, revision) && opener.CurrentFilePath == restorePath &&
              opener.TeamProjects.Projects.Single().ProjectName == "作業版" && opener.IsDirty &&
              File.ReadAllText(restorePath) == restoreFormal && File.ReadAllText(restoreDraft) == restoreContents,
            "selecting draft alias restores work without changing either file");
        var reopened = opener.TeamProjects.Projects.Single();
        File.Delete(restoreDraft);
        Check(!opener.LoadFromFile(restorePath, true) &&
              ReferenceEquals(opener.TeamProjects.Projects.Single(), reopened) &&
              !File.Exists(restoreDraft) && File.ReadAllText(restorePath) == restoreFormal,
            "requested restore with missing draft does not silently load formal");
        File.WriteAllText(restoreDraft, restoreContents);
        var inspectedRevision = opener.InspectRevision(restoreDraft);
        File.WriteAllText(restoreDraft, restoreContents + " ");
        Check(!opener.LoadFromFile(restoreDraft, false, inspectedRevision) &&
              ReferenceEquals(opener.TeamProjects.Projects.Single(), reopened) &&
              File.ReadAllText(restoreDraft) == restoreContents + " ",
            "changed draft blocks previously confirmed discard");
        Check(opener.LoadFromFile(restoreDraft, false, opener.InspectRevision(restoreDraft)) &&
              opener.TeamProjects.Projects.Single().ProjectName == "正式" && !opener.IsDirty &&
              File.ReadAllText(restoreDraft) == restoreFormal && File.ReadAllText(restorePath) == restoreFormal,
            "explicit formal selection resets only draft");
        File.Delete(restoreDraft);
        var noDraft = opener.InspectOpen(restorePath);
        Check(noDraft is { HasDraft: false, DraftLastWriteTime: null } &&
              !File.Exists(restoreDraft) && File.ReadAllText(restorePath) == restoreFormal,
            "open inspection without draft is read-only");
        var orphan = Path.Combine(folder, "orphan.edit.json");
        File.WriteAllText(orphan, restoreContents);
        Check(opener.InspectOpen(orphan) == null && !opener.LoadFromFile(orphan, true) &&
              File.ReadAllText(orphan) == restoreContents && !File.Exists(Path.Combine(folder, "orphan.json")),
            "orphan draft is preserved and cannot be mistaken for formal file");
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
