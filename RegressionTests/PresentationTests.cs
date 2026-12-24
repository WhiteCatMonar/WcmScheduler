using MainApplication;
using MainApplication.ViewModels.Core;
using MainApplication.Views.ProjectEditor.Sidebar;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal static partial class Program
{
    private static void PresentationTests(string path)
    {
        var app = new App();
        app.InitializeComponent();
        ThemeManager.ExtractDefaultThemes();
        ThemeManager.LoadThemes();
        var window = new MainWindow();
        var vm = window.SchedulerVM;
        Check(vm.LoadFromFile(path, restoreEditFile: true), "WPF main window loads workspace");
        var project = vm.TeamProjects.Projects[1];
        vm.TeamProjects.SelectedTab = vm.TeamProjects.Tabs[1];
        var task = project.DependencyEditor.Nodes.Nodes.First();
        project.DependencyEditor.Nodes.SelectNode(task);
        var control = new TaskDetailControl { DataContext = task };
        control.Measure(new Size(390, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));
        control.UpdateLayout();
        var labels = Descendants(control).OfType<TextBlock>().Select(t => t.Text).ToList();
        Check(labels.Any(t => t.Contains("Fixture suite")) && labels.Any(t => t.Contains("再測定")),
            "WPF task details render evidence and next steps");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }
}
