using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Input;

namespace MultiQuest_Management;

internal static class NoticeService31Z
{
    internal static MessageBoxResult Show(string text, string caption = "MultiQuest",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None,
        MessageBoxResult fallback = MessageBoxResult.None) =>
        Show(null, text, caption, buttons, image, fallback);

    internal static MessageBoxResult Show(Window? owner, string text, string caption = "MultiQuest",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None,
        MessageBoxResult fallback = MessageBoxResult.None, string[]? checks=null)
    {
        string[] labels={"미러링 연결","시스템 UI","패스스루"};
        var app = System.Windows.Application.Current;
        if (app == null || !app.Dispatcher.CheckAccess() || app.Dispatcher.HasShutdownStarted ||
            SystemParameters.HighContrast || buttons is not (MessageBoxButton.OK or MessageBoxButton.YesNo))
        {
            if(checks is {Length:3})text=string.Join("\n",labels.Zip(checks,(a,b)=>a+"  "+b))+"\n\n"+text;
            return owner == null
                ? System.Windows.MessageBox.Show(text, caption, buttons, image, fallback)
                : System.Windows.MessageBox.Show(owner, text, caption, buttons, image, fallback);
        }
        owner ??= app.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? app.MainWindow;
        var dialog = new Notice31Z { Title = caption };
        if (owner?.IsVisible == true)
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if(checks is {Length:3})
        {
            dialog.Checks.Visibility=Visibility.Visible;
            for(int i=0;i<3;i++)
            {
                var row=new System.Windows.Controls.DockPanel{Margin=new Thickness(0,7,0,7)};
                row.Children.Add(new System.Windows.Controls.TextBlock{Text=labels[i]});
                var ink=checks[i] is "최근 영상 수신" or "닫힘" or "켜짐" or "수업 앱 실행 중"
                    ? System.Windows.Media.Brushes.Turquoise:System.Windows.Media.Brushes.Wheat;
                row.Children.Add(new System.Windows.Controls.TextBlock{Text=checks[i],Foreground=ink,
                    FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Right,TextWrapping=TextWrapping.Wrap});
                dialog.Checks.Children.Add(row);
            }
        }
        return dialog.Present(text, buttons, image, fallback);
    }
}

public partial class Notice31Z : Window
{
    private MessageBoxResult _answer;

    public Notice31Z()
    {
        InitializeComponent();
    }

    internal MessageBoxResult Present(string text, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult fallback)
    {
        bool ask = buttons == MessageBoxButton.YesNo;
        bool preferYes = ask && fallback == MessageBoxResult.Yes;
        _answer = ask ? (preferYes ? MessageBoxResult.Yes : MessageBoxResult.No) : MessageBoxResult.OK;
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        string Label(string ko, string en, string fr) => language switch { "ko" => ko, "fr" => fr, _ => en };
        Dismiss.ToolTip = Label("닫기", "Close", "Fermer");
        System.Windows.Automation.AutomationProperties.SetName(Dismiss, Dismiss.ToolTip.ToString()!);
        Detail.Text = text;
        Body.MaxHeight = System.Math.Max(100, SystemParameters.WorkArea.Height * 0.5);
        Width = System.Math.Min(Width, SystemParameters.WorkArea.Width * 0.92);
        if (image is MessageBoxImage.Error or MessageBoxImage.Warning)
            Detail.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255,210,148));
        Negative.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        Negative.Content = Label("아니요", "No", "Non");
        Positive.Content = ask ? Label("예", "Yes", "Oui") : Label("확인", "OK", "OK");
        Positive.IsDefault = !ask || preferYes;
        Negative.IsDefault = ask && !preferYes;
        Loaded += (_, _) => (Positive.IsDefault ? Positive : Negative).Focus();
        ShowDialog();
        return _answer;
    }

    private void AcceptNotice(object sender, RoutedEventArgs e)
    {
        _answer = Negative.Visibility == Visibility.Visible ? MessageBoxResult.Yes : MessageBoxResult.OK;
        Close();
    }

    private void CancelNotice(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, Negative))
            _answer = MessageBoxResult.No;
        Close();
    }

    private void OnDialogKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void MoveTitle(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && !Dismiss.IsMouseOver)
            DragMove();
    }
}
