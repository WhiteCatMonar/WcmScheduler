using MainApplication.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MainApplication.Views;

public partial class ProgressEntryForm : UserControl
{
    public ProgressEntryForm() => InitializeComponent();

    private void FocusFirstField(object sender, RoutedEventArgs e) => Percent.Focus();

    // Handle the shortcut before a multiline text box consumes Enter.
    private void HandleSubmit(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control ||
            DataContext is not ProgressEntryEditorViewModel editor)
            return;
        e.Handled = true;
        if (!e.IsRepeat) editor.ConfirmCommand.Execute(null);
    }
}
