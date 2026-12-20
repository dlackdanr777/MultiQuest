using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

using MessageBox = System.Windows.MessageBox;

namespace MultiQuest_Management;

public partial class DeviceIdHistoryWindow : Window
{
    private readonly MainWindow _mainWindow;
    private readonly Device _device;
    private readonly ObservableCollection<AgentRegistrationHistoryEntry>
        _history = new();

    public DeviceIdHistoryWindow(
        MainWindow mainWindow,
        Device device)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        _device = device;
        HistoryGrid.ItemsSource = _history;
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        AgentRegistrationRecord? record =
            _mainWindow.AgentRegistry.Find(
                _device.AgentDeviceId);

        CurrentUserIdText.Text =
            string.IsNullOrWhiteSpace(record?.UserId)
                ? "(초기화/기본값)"
                : record.UserId;
        LastGoodUserIdText.Text =
            string.IsNullOrWhiteSpace(record?.LastGoodUserId)
                ? "(없음)"
                : record.LastGoodUserId;
        NewUserIdBox.Text =
            record?.LastGoodUserId ?? string.Empty;

        _history.Clear();
        foreach (AgentRegistrationHistoryEntry entry in
                 _mainWindow.GetAgentNameHistory(_device))
        {
            _history.Add(entry);
        }
    }

    private async void SaveCurrentId_Click(
        object sender,
        RoutedEventArgs e)
    {
        string name = NewUserIdBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(
                "ID를 입력하거나 명시적 초기화 버튼을 사용해 주세요.",
                "입력 확인",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        await ChangeIdAsync(
            name,
            "MANUAL_ADMINISTRATOR_CHANGE");
    }

    private async void ClearCurrentId_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (MessageBox.Show(
                "ID를 명시적으로 초기화하시겠습니까?\n" +
                "자동 복원은 수행되지 않습니다.",
                "ID 초기화",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) !=
            MessageBoxResult.Yes)
        {
            return;
        }

        await ChangeIdAsync(
            string.Empty,
            "MANUAL_EXPLICIT_CLEAR");
    }

    private async void RestoreSelected_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not
                AgentRegistrationHistoryEntry selected)
        {
            MessageBox.Show("복원할 이력을 선택해 주세요.");
            return;
        }

        string restoreName =
            !string.IsNullOrWhiteSpace(
                selected.NewUserId)
                ? selected.NewUserId
                : selected.PreviousUserId ?? string.Empty;

        if (string.IsNullOrWhiteSpace(restoreName))
        {
            MessageBox.Show("선택한 이력에는 복원 가능한 ID가 없습니다.");
            return;
        }

        await ChangeIdAsync(
            restoreName,
            "MANUAL_HISTORY_RESTORE");
    }

    private async Task ChangeIdAsync(
        string name,
        string reason)
    {
        try
        {
            await _mainWindow
                .SetDeviceNameFromAdministratorAsync(
                    _device,
                    name,
                    reason);
            RefreshHistory();
            MessageBox.Show("Agent에 ID 반영을 확인했습니다.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"ID 변경에 실패했습니다.\n{ex.Message}",
                "ID 변경 오류",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Close_Click(
        object sender,
        RoutedEventArgs e)
    {
        Close();
    }
}
