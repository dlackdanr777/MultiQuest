using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace MultiQuest_Management;

/// <summary>
/// Mouse, Space and UI Automation IToggleProvider all reach OnToggle. The
/// one-way binding is the only writer of IsChecked. A refused request cannot
/// change just the visual state or leave a stale local dependency value.
/// </summary>
public sealed class ClassroomPicker : System.Windows.Controls.CheckBox
{
    public event RoutedEventHandler? SelectionRequested;

    protected override void OnToggle()
    {
        if (IsEnabled && !IsReadOnlyInput)
            SelectionRequested?.Invoke(this, new RoutedEventArgs());
    }

    private bool IsReadOnlyInput => IsThreeState || IsChecked is null;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // CheckBox's +/- shortcuts normally write IsChecked without calling OnToggle.
        if (e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract)
        {
            bool desired = e.Key is Key.OemPlus or Key.Add;
            e.Handled = true;
            if (IsChecked != desired && !e.IsRepeat) OnToggle();
            return;
        }
        base.OnKeyDown(e);
    }
}
