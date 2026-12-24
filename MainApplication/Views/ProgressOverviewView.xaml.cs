using System.Windows.Controls;

namespace MainApplication.Views;

public partial class ProgressOverviewView : UserControl
{
    public ProgressOverviewView() => InitializeComponent();

    private void RevealSelection(object sender, SelectionChangedEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is { } item)
            grid.ScrollIntoView(item);
    }
}
