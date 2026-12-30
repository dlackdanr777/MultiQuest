using System.Windows;

namespace MultiQuest_Management;

public partial class ClassroomBar31G : System.Windows.Controls.UserControl
{
    public ClassroomBar31G() => InitializeComponent();

    private void Minimize(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is Window owner) SystemCommands.MinimizeWindow(owner);
    }

    private void OnSizePress31Z(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) e.Handled = true;
    }

    private void ToggleSize(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not Window owner) return;
        if (owner.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(owner);
        else SystemCommands.MaximizeWindow(owner);
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
