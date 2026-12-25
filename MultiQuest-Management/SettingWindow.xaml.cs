using System.Collections.ObjectModel;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;

using MessageBox = System.Windows.MessageBox;

namespace MultiQuest_Management
{
    public partial class SettingWindow : Window
    {
        private readonly SettingsService _service;
        private readonly ObservableCollection<Device> _devices;
        private readonly MainWindow _mainWindow;
        public SettingsViewModel VM { get; }

        public SettingWindow(
            MainWindow mainWindow,
            SettingsService service,
            ObservableCollection<Device> devices)
        {
            InitializeComponent();
            _mainWindow = mainWindow;
            _service = service;
            _devices = devices;
            VM = new SettingsViewModel(service, devices);
            DataContext = VM;
        }

        private void Add_Click(object sender, RoutedEventArgs e) => VM.AddEmpty();
        private void Remove_Click(object sender, RoutedEventArgs e) => VM.RemoveSelected();
        private void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "모든 시리얼 항목을 삭제하시겠습니까?",
                "전체 삭제 확인",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
                VM.ClearAll();
        }
        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!VM.ValidateNoDuplicateKeys())
            {
                MessageBox.Show("중복 키가 있습니다.", "검증 오류", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var requestedNameBySerial = VM.Items
                .Where(x =>
                    !string.IsNullOrWhiteSpace(x.Key))
                .ToDictionary(
                    x => x.Key.Trim(),
                    x => x.Value?.Trim() ?? string.Empty,
                    StringComparer.Ordinal);

            var pendingAgentChanges = _devices
                .Where(device =>
                    AgentIdentity.IsTrustedSerial(
                        device.Serial) &&
                    AgentIdentity.IsValidDeviceId(
                        device.AgentDeviceId) &&
                    requestedNameBySerial.TryGetValue(
                        device.Serial,
                        out _))
                .Select(device =>
                {
                    AgentRegistrationRecord? record =
                        _mainWindow.AgentRegistry.Find(
                            device.AgentDeviceId);
                    string verifiedName =
                        record?.UserId ??
                        record?.LastGoodUserId ??
                        string.Empty;
                    string requestedName =
                        requestedNameBySerial[device.Serial];

                    return (
                        Device: device,
                        RequestedName: requestedName,
                        VerifiedName: verifiedName);
                })
                .Where(x =>
                    !string.Equals(
                        x.VerifiedName,
                        x.RequestedName,
                        StringComparison.Ordinal))
                .ToArray();

            _service.ReplaceAll(VM.Items);
            _service.Save();

            try
            {
                foreach (var change in pendingAgentChanges)
                {
                    await _mainWindow
                        .SetDeviceNameFromAdministratorAsync(
                            change.Device,
                            change.RequestedName,
                            "SETTINGS_SAVE");
                }

                MessageBox.Show("저장 및 Agent 반영을 완료했습니다.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"설정 파일은 저장되었지만 Agent ID 반영에 실패했습니다.\n" +
                    ex.Message,
                    "ID 반영 오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        // “연결된 시리얼로 행 추가” 버튼
        private void AddFromDevices_Click(object sender, RoutedEventArgs e) => VM.AddRowsForConnectedDevices();

        // “시리얼 목록 새로고침” 버튼
        private void RefreshSerials_Click(object sender, RoutedEventArgs e) => VM.RefreshSerials();

        private bool _exporting;

        private async void ExportRegistry_Click(object sender, RoutedEventArgs e)
        {
            if (_exporting)
                return;
            _exporting = true;
            ExportRegistryButton.IsEnabled = false;
            ExportNotice.Text = "저장 위치 확인 중…";
            bool test = IntegrationTestRuntime.IsEnabled;
            try
            {
                string? selected = null;
                if (!test)
                {
                    var dialog = new Microsoft.Win32.SaveFileDialog
                    {
                        Filter = "MultiQuest 등록 파일 (*.json)|*.json",
                        DefaultExt = ".json",
                        FileName = $"multiquest-registry-{DateTime.Now:yyyyMMdd-HHmmss}.json",
                        OverwritePrompt = true
                    };
                    if (dialog.ShowDialog(this) != true)
                    {
                        ExportNotice.Text = "내보내기를 취소했습니다.";
                        return;
                    }
                    selected = dialog.FileName;
                }

                ExportNotice.Text = "등록 정보 저장 중…";
                AgentNameRecoveryStore store = _mainWindow.AgentRegistry;
                string? root = test ? IntegrationTestRuntime.DataRoot : null;
                string path = await Task.Run(() => RegistryExport.SaveAsync(store, root, selected));
                ExportNotice.Text = $"저장 완료 · {path}";
                if (test)
                    Console.WriteLine($"MQ_REGISTRY_EXPORT_OK {System.IO.Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                ExportNotice.Text = test
                    ? $"시험 내보내기 실패 · {ex.GetType().Name}"
                    : $"내보내기에 실패했습니다. {ex.Message}";
                if (test)
                    Console.Error.WriteLine($"MQ_REGISTRY_EXPORT_FAILED {ex.GetType().Name}");
            }
            finally
            {
                _exporting = false;
                ExportRegistryButton.IsEnabled = true;
            }
        }

        private async void ImportRegistry_Click(
            object sender,
            RoutedEventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "MultiQuest 등록 파일 (*.json)|*.json",
                Multiselect = false,
                CheckFileExists = true
            };

            if (dialog.ShowDialog() !=
                    System.Windows.Forms.DialogResult.OK)
            {
                return;
            }

            try
            {
                AgentRegistrationImportPreview preview =
                    await _mainWindow.AgentRegistry
                        .PreviewImportAsync(dialog.FileName);

                string summary =
                    $"신규 등록: {preview.NewRegistrations}\n" +
                    $"기존 일치: {preview.ExistingMatches}\n" +
                    $"이름/등록 충돌: {preview.NameConflicts}\n" +
                    $"고유 ID 중복: {preview.DeviceIdConflicts}\n" +
                    $"잘못된 데이터: {preview.InvalidEntries}\n" +
                    $"변경 이력: {preview.IncomingHistoryEntries}\n\n" +
                    "신규 유효 항목만 추가하며 기존 충돌 데이터는 변경하지 않습니다.";

                if (MessageBox.Show(
                        summary,
                        "등록 정보 가져오기",
                        MessageBoxButton.OKCancel,
                        MessageBoxImage.Information) !=
                    MessageBoxResult.OK)
                {
                    return;
                }

                await _mainWindow.AgentRegistry
                    .ImportAsync(dialog.FileName);
                MessageBox.Show(
                    "가져오기를 완료했습니다. 기존 충돌 항목은 유지했습니다.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"가져오기에 실패했습니다. 기존 등록은 유지됩니다.\n" +
                    ex.Message,
                    "가져오기 오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async void RestoreRegistryBackup_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "최근 정상 등록 백업으로 복원하시겠습니까?\n" +
                    "현재 정상 데이터는 복원 전에 자동 백업됩니다.",
                    "백업 복원",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) !=
                MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                await _mainWindow.AgentRegistry
                    .RestoreLatestBackupAsync();
                MessageBox.Show("최근 정상 백업을 복원했습니다.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"백업 복원에 실패했습니다.\n{ex.Message}",
                    "백업 오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}
