using MainApplication.ViewModels.ProjectModel;
using MainApplication.ViewModels.TeamModel;

namespace MainApplication.ViewModels;

// Transfer only transient UI state while both graphs are available, before
// replacing tabs can change the current selection through two-way bindings.
internal static class WorkspaceNavigation
{
    public static bool Restore(TeamProjectsViewModel previous, TeamSettingsViewModel previousSettings,
        TeamProjectsViewModel projects, TeamSettingsViewModel settings)
    {
        settings.SelectedMember = settings.Members.FirstOrDefault(m =>
            m.MemberId == previousSettings.SelectedMember?.MemberId);

        var byId = previous.Projects.ToDictionary(p => p.ProjectId);
        foreach (var project in projects.Projects)
            if (byId.TryGetValue(project.ProjectId, out var source))
                RestoreProject(source, project);

        var selected = projects.Projects.FirstOrDefault(p => p.ProjectId == previous.SelectedProject?.ProjectId);
        if (selected == null)
        {
            projects.SelectedTab = null;
            projects.SelectedProject = null;
            return false;
        }
        projects.SelectedTab = projects.Tabs.Single(t => t.Content == selected);
        return true;
    }

    private static void RestoreProject(ProjectViewModel source, ProjectViewModel project)
    {
        var editor = project.DependencyEditor;
        var old = source.DependencyEditor;
        editor.Zoom = old.Zoom;
        editor.Pan = old.Pan;
        var selected = old.Nodes.Nodes.Where(n => n.IsSelected).Select(n => n.NodeGuid).ToHashSet();
        editor.Nodes.UnselectNode();
        foreach (var node in editor.Nodes.Nodes)
        {
            if (node.NodeGuid == old.Nodes.SelectedNode?.NodeGuid)
                editor.Nodes.SelectNode(node);
            else if (selected.Contains(node.NodeGuid))
                node.IsSelected = true;
        }

        if (source.SelectedEditorTabIndex == 1)
        {
            project.SelectedEditorTabIndex = 1;
            project.SelectedTab = project.Tabs.Single(t => t.Content == project.GanttChart);
        }
        project.GanttChart.RestoreViewport(source.GanttChart);
    }
}
