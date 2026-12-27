using System.Collections.ObjectModel;
using System.Collections.Generic;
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
        private bool _saving;
        private bool _closed;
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
            Closed += (_, _) => _closed = true;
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
            if (_saving || _closed) return;
            if (!GridSettings.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true) ||
                !GridSettings.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true) ||
                !VM.ValidateNoDuplicateKeys())
            {
                MessageBox.Show(this, "입력값과 중복된 시리얼 번호를 확인하세요.", "저장 확인",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _saving = true;
            SettingsBody.IsEnabled = false;
            bool saved = false;
            try
            {
                // ReplaceAll and Save both publish Changed synchronously. Freeze the identity
                // and compare with the last verified Agent name BEFORE changing PC labels.
                var entries = VM.Items.Where(item => !string.IsNullOrWhiteSpace(item.Key))
                    .Select(item => new KeyValueItem
                    {
                        Key = item.Key.Trim(),
                        Value = item.Value?.Trim() ?? string.Empty
                    }).ToArray();
                var oldMapping = _service.Snapshot();
                var pending = new List<(ClassroomTarget Target, string Serial, string Requested, bool Cleared)>();
                int unchanged = 0, excluded = 0, preservedClear = 0;
                foreach (var entry in entries)
                {
                    var target = ResolveRegistration(entry.Key);
                    if (target == null)
                    {
                        excluded++;
                        continue;
                    }

                    var record = _mainWindow.AgentRegistry.Find(target.Id);
                    bool cleared = target.Row.ObservedNameCleared || record?.NameExplicitlyCleared == true;
                    // An unrelated PC settings save must not undo an explicit reset on the headset.
                    if (cleared && entry.Value.Length > 0 &&
                        oldMapping.TryGetValue(entry.Key, out var oldName) &&
                        string.Equals(oldName?.Trim(), entry.Value, StringComparison.Ordinal))
                    {
                        preservedClear++;
                        continue;
                    }
                    string verified = cleared ? string.Empty :
                        record?.UserId ?? record?.LastGoodUserId ?? string.Empty;
                    if (string.Equals(verified, entry.Value, StringComparison.Ordinal))
                    {
                        unchanged++;
                        continue;
                    }
                    pending.Add((target, entry.Key, entry.Value, cleared));
                }

                var previous = _service.Items.ToArray();
                try
                {
                    _service.ReplaceAll(entries);
                    _service.Save();
                    saved = true;
                }
                catch
                {
                    // Restore the in-memory mapping. A failed write is never reported as saved.
                    _service.ReplaceAll(previous);
                    throw;
                }

                int success = 0, failed = 0;
                foreach (var change in pending)
                {
                    if (_closed || Dispatcher.HasShutdownStarted) return;
                    if (_mainWindow.ClassroomCommandsBlocked ||
                        !RegistrationStillMatches(change.Target, change.Serial) ||
                        (!change.Cleared && change.Target.Row.ObservedNameCleared))
                    {
                        excluded++;
                        continue;
                    }
                    try
                    {
                        await _mainWindow.SetDeviceNameFromAdministratorAsync(
                            change.Target.Row, change.Requested, "SETTINGS_SAVE");
                        if (_closed || Dispatcher.HasShutdownStarted) return;
                        if (RegistrationStillMatches(change.Target, change.Serial))
                            success++;
                        else
                            failed++; // Could not attribute the result to this registration.
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        System.Diagnostics.Debug.WriteLine($"[Settings] ID update failed ({ex.GetType().Name})");
                    }
                }

                if (_closed || Dispatcher.HasShutdownStarted) return;
                int attempted = success + failed;
                string lead = attempted == 0
                    ? "PC에만 저장했습니다. 기기에 변경 요청을 보내지 않았습니다."
                    : "PC에 저장했습니다.";
                string summary = $"{lead}\n\n등록 {entries.Length}건 · Agent 반영 대상 {attempted}대\n" +
                    $"반영 확인 {success}대 · 실패 또는 미확인 {failed}대\n변경 없음 {unchanged}건 · 제외 {excluded}건";
                if (preservedClear > 0)
                    summary += $"\n직접 초기화한 ID {preservedClear}건을 유지했습니다. 복원하려면 ID 이력을 여세요.";
                if (excluded > 0)
                    summary += "\n연결 상태와 시리얼 번호, 기기 ID를 확인하세요.";
                if (failed > 0)
                    summary += "\n실패 또는 미확인 기기의 ID를 다시 확인하세요.";
                MessageBox.Show(this, summary, "등록 저장 결과", MessageBoxButton.OK,
                    failed + excluded > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                if (!_closed && !Dispatcher.HasShutdownStarted)
                    MessageBox.Show(this,
                        saved ? "PC에는 저장했지만 기기별 반영 결과를 확인할 수 없습니다." :
                            "PC 저장을 확인할 수 없습니다. 기기에는 명령을 보내지 않았습니다.",
                        "저장 확인 필요", MessageBoxButton.OK, MessageBoxImage.Error);
                System.Diagnostics.Debug.WriteLine($"[Settings] Save failed ({ex.GetType().Name})");
            }
            finally
            {
                _saving = false;
                if (!_closed) SettingsBody.IsEnabled = true;
            }
        }

        private ClassroomTarget? ResolveRegistration(string serial)
        {
            if (!AgentIdentity.IsTrustedSerial(serial)) return null;
            var matches = _devices.Where(d => string.Equals(d.Serial, serial, StringComparison.Ordinal))
                .Take(2).ToArray();
            return matches.Length == 1 ? ClassroomTarget.Capture(matches[0], _devices) : null;
        }

        private bool RegistrationStillMatches(ClassroomTarget target, string serial) =>
            target.IsCurrent(_devices) && ReferenceEquals(ResolveRegistration(serial)?.Row, target.Row);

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
