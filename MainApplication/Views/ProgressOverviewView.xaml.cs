using MainApplication.ViewModels;
using System.Windows.Controls;
using System.Windows.Input;

namespace MainApplication.Views;

public partial class ProgressOverviewView : UserControl
{
    public ProgressOverviewView() => InitializeComponent();

    // Keyboard focus alone does not change the recording target after filtering.
    // Require an explicit selection of the focused task cell.
    private void SelectFocusedTask(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.Space or Key.Enter) ||
            sender is not DataGrid grid || e.OriginalSource is not DataGridCell cell ||
            cell.DataContext is not OverviewTask task || !grid.Items.Contains(task))
            return;

        grid.SetCurrentValue(DataGrid.SelectedItemProperty, task);
        CommandManager.InvalidateRequerySuggested();
        e.Handled = true;
    }

    private void RevealSelection(object sender, SelectionChangedEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is { } item)
            grid.ScrollIntoView(item);
    }
}
