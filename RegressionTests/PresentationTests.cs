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

        vm.SelectedTab = vm.Tabs[2];
        var view = new MainApplication.Views.ProgressOverviewView { DataContext = vm.Overview };
        var size = new Size(1230, 570);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        var tables = Descendants(view).OfType<DataGrid>().ToList();
        Check(tables.Count == 2 && tables[0].Items.Count == 3 && tables.All(t => t.IsReadOnly),
            "WPF overview has two read-only grids");
        var texts = Descendants(tables[0]).OfType<TextBlock>().Select(t => t.Text).ToArray();
        Check(texts.Contains("未記録") && texts.Contains("0%") && texts.Contains("60%") &&
              texts.Contains("センサー交換"), "WPF overview labels zero, unrecorded and latest remaining work");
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
