using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using MonitorScreen = System.Windows.Forms.Screen;

namespace MultiQuest_Management;

// Keep the native VideoView in its existing visual tree. Hide the HWND itself
// when no safe live source is available. A WPF overlay cannot cover HWND airspace.
public sealed class PresentationVideoVisibility : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length != 10 || values[0] is not bool presenting) return Visibility.Hidden;
        if (!presenting) return values[5] is true || values[4] is true
            ? Visibility.Hidden : Visibility.Visible;
        bool ready = values[1] is LibVLCSharp.Shared.MediaPlayer &&
            string.Equals((values[2] as string)?.Trim(), "RUNNING", StringComparison.OrdinalIgnoreCase) &&
            values[3] is true && values[4] is false && values[5] is false &&
            !string.IsNullOrWhiteSpace(values[6] as string) &&
            !string.IsNullOrWhiteSpace(values[7] as string) &&
            values[8] is DeviceWindow win && win.IdentityUnchanged && values[9] is true;
        return ready ? Visibility.Visible : Visibility.Hidden;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public partial class DeviceWindow
{
    public bool IsPresenting { get; private set; }
    private bool _adjustingPresentation;
    private WindowState _priorWindowState;
    private Rect _priorBounds;
    private WindowStyle _priorStyle;
    private ResizeMode _priorResizeMode;
    private bool _swallowRelease;

    private void ChooseOne436(object sender, RoutedEventArgs e)
    {
        if (IsPresenting || IsClosingOrClosed || HasActiveCommand) return;
        bool open = TeacherControls.Visibility != Visibility.Visible;
        if (open && !CanUseDetail())
        {
            SetWindowStatus("기기 연결과 ID를 먼저 확인하세요.");
            return;
        }
        TeacherColumn.Width = new GridLength(open ? 310 : 0);
        TeacherControls.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        LaunchOne436.Content = open ? "앱 목록 접기" : "▷  개별 실행";
        if (open) DeviceAppsTabButton.Focus();
        else LaunchOne436.Focus();
    }

    private void DeviceInfo436(object sender, RoutedEventArgs e)
    {
        if (IsPresenting) return;
        DeviceHelpRow436.Visibility = Visibility.Collapsed;
        DeviceInfoRow436.Visibility = DeviceInfoRow436.IsVisible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DeviceHelp436(object sender, RoutedEventArgs e)
    {
        if (IsPresenting) return;
        DeviceInfoRow436.Visibility = Visibility.Collapsed;
        DeviceHelpRow436.Visibility = DeviceHelpRow436.IsVisible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CloseOne436(object sender, RoutedEventArgs e)
    {
        if (!IsPresenting && !IsClosingOrClosed) Close();
    }

    private void Presentation_Click(object sender, RoutedEventArgs e) => BeginPresentation();

    private void Presentation_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!IsPresenting && e.Key == Key.Escape && TeacherControls.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            ChooseOne436(sender, e);
            return;
        }
        if (e.Key == Key.F11 || (IsPresenting && e.Key == Key.Escape))
        {
            e.Handled = true;
            _swallowRelease = true;
            if (e.IsRepeat || _adjustingPresentation) return;
            if (IsPresenting) EndPresentation();
            else BeginPresentation();
            return;
        }
        if (IsPresenting && e.Key != Key.System) e.Handled = true;
    }

    private void Presentation_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_swallowRelease && (e.Key == Key.F11 || e.Key == Key.Escape))
        {
            _swallowRelease = false;
            e.Handled = true;
        }
        else if (IsPresenting && e.Key != Key.System) e.Handled = true;
    }

    private Rect MonitorBounds(bool full)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var target = HwndSource.FromHwnd(hwnd)?.CompositionTarget;
        if (target is null) return SystemParameters.WorkArea;
        var monitor = MonitorScreen.FromHandle(hwnd);
        var px = full ? monitor.Bounds : monitor.WorkingArea;
        var dip = target.TransformFromDevice;
        return new Rect(dip.Transform(new System.Windows.Point(px.Left, px.Top)),
            dip.Transform(new System.Windows.Point(px.Right, px.Bottom)));
    }

    private void FitTeacherWindow(object sender, RoutedEventArgs e)
    {
        if (!IsPresenting && WindowState == WindowState.Normal)
            ApplyPresentationBounds(new Rect(Left, Top, ActualWidth, ActualHeight), MonitorBounds(false));
    }

    private void ApplyPresentationBounds(Rect requested, Rect limit)
    {
        if (limit.IsEmpty || limit.Width <= 0 || limit.Height <= 0) return;
        if (requested.IsEmpty || !double.IsFinite(requested.X + requested.Y) ||
            requested.Width <= 0 || requested.Height <= 0) requested = limit;
        Width = Math.Min(requested.Width, limit.Width);
        Height = Math.Min(requested.Height, limit.Height);
        Left = Math.Max(limit.Left, Math.Min(requested.Left, limit.Right - Width));
        Top = Math.Max(limit.Top, Math.Min(requested.Top, limit.Bottom - Height));
    }

    private void Presentation_DpiChanged(object sender, System.Windows.DpiChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (IsClosingOrClosed || !IsLoaded || _adjustingPresentation || WindowState != WindowState.Normal) return;
            var screen = MonitorBounds(IsPresenting);
            ApplyPresentationBounds(IsPresenting ? screen : new Rect(Left, Top, Width, Height), screen);
        }));
    }

    private void SetTeacherVisibility(bool teacher)
    {
        foreach (var item in new FrameworkElement[] { TeacherCaption31G, TeacherHeader, TeacherHelp, TeacherFooter436, StatusOverlay })
        {
            if (teacher)
            {
                item.ClearValue(IsEnabledProperty);
                item.ClearValue(VisibilityProperty);
            }
            else
            {
                item.IsEnabled = false;
                item.Visibility = Visibility.Collapsed;
            }
        }
        PresentationFallback.Visibility = teacher ? Visibility.Collapsed : Visibility.Visible;
        if (teacher)
        {
            TeacherColumn.Width = _teacherWidth;
            TeacherControls.Visibility = _teacherWidth.Value > 0 ? Visibility.Visible : Visibility.Collapsed;
            MirrorArea.Margin = _teacherMargin;
            MirrorFrame.ClearValue(System.Windows.Controls.Border.PaddingProperty);
            MirrorFrame.ClearValue(System.Windows.Controls.Border.BorderThicknessProperty);
            MirrorFrame.ClearValue(System.Windows.Controls.Border.BackgroundProperty);
        }
        else
        {
            _teacherWidth = TeacherColumn.Width;
            TeacherControls.Visibility = Visibility.Collapsed;
            _teacherMargin = MirrorArea.Margin;
            TeacherColumn.Width = new GridLength(0);
            MirrorArea.Margin = new Thickness(0);
            MirrorFrame.Padding = MirrorFrame.BorderThickness = new Thickness(0);
            MirrorFrame.Background = System.Windows.Media.Brushes.Black;
        }
    }

    private System.Windows.Shell.WindowChrome? _normalChrome31G;
    private GridLength _teacherWidth;
    private Thickness _teacherMargin;

    internal bool BeginPresentation()
    {
        if (IsPresenting) return true;
        if (_adjustingPresentation || !IsLoaded || IsClosingOrClosed || HasActiveCommand ||
            !IdentityUnchanged || !CurrentDevice.InViewer ||
            WindowState == WindowState.Minimized) return false;
        _adjustingPresentation = true;
        try
        {
            var screen = MonitorBounds(true);
            _priorWindowState = WindowState;
            _priorBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            _priorStyle = WindowStyle;
            _priorResizeMode = ResizeMode;
            IsPresenting = true;
            OnPropertyChanged(nameof(IsPresenting));
            _normalChrome31G = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
            SetTeacherVisibility(false);
            PART_MirrorHost.Focus();
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome {
                CaptionHeight=0, ResizeBorderThickness=new Thickness(0), GlassFrameThickness=new Thickness(0),
                CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false
            });
            ApplyPresentationBounds(screen, screen);
            return true;
        }
        finally { _adjustingPresentation = false; }
    }

    internal void EndPresentation()
    {
        if (!IsPresenting || _adjustingPresentation || IsClosingOrClosed) return;
        _adjustingPresentation = true;
        try
        {
            var area = MonitorBounds(false);
            WindowState = WindowState.Normal;
            ResizeMode = _priorResizeMode;
            WindowStyle = _priorStyle;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this,_normalChrome31G);
            _normalChrome31G=null;
            ApplyPresentationBounds(_priorBounds, area);
            WindowState = _priorWindowState;
            SetTeacherVisibility(true);
            IsPresenting = false;
            OnPropertyChanged(nameof(IsPresenting));
            PresentButton.Focus();
        }
        finally { _adjustingPresentation = false; }
    }
}
