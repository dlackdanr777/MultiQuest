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
    }

    private void Copy_Click(
        object sender,
        RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DetailTextBox.Text);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"복사하지 못했습니다.\n{ex.Message}",
                "연결 상세 정보",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Close_Click(
        object sender,
        RoutedEventArgs e) =>
        Close();
}
