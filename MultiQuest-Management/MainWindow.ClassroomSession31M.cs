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
                Tick31P();
#if MQ_FIELD_31K
                await TickAuto31N();
#endif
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
#if MQ_FIELD_31K
            StopAuto31N("closed");
#endif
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
        if (!IntegrationTestRuntime.IsEnabled) { Toggle31P(); return; }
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
                "잠든 기기에 화면 켜기를 요청할까요? 배터리 15% 미만이거나 잔량이 불확실하면 요청하지 않아요.\n" +
                "벗어 두면 다시 잠들 수 있어요. 화면 유지 시험은 헤드셋에서 따로 시작하세요.",
                "수업 시작",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

#if MQ_FIELD_31K
        StopAuto31N("class");
#endif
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
        if (session == null || !session.IsOpen)
        {
            UpdateClassSessionButton31M();
            return;
        }
        long now = Environment.TickCount64;
        if (!session.Renew(now) && session.Phase ==
            ClassroomSessionPhase31M.Ended)
        {
            _classSessionCancellation31M?.Cancel();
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
            bool ready = identityStable && !offline && !manualStop && IsClassSessionReady31M(device);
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

            // Only the initial observation may trigger a pulse. A later removal is intentional.
            bool canWake = !target.StartChecked && !ready &&
                now - session.StartedAtMs is >= 0 and < 3000 &&
                CanDispatch31N(target);
            target.StartChecked = true;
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

    private bool CanDispatch31N(SessionTarget31M target)
    {
        var d = target.Row;
        var s = d.LastAgentStatus;
        DateTimeOffset? polled = d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc;
        if (s?.ClassroomDisplay is System.Text.Json.JsonElement cd &&
            cd.ValueKind == System.Text.Json.JsonValueKind.Object &&
            cd.TryGetProperty("trial31N", out var t) &&
            t.ValueKind == System.Text.Json.JsonValueKind.Object &&
            t.TryGetProperty("phase", out var stage) && stage.ValueKind == System.Text.Json.JsonValueKind.String &&
            stage.GetString() is "requested" or "release_error" or "storage_error") return false;
        return !_isShuttingDown && !ClassroomCommandsBlocked &&
            Devices.Contains(d) && target.Matches() && !d.HasIdentityNotice &&
            !d.HasIdentityConflict && AgentIdentity.IsValidDeviceId(target.Id) &&
            Devices.Count(x => string.Equals(x.AgentDeviceId, target.Id, StringComparison.OrdinalIgnoreCase)) == 1 &&
            ClassroomTarget.Connected(d) && polled.HasValue &&
            (DateTimeOffset.UtcNow - polled.Value).TotalMilliseconds is >= 0 and < 7000 &&
            s != null && string.Equals(s.DeviceId, target.Id, StringComparison.OrdinalIgnoreCase) &&
            s.BatterySampleValid==true && s.BatterySampleAgeMs is >=0 and <30000 && s.Battery is >=15 and <=100 &&
            s.CommandTargetValidationSupported == true && s.ManagementNetworkAvailable != false &&
            s.PowerSampleValid == true && s.PowerSampleAgeMs is >= 0 and < 7000 &&
            s.ReportedFields.Contains("interactive") && !s.Interactive &&
            s.MirrorDisplayState == 1 && !ConnectionDiagnosticPolicy.IsManualStop(s) &&
            !(s.ThermalStatus is >= 3 || s.ThermalHeadroom is <= 0) &&
            !IsClassSessionReady31M(d);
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
            if (session == null || session.SessionId != token.SessionId ||
                !session.IsOpen || session.Sequence != token.SessionSequence) return;
            long dispatchAt = Environment.TickCount64;
            if (dispatchAt - token.ReservedAtMs is < 0 or >= 7000 ||
                dispatchAt >= session.LeaseExpiresAtMs || cancellationToken.IsCancellationRequested ||
                !_classTargets31M.TryGetValue(
                    token.TargetKey,
                    out SessionTarget31M? current) ||
                !ReferenceEquals(current, target) ||
                !CanDispatch31N(target))
            {
                session.RecordWakeResponse(token, false, "guard_changed");
                return;
            }
            _mark31K?.Invoke($"wake31n=sent slot={target.DisplayNumber}");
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
                    bool recorded = session.RecordWakeResponse(
                        token,
                        reply.IsAcceptedSuccess,
                        reply.IsAcceptedSuccess
                            ? "accepted"
                            : "failed");
                    if (recorded)
                        _mark31K?.Invoke($"wake31n=reply slot={target.DisplayNumber} accepted={reply.IsAcceptedSuccess}");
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
            if (acquired) _classWakeGate31M.Release();
            if (!Dispatcher.HasShutdownStarted)
                _ = Dispatcher.BeginInvoke(new Action(() => target.InFlight = false));
        }
    }

    private static bool IsClassSessionReady31M(Device device) =>
        device is
        {
            LiveEvidence31K: true,
            Wall.Video: true
        };

#if MQ_FIELD_31K
    private string? TrialCaption31N()
    {
        if (Devices.Count != 1) return null;
        var d = Devices.First();
        var s = d.LastAgentStatus;
        DateTimeOffset? stamp = d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc;
        if (!stamp.HasValue || (DateTimeOffset.UtcNow - stamp.Value).TotalMilliseconds is < 0 or > 7000 ||
            !d.IsConnected || d.HasIdentityConflict || d.HasIdentityNotice ||
            !AgentIdentity.IsValidDeviceId(d.AgentDeviceId) ||
            !string.Equals(s?.DeviceId, d.AgentDeviceId, StringComparison.OrdinalIgnoreCase) ||
            s?.ClassroomDisplay is not System.Text.Json.JsonElement cd ||
            cd.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !cd.TryGetProperty("trial31N", out var trial) ||
            trial.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !trial.TryGetProperty("phase", out var stage) ||
            stage.ValueKind != System.Text.Json.JsonValueKind.String) return null;
        return stage.GetString() switch
        {
            "idle" => "HF31N · 시험 준비",
            "requested" => "화면 유지 시험 중",
            "release_requested" => "해제 요청 보냄 · 착용 감지 확인 필요",
            "blocked" => "시험 대기 · 헤드셋 확인",
            "release_error" or "storage_error" => "해제 오류 · 기기 확인",
            _ => null
        };
    }
#endif

    private void UpdateClassSessionButton31M()
    {
        if (ClassSessionButton31M == null)
            return;
#if MQ_FIELD_31K
        if (_pulseN!=null)
        {
            ClassSessionButton31M.IsEnabled=false;
            if (ClassSessionStatus31M!=null) ClassSessionStatus31M.Text=_autoTextN;
            return;
        }
#endif
        if (!IntegrationTestRuntime.IsEnabled) { Paint31P(); return; }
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
            {
                string status =
                    "수업 시작 전 · 영상 " +
                    Devices.Count(IsClassSessionReady31M) +
                    "/" + Devices.Count + "대";
#if MQ_FIELD_31K
                status = TrialCaption31N() ?? status;
#endif
                ClassSessionStatus31M.Text = status;
            }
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
        ClassSessionStatus31M.ToolTip = attention > 0
            ? "잠든 기기는 한 번만 깨워요. 영상이 보이지 않으면 헤드셋을 쓰고 화면 공유를 확인하세요."
            : "학생 화면이 움직이는지 확인하세요. 화면 유지 시험은 헤드셋에서 시작해요.";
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
        internal bool StartChecked { get; set; }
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
            (Row.AgentStatusPort > 0 ? Row.AgentStatusPort : 18080) == Port;
    }
}
