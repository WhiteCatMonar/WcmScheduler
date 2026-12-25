using MainApplication;
using MainApplication.ViewModels.Core;
using MainApplication.Views.ProjectEditor.Sidebar;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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

        var initial = ThemeManager.CurrentTheme;
        try
        {
            foreach (var name in new[] { "Dark", "Light" })
            {
                ThemeManager.ApplyTheme(ThemeManager.LoadedThemes.Single(t => t.Name == name), saveAsLastTheme: false);
                CheckProgressColors(task, name, "60%", "記録元", "Fixture suite", "再測定");
                CheckProgressColors(project.DependencyEditor.Nodes.Nodes[1], name, "検証記録はまだありません。");
            }
        }
        finally
        {
            ThemeManager.ApplyTheme(initial, saveAsLastTheme: false);
        }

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

    private static void CheckProgressColors(object task, string theme, params string[] fragments)
    {
        var control = new TaskDetailControl { DataContext = task };
        control.Measure(new Size(390, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));
        control.UpdateLayout();
        var expected = ((SolidColorBrush)control.FindResource("WindowTextBrush")).Color;
        var labels = Descendants(control).OfType<TextBlock>().ToList();
        foreach (var text in fragments.Prepend("検証済み進捗・次の作業"))
        {
            var block = labels.Single(t => new TextRange(t.ContentStart, t.ContentEnd).Text.Contains(text));
            Check(block.Foreground is SolidColorBrush brush && brush.Color == expected,
                $"{theme} task progress {text}: {block.Foreground} expected {expected}");
        }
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
