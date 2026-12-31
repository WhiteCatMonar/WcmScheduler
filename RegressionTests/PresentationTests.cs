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
                CheckWarningContrast(name);
            }
        }
        finally
        {
            ThemeManager.ApplyTheme(initial, saveAsLastTheme: false);
        }

        CheckExistingThemePreserved();
        CheckGanttNavigation();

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

    private static void CheckGanttNavigation()
    {
        var scheduler = new MainApplication.ViewModels.SchedulerViewModel();
        var project = scheduler.TeamProjects.Projects.Single();
        var today = DateTime.Today;
        for (var index = 0; index < 20; index++)
        {
            project.DependencyEditor.Nodes.AddNode();
            var node = project.DependencyEditor.Nodes.Nodes.Last();
            node.Detail.TaskName = "架空タスク " + index;
            node.Detail.StartDateTime = today.AddDays(index - 10);
            node.Detail.EndDateTime = today.AddDays(index - 9);
        }
        var chart = project.GanttChart;
        chart.Refresh();
        var view = new MainApplication.Views.ProjectEditor.GanttChart.GanttChartView { DataContext = chart };
        foreach (var width in new[] { 620.0, 940.0 })
        {
            var size = new Size(width, 480);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            var viewport = (Border)view.FindName("ChartBodyViewport");
            var header = (Border)view.FindName("ChartHeaderViewport");
            var rows = (Border)view.FindName("TaskRowsViewport");
            static Rect Bounds(FrameworkElement element, Visual root) =>
                element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
            var buttons = Descendants(view).OfType<Button>().Where(b =>
                b.Content is string label && (label == "追加" || label == "今日へ")).ToArray();
            Check(buttons.Length >= 2 && buttons.All(b => Bounds(b, view).Right <= width && b.ActualWidth >= 35),
                $"Gantt member filter controls fit available width {width}");
            Check(viewport.ActualWidth >= 200 && viewport.ActualHeight >= 120 &&
                  Math.Abs(viewport.ActualWidth - header.ActualWidth) <= 1 &&
                  Math.Abs(viewport.ActualHeight - rows.ActualHeight) <= 1,
                $"Gantt aligned scroll viewports width {width}");
        }
        var horizontal = (System.Windows.Controls.Primitives.ScrollBar?)view.FindName("HorizontalChartScrollBar");
        var vertical = (System.Windows.Controls.Primitives.ScrollBar?)view.FindName("VerticalChartScrollBar");
        Check(horizontal != null && vertical != null && horizontal.Focusable && vertical.Focusable &&
              horizontal.IsEnabled && vertical.IsEnabled && horizontal.IsTabStop && vertical.IsTabStop,
            "Gantt exposes independently focusable scroll controls");
        var focusVisual = view.FindResource("ChartScrollFocusVisual");
        Check(ReferenceEquals(horizontal!.FocusVisualStyle, focusVisual) &&
              ReferenceEquals(vertical!.FocusVisualStyle, focusVisual),
            "Gantt scrollbars show a shared keyboard focus indicator");
        horizontal!.SetCurrentValue(System.Windows.Controls.Primitives.RangeBase.ValueProperty, 90.0);
        vertical!.SetCurrentValue(System.Windows.Controls.Primitives.RangeBase.ValueProperty, 96.0);
        Check(chart.HorizontalOffset == 90 && chart.VerticalOffset == 96 &&
              chart.ChartTranslateX == -90 && chart.ChartTranslateY == -96,
            "Gantt scroll controls update the shared viewport offsets");
        var todayButton = (Button)view.FindName("ScrollToTodayButton");
        Check(todayButton.IsTabStop && todayButton.Command.CanExecute(null), "Gantt today action is keyboard accessible");
        todayButton.Command.Execute(null);
        Check(chart.HorizontalOffset == Math.Min(chart.TodayHorizontalOffset, chart.MaxHorizontalOffset) &&
              chart.VerticalOffset == 96, "Gantt today action preserves vertical position");
        Check(horizontal.Value == chart.HorizontalOffset && vertical.Value == chart.VerticalOffset,
            "Gantt shared viewport offsets update both scroll controls");
        var headerCanvas = (Canvas)((Border)view.FindName("ChartHeaderViewport")).Child;
        var bodyCanvas = (Canvas)((Border)view.FindName("ChartBodyViewport")).Child;
        var rowsCanvas = (Canvas)((Border)view.FindName("TaskRowsViewport")).Child;
        Check(((TranslateTransform)headerCanvas.RenderTransform).X == -chart.HorizontalOffset &&
              ((TranslateTransform)bodyCanvas.RenderTransform).X == -chart.HorizontalOffset &&
              ((TranslateTransform)bodyCanvas.RenderTransform).Y == -96 &&
              ((TranslateTransform)rowsCanvas.RenderTransform).Y == -96,
            "Gantt header and fixed task rows translate with body");

        var assigneeChips = (ScrollViewer)view.FindName("AssigneeFilterScroll");
        var collaboratorChips = (ScrollViewer)view.FindName("CollaboratorFilterScroll");
        var chartBody = (Border)view.FindName("ChartBodyViewport");
        void Layout(double width)
        {
            var size = new Size(width, 480);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
        }

        var filters = chart.DisplaySettings;
        try
        {
            for (var i = 0; i < 12; i++)
                scheduler.TeamSettings.Members.Add(new() { PrimaryName = "架空メンバー番号 " + i });
            chart.Refresh();
            Layout(620);
            var emptyHeight = chartBody.ActualHeight;
            Check(assigneeChips.Visibility == Visibility.Collapsed &&
                  collaboratorChips.Visibility == Visibility.Collapsed,
                "Gantt unselected member filter lists do not reserve space");
            for (var i = 0; i < 8; i++)
            {
                filters.SelectedAssigneeFilterCandidate = filters.AvailableAssigneeFilterItems.First();
                filters.AddAssigneeFilterCommand.Execute(null);
            }
            view.Measure(new Size(620, 480));
            view.Arrange(new Rect(0, 0, 620, 480));
            view.UpdateLayout();
            var chips = (ScrollViewer)view.FindName("AssigneeFilterScroll");
            Check(filters.SelectedAssigneeFilterItems.Count == 8 && chips.ViewportWidth >= 200 &&
                  chips.ExtentWidth > chips.ViewportWidth,
                "Gantt eight selected members remain list-scrollable at narrow width");
            Check(assigneeChips.Visibility == Visibility.Visible &&
                  collaboratorChips.Visibility == Visibility.Collapsed,
                "Gantt member filter lists expand independently");
            filters.SelectedCollaboratorFilterCandidate = filters.AvailableCollaboratorFilterItems.First();
            filters.AddCollaboratorFilterCommand.Execute(null);
            Layout(620);
            Check(collaboratorChips.Visibility == Visibility.Visible &&
                  emptyHeight - chartBody.ActualHeight >= 40,
                "Gantt selected filters expand and unselected filters reclaim chart height");
            var removal = Descendants(chips).OfType<Button>().First(b => b.Content is string label && label == "削除");
            var id = ((MainApplication.ViewModels.GanttChartModel.GanttMemberFilterItemViewModel)removal.CommandParameter).MemberId;
            Check(removal.Command != null && removal.Command.CanExecute(removal.CommandParameter), "Gantt filter chip exposes removal");
            removal.Command!.Execute(removal.CommandParameter);
            Check(filters.SelectedAssigneeFilterItems.Count == 7 && filters.SelectedAssigneeFilterItems.All(m => m.MemberId != id),
                "Gantt filter chip removes only that member");
            filters.ClearFiltersCommand.Execute(null);
            Layout(620);
            Check(assigneeChips.Visibility == Visibility.Collapsed &&
                  collaboratorChips.Visibility == Visibility.Collapsed &&
                  Math.Abs(chartBody.ActualHeight - emptyHeight) <= 1,
                "Gantt clearing member filters restores the empty chart height");
        }
        finally
        {
            filters.ClearFiltersCommand.Execute(null);
        }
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

    private static void CheckWarningContrast(string theme)
    {
        var resources = Application.Current.Resources;
        Color ColorOf(string key) => ((SolidColorBrush)resources[key]).Color;
        var gantt = ColorOf("GanttWarningTextBrush");
        var status = ColorOf("StatusBarWarningTextBrush");
        foreach (var backgroundKey in new[] { "GanttRowHeaderBackgroundBrush", "HistorySelectedBackgroundBrush" })
            Check(Contrast(gantt, ColorOf(backgroundKey)) >= 4.5,
                $"{theme} Gantt warning text contrast against {backgroundKey}");
        Check(Contrast(status, ColorOf("StatusBarBackgroundBrush")) >= 4.5,
            $"{theme} status warning text contrast");
    }

    private static double Contrast(Color foreground, Color background)
    {
        static double Linear(byte component)
        {
            var srgb = component / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color color) =>
            0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

        if (foreground.A != 255 || background.A != 255)
            throw new InvalidOperationException("Default theme contrast requires opaque colors");

        var first = Luminance(foreground);
        var second = Luminance(background);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static void CheckExistingThemePreserved()
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Themes", "Light.json");
        var original = System.IO.File.ReadAllBytes(path);
        try
        {
            var custom = System.IO.File.ReadAllText(path).Replace("#FF805400", "#FF4382A0");
            Check(custom.Contains("#FF4382A0"), "custom theme fixture uses a distinct warning color");
            System.IO.File.WriteAllText(path, custom);
            var expected = System.IO.File.ReadAllBytes(path);
            ThemeManager.ExtractDefaultThemes();
            Check(System.IO.File.ReadAllBytes(path).SequenceEqual(expected),
                "default extraction preserves existing custom warning color");
        }
        finally
        {
            System.IO.File.WriteAllBytes(path, original);
        }

        var fallback = new MainApplication.Models.Settings.ThemeSettingModel().Colors;
        var light = ThemeManager.LoadedThemes.Single(t => t.Name == "Light").Colors;
        Check(fallback["gantt-warning-text"] == light["gantt-warning-text"] &&
              fallback["status-bar-warning-text"] == light["status-bar-warning-text"],
            "fallback and default light warning colors agree");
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
