using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private readonly SemaphoreSlim _classWakeGate31M = new(4, 4);
    private readonly Dictionary<string, SessionTarget31M> _classTargets31M =
        new(StringComparer.OrdinalIgnoreCase);
    private ClassroomSession31M? _classSession31M;
    private CancellationTokenSource? _classSessionCancellation31M;
    private DispatcherTimer? _classSessionTimer31M;
    private bool _classSessionTicking31M;

    private void InstallClassSession31M()
    {
        _classSessionTimer31M = new(
            DispatcherPriority.Background,
            Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _classSessionTimer31M.Tick += async (_, _) =>
        {
            if (_classSessionTicking31M || _isShuttingDown)
                return;
            _classSessionTicking31M = true;
            try
            {
                await UpdateClassSession31MAsync();
            }
            catch (OperationCanceledException)
                when (_isShuttingDown)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[ClassSession31M] " + ex.GetType().Name);
            }
            finally
            {
                _classSessionTicking31M = false;
            }
        };
        _classSessionTimer31M.Start();
        Closed += (_, _) =>
        {
            _classSessionTimer31M?.Stop();
            EndClassSession31M("window_closed");
        };
        UpdateClassSessionButton31M();
    }

    private void ClassSession31M_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_isShuttingDown)
            return;
        if (_classSession31M?.IsOpen == true)
        {
            if (!IntegrationTestRuntime.IsEnabled &&
                System.Windows.MessageBox.Show(
                    this,
                    "수업 준비 세션을 종료할까요?\n기기의 앱 종료나 화면 공유 중지는 실행하지 않습니다.",
                    "수업 종료",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            EndClassSession31M("teacher_end");
            return;
        }

        if (Devices.Count == 0)
        {
            ShowMsg("등록된 수업 기기가 없습니다. 기기를 먼저 등록해 주세요.");
            return;
        }

        int ready = Devices.Count(IsClassSessionReady31M);
        int offline = Devices.Count(device =>
            !ClassroomTarget.Connected(device));
        int invalid = Devices.Count(device =>
            !AgentIdentity.IsValidDeviceId(device.AgentDeviceId));
        if (!IntegrationTestRuntime.IsEnabled &&
            System.Windows.MessageBox.Show(
                this,
                $"등록 {Devices.Count}대 중 현재 영상 확인 {ready}대입니다.\n" +
                $"연결 미확인 {offline}대 · ID 미확인 {invalid}대도 준비 대상에서 제외하지 않습니다.\n\n" +
                "기기 화면을 한 번만 깨워 준비 상태를 확인할까요?\n" +
                "화면 유지·가상 착용 센서 제어는 실행하지 않습니다.",
                "수업 시작",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        BeginClassSession31M();
    }

    private void BeginClassSession31M()
    {
        _classSessionCancellation31M?.Cancel();
        _classSessionCancellation31M?.Dispose();
        _classSessionCancellation31M = new CancellationTokenSource();
        _classTargets31M.Clear();

        foreach (Device device in Devices)
        {
            string key = AgentIdentity.IsValidDeviceId(
                device.AgentDeviceId)
                ? device.AgentDeviceId
                : "slot-" + device.DisplayNumber
                    .ToString(System.Globalization.CultureInfo
                        .InvariantCulture);
            _classTargets31M[key] = new(
                key,
                device,
                device.AgentDeviceId,
                device.AgentHost,
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080,
                device.ClassroomRevision,
                device.DisplayNumber);
        }

        long now = Environment.TickCount64;
        _classSession31M =
            new ClassroomSession31M(_classTargets31M.Keys, now);
        _mark31K?.Invoke(
            "classroom31m=start targets=" +
            _classTargets31M.Count);
        _ = UpdateClassSession31MAsync();
        UpdateClassSessionButton31M();
    }

    private void EndClassSession31M(string reason)
    {
        if (_classSession31M?.IsOpen != true)
        {
            UpdateClassSessionButton31M();
            return;
        }
        _classSession31M.End(reason, Environment.TickCount64);
        _classSessionCancellation31M?.Cancel();
        _mark31K?.Invoke(
            "classroom31m=end reason=" + reason);
        UpdateClassSessionButton31M();
    }

    private async Task UpdateClassSession31MAsync()
    {
        ClassroomSession31M? session = _classSession31M;
        if (session == null)
        {
            UpdateClassSessionButton31M();
            return;
        }
        long now = Environment.TickCount64;
        if (!session.Renew(now) && session.Phase ==
            ClassroomSessionPhase31M.Ended)
        {
            _mark31K?.Invoke("classroom31m=expired");
            UpdateClassSessionButton31M();
            return;
        }

        foreach ((string key, SessionTarget31M target) in
            _classTargets31M.ToArray())
        {
            Device device = target.Row;
            QuestAgentInfo? status = device.LastAgentStatus;
            bool identityStable =
                !device.HasIdentityNotice &&
                !device.HasIdentityConflict &&
                AgentIdentity.IsValidDeviceId(device.AgentDeviceId) &&
                string.Equals(
                    target.Id,
                    device.AgentDeviceId,
                    StringComparison.OrdinalIgnoreCase);
            bool endpointAvailable =
                identityStable &&
                !string.IsNullOrWhiteSpace(device.AgentHost) &&
                device.AgentStatusPort is > 0 and <= 65_535;
            bool manualStop =
                status != null &&
                ConnectionDiagnosticPolicy.IsManualStop(status);
            bool offline = !ClassroomTarget.Connected(device) ||
                status == null;
            bool hot =
                status?.ThermalStatus is >= 3 ||
                status?.ThermalHeadroom is <= 0;
            bool ready = IsClassSessionReady31M(device);
            session.Observe(
                key,
                now,
                identityStable,
                endpointAvailable,
                status?.CommandTargetValidationSupported == true,
                ready,
                manualStop,
                offline,
                hot);

            bool canWake =
                endpointAvailable &&
                status is { } current &&
                (!current.Interactive ||
                 current.DeviceIdle ||
                 current.MirrorDisplayState is 0 or 1 ||
                 current.LastScreenEvent == "SCREEN_OFF") &&
                !ready;
            if (!target.InFlight &&
                session.TryReserveWake(
                    key,
                    now,
                    canWake,
                    out ClassroomSessionWakeToken31M token))
            {
                target.InFlight = true;
                _ = SendClassWake31MAsync(target, token);
            }
        }
        UpdateClassSessionButton31M();
        await Task.CompletedTask;
    }

    private async Task SendClassWake31MAsync(
        SessionTarget31M target,
        ClassroomSessionWakeToken31M token)
    {
        CancellationToken cancellationToken =
            _classSessionCancellation31M?.Token ??
            CancellationToken.None;
        bool acquired = false;
        try
        {
            await _classWakeGate31M.WaitAsync(cancellationToken);
            acquired = true;
            ClassroomSession31M? session = _classSession31M;
            if (session == null ||
                !_classTargets31M.TryGetValue(
                    token.TargetKey,
                    out SessionTarget31M? current) ||
                !ReferenceEquals(current, target) ||
                !target.Matches())
                return;
            AgentCommandReply reply =
                await AgentApi.WakeScreenDetailedAsync(
                    target.Host!,
                    target.Port,
                    keepAwake: false,
                    cancellationToken,
                    target.Id!)
                    .ConfigureAwait(false);
            if (Dispatcher.HasShutdownStarted)
                return;
            await Dispatcher.InvokeAsync(
                () =>
                {
                    session.RecordWakeResponse(
                        token,
                        reply.IsAcceptedSuccess,
                        reply.IsAcceptedSuccess
                            ? "accepted"
                            : reply.Error ?? "failed");
                    UpdateClassSessionButton31M();
                });
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _ = Dispatcher.BeginInvoke(
                () => _classSession31M?.RecordWakeResponse(
                    token,
                    false,
                    ex.GetType().Name));
        }
        finally
        {
            target.InFlight = false;
            if (acquired)
                _classWakeGate31M.Release();
        }
    }

    private static bool IsClassSessionReady31M(Device device) =>
        device is
        {
            LiveEvidence31K: true,
            Wall.Video: true
        };

    private void UpdateClassSessionButton31M()
    {
        if (ClassSessionButton31M == null)
            return;
        ClassroomSession31M? session = _classSession31M;
        if (session?.IsOpen != true)
        {
            ClassSessionButton31M.Content = "수업 시작";
            ClassSessionButton31M.ToolTip =
                "현재 등록 기기를 준비 상태로 확인합니다. 화면 유지 센서는 실행하지 않습니다.";
            ClassSessionButton31M.IsEnabled =
                Devices.Count > 0 &&
                !ClassroomCommandsBlocked;
            if (ClassSessionStatus31M != null)
                ClassSessionStatus31M.Text =
                    "수업 시작 전 · 영상 " +
                    Devices.Count(IsClassSessionReady31M) +
                    "/" + Devices.Count + "대";
            return;
        }

        string phase = session.Phase ==
            ClassroomSessionPhase31M.Preparing
            ? "수업 준비 중"
            : "수업 중";
        int attention =
            Math.Max(0, session.TargetCount - session.ReadyCount);
        string progress =
            $"{phase} · 영상 {session.ReadyCount}/" +
            $"{session.TargetCount}대 · 확인 필요 {attention}대";
        ClassSessionButton31M.Content =
            session.Phase == ClassroomSessionPhase31M.Preparing
                ? "수업 준비 취소"
                : "수업 종료";
        ClassSessionButton31M.IsEnabled =
            !ClassroomCommandsBlocked || attention > 0;
        ClassSessionStatus31M.Text = progress;
        ClassSessionStatus31M.ToolTip =
            session.Snapshot();
    }

    internal object? ClassSessionSnapshot31M() =>
        _classSession31M?.Snapshot();

    private sealed class SessionTarget31M
    {
        internal SessionTarget31M(
            string key,
            Device row,
            string? id,
            string? host,
            int port,
            long classroomRevision,
            int displayNumber)
        {
            Key = key;
            Row = row;
            Id = id;
            Host = host;
            Port = port;
            ClassroomRevision = classroomRevision;
            DisplayNumber = displayNumber;
        }

        internal string Key { get; }
        internal Device Row { get; }
        internal string? Id { get; }
        internal string? Host { get; }
        internal int Port { get; }
        internal long ClassroomRevision { get; }
        internal int DisplayNumber { get; }
        internal bool InFlight { get; set; }

        internal bool Matches() =>
            Row.ClassroomRevision == ClassroomRevision &&
            string.Equals(
                Row.AgentDeviceId,
                Id,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                Row.AgentHost,
                Host,
                StringComparison.OrdinalIgnoreCase) &&
            Row.AgentStatusPort > 0
                ? Row.AgentStatusPort == Port
                : Port == 18080;
    }
}
