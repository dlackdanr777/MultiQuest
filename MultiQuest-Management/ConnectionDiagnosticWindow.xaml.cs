using System;
using System.Windows;
using Clipboard = System.Windows.Clipboard;
using MessageBox = System.Windows.MessageBox;

namespace MultiQuest_Management;

public partial class ConnectionDiagnosticWindow : Window
{
    private readonly Device _device;

    public ConnectionDiagnosticWindow(Device device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        InitializeComponent();
        ConnectionDiagnosticSnapshot diagnostic =
            _device.ConnectionDiagnostic.Snapshot;
        TitleText.Text =
            string.IsNullOrWhiteSpace(diagnostic.Title)
                ? $"{_device.Name} 연결 상세 정보"
                : diagnostic.Title;
        GuidanceText.Text = string.IsNullOrWhiteSpace(
            diagnostic.Guidance)
                ? "현재 연결 상태가 정상입니다."
                : diagnostic.Guidance;
        DetailTextBox.Text =
            ConnectionDiagnosticPolicy.BuildDetailText(
                _device,
                maskDeviceId: true);
        var status = device.LastAgentStatus;
        var meter = status?.EncoderCadence;
        if (status != null && meter?.Generation is long generation &&
            generation == status.StreamGeneration && meter.Width > 0 && meter.Height > 0 &&
            meter.TargetFps > 0 && meter.Bitrate > 0)
        {
            var fps = meter.OutputFps?.ToString("0.0") ?? "N/A";
            DetailTextBox.Text += Environment.NewLine +
                $"인코더 적용값 {meter.Width}×{meter.Height} · 목표 {meter.TargetFps} fps · {meter.Bitrate / 1000} kbps" +
                Environment.NewLine + $"최근 출력 {fps} fps · 마지막 새 영상 {status.FrameAgeMs?.ToString() ?? "N/A"} ms 전";
        }
        else DetailTextBox.Text += Environment.NewLine + "인코더 적용값 미확인";
    }

    private async void Copy_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || !button.IsEnabled) return;
        button.IsEnabled = false;
        string text = DetailTextBox.Text;
        try
        {
            for (int attempt = 0; attempt < 5 && IsVisible; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    button.Content = "복사 완료";
                    button.ToolTip = null;
                    return;
                }
                catch (Exception error) when (error.HResult == unchecked((int)0x800401D0) && attempt < 4)
                {
                    await System.Threading.Tasks.Task.Delay(50 << attempt);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Debug.WriteLine($"Copy HRESULT {error.HResult:X8}");
                    DetailTextBox.Focus();
                    DetailTextBox.SelectAll();
                    button.Content = "다시 복사";
                    button.ToolTip = "복사하지 못했어요. 잠시 후 다시 누르거나 Ctrl+C를 눌러 주세요.";
                    return;
                }
            }
        }
        finally { button.IsEnabled = true; }
    }

    private void Close_Click(
        object sender,
        RoutedEventArgs e) =>
        Close();
}
