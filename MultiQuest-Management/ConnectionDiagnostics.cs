using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MultiQuest_Management;

public enum ConnectionDiagnosticSeverity
{
    Normal,
    Information,
    Warning,
    Critical
}

public sealed class ConnectionDiagnosticState :
    INotifyPropertyChanged
{
    private ConnectionDiagnosticSnapshot _snapshot =
        ConnectionDiagnosticSnapshot.Normal();

    public ConnectionDiagnosticSnapshot Snapshot
    {
        get => _snapshot;
        private set
        {
            if (!ConnectionDiagnosticSnapshot.VisuallyEquals(
                    _snapshot,
                    value))
            {
                _snapshot = value;
                OnPropertyChanged(nameof(Code));
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Guidance));
                OnPropertyChanged(nameof(ActionText));
                OnPropertyChanged(nameof(Icon));
                OnPropertyChanged(nameof(Severity));
                OnPropertyChanged(nameof(IsVisible));
                OnPropertyChanged(nameof(IsRecovering));
                OnPropertyChanged(nameof(CanRequestReconnect));
                OnPropertyChanged();
            }
            else
            {
                _snapshot = value;
            }
        }
    }

    public string Code => _snapshot.Code;
    public string Title => _snapshot.Title;
    public string Guidance => _snapshot.Guidance;
    public string ActionText => _snapshot.ActionText;
    public string Icon => _snapshot.Icon;
    public ConnectionDiagnosticSeverity Severity => _snapshot.Severity;
    public bool IsVisible => _snapshot.IsVisible;
    public bool IsRecovering => _snapshot.IsRecovering;
    public bool CanRequestReconnect => _snapshot.CanRequestReconnect;

    public void Update(ConnectionDiagnosticSnapshot snapshot) =>
        Snapshot = snapshot;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(name));
}

public sealed class ConnectionDiagnosticSnapshot
{
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Guidance { get; init; } = string.Empty;
    public string ActionText { get; init; } = string.Empty;
    public string Icon { get; init; } = "●";
    public ConnectionDiagnosticSeverity Severity { get; init; }
    public bool IsVisible { get; init; }
    public bool IsRecovering { get; init; }
    public bool CanRequestReconnect { get; init; } = true;
    public bool AutomaticRecoveryAllowed { get; init; }
    public string ConfirmedFacts { get; init; } = string.Empty;
    public string SuspectedCause { get; init; } = string.Empty;
    public string RecommendedAction { get; init; } = string.Empty;
    public string LastCaptureError { get; init; } = string.Empty;
    public DateTimeOffset? LastSuccessfulConnectionUtc { get; init; }
    public DateTimeOffset? LastStatusResponseUtc { get; init; }
    public DateTimeOffset CollectedAtUtc { get; init; } =
        DateTimeOffset.UtcNow;
    public int ConsecutiveFailures { get; init; }
    public double? LastResponseMilliseconds { get; init; }
    public DateTimeOffset? NextRetryUtc { get; init; }
    public string CurrentRecoveryStage { get; init; } = "대기";
    public bool CommonOutage { get; init; }
    public string StatusSource { get; init; } = "Unknown";
    public string Detail { get; init; } = string.Empty;

    public static ConnectionDiagnosticSnapshot Normal() =>
        new()
        {
            Severity = ConnectionDiagnosticSeverity.Normal,
            IsVisible = false,
            ActionText = string.Empty
        };

    public static bool VisuallyEquals(
        ConnectionDiagnosticSnapshot left,
        ConnectionDiagnosticSnapshot right) =>
        left.Code == right.Code &&
        left.Title == right.Title &&
        left.Guidance == right.Guidance &&
        left.ActionText == right.ActionText &&
        left.Icon == right.Icon &&
        left.Severity == right.Severity &&
        left.IsVisible == right.IsVisible &&
        left.IsRecovering == right.IsRecovering &&
        left.CanRequestReconnect == right.CanRequestReconnect;
}

public sealed class DeviceDiagnosticInput
{
    public Device Device { get; init; } = null!;
    public AgentStatusResult Result { get; init; } = null!;
    public DateTimeOffset NowUtc { get; init; } =
        DateTimeOffset.UtcNow;
    public bool ManagerNetworkAvailable { get; init; } = true;
    public bool RecoveryInProgress { get; init; }
    public int PreviousFailureCount { get; init; }
    public DateTimeOffset? PreviousLastSuccessfulConnectionUtc { get; init; }
    public DateTimeOffset? PreviousLastStatusResponseUtc { get; init; }
    public bool PlayerStalled { get; init; }
    public bool PlayerHasDecodedFrame { get; init; }
    public bool ManualReconnectQueued { get; init; }
}

public sealed class FleetDiagnosticSnapshot
{
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public int AffectedCount { get; init; }
    public bool IsVisible { get; init; }
}

public static class ConnectionDiagnosticPolicy
{
    public static ConnectionDiagnosticSnapshot Evaluate(
        DeviceDiagnosticInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Device device = input.Device;
        AgentStatusResult result = input.Result;

        if (result.FailureKind == AgentStatusFailureKind.RequestCancelled)
            return device.ConnectionDiagnostic.Snapshot;

        int failures = result.IsSuccess
            ? 0
            : input.PreviousFailureCount + 1;
        DateTimeOffset? lastSuccess = result.IsSuccess
            ? input.NowUtc
            : input.PreviousLastSuccessfulConnectionUtc;
        DateTimeOffset? nextRetry = null;
        if (result.FailureKind != AgentStatusFailureKind.None)
        {
            int[] backoffSeconds = [5, 10, 20, 30];
            int backoff =
                backoffSeconds[Math.Min(
                    Math.Max(0, failures - 1),
                    backoffSeconds.Length - 1)];
            nextRetry = input.NowUtc.AddSeconds(backoff);
        }

        if (device.HasIdentityConflict)
        {
            return Create(
                "MQ-ID-001",
                "기기 등록 확인 필요",
                "같은 기기 ID가 발견되었습니다.\n기기 등록 정보를 확인해 주세요.",
                "관리자에서 기기 등록을 확인한 뒤 다시 연결해 주세요.",
                input,
                failures,
                lastSuccess,
                nextRetry,
                automaticRecoveryAllowed: false,
                canReconnect: false,
                icon: "⚠");
        }

        if (!input.ManagerNetworkAvailable)
        {
            return Create(
                "MQ-NET-001",
                "컴퓨터 네트워크 확인 필요",
                "컴퓨터의 네트워크 연결을 확인해 주세요.",
                "컴퓨터의 Wi-Fi 또는 유선 연결을 확인해 주세요.",
                input,
                failures,
                lastSuccess,
                nextRetry,
                automaticRecoveryAllowed: true,
                canReconnect: true,
                icon: "⌁");
        }

        if (device.IsIdentityPending)
        {
            return Create(
                "MQ-ID-002",
                "기기 정보 확인 중",
                "기기 정보를 확인하고 있습니다.",
                "잠시 기다려 주세요.",
                input,
                failures,
                lastSuccess,
                nextRetry,
                automaticRecoveryAllowed: true,
                canReconnect: false,
                icon: "…");
        }

        if (!result.IsSuccess)
        {
            return EvaluateFailure(
                input,
                failures,
                lastSuccess,
                nextRetry);
        }

        QuestAgentInfo status = result.Status!;
        if (result.ElapsedMilliseconds >= 1_000)
        {
            return Create(
                "MQ-AGENT-002",
                "기기 응답 지연",
                "기기 응답이 지연되고 있습니다.\n자동으로 다시 연결하고 있습니다.",
                "잠시 기다려 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: true,
                canReconnect: true,
                recovering: true,
                icon: "◔");
        }

        if (HasReportedField(status, "deviceIdAvailable") &&
            !status.DeviceIdAvailable ||
            string.Equals(
                status.DeviceIdState,
                "PENDING",
                StringComparison.OrdinalIgnoreCase))
        {
            return Create(
                "MQ-ID-002",
                "기기 정보 확인 중",
                "기기 정보를 확인하고 있습니다.",
                "잠시 기다려 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: true,
                canReconnect: false,
                icon: "…");
        }

        AgentPowerObservation power =
            AgentHealthObservationPolicy
                .EvaluatePower(status);
        if (power == AgentPowerObservation.IdleEstimate)
        {
            return Create(
                "MQ-POWER-001",
                "절전 추정",
                "기기를 착용하지 않은 상태로 보입니다.\n관리 연결은 계속 확인합니다.",
                "기기를 착용하면 자동으로 상태를 다시 확인합니다.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: false,
                canReconnect: false,
                icon: "◐",
                severity:
                    ConnectionDiagnosticSeverity.Information);
        }

        if (string.Equals(
                status.StreamState,
                "WAITING_PERMISSION",
                StringComparison.OrdinalIgnoreCase))
        {
            return Create(
                "MQ-STREAM-002",
                "화면 공유 확인 필요",
                "기기를 착용한 후 화면 공유 요청을 확인해 주세요.",
                "화면 공유 승인 요청은 기기에서 한 번만 확인해 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: false,
                canReconnect: false,
                icon: "◇");
        }

        if (IsManualStop(status))
        {
            return Create(
                "MQ-STREAM-003",
                "화면 공유가 중지됨",
                "화면 공유가 중지되어 있습니다.",
                "기기의 화면 공유를 다시 시작한 후 연결해 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: false,
                canReconnect: true,
                icon: "■");
        }

        if (string.Equals(
                status.LastCaptureError,
                "background_activity_start_blocked",
                StringComparison.Ordinal))
        {
            return Create(
                "MQ-STREAM-002",
                "Agent에서 화면 공유 확인 필요",
                "Android에서 Agent 화면 공유 권한 화면을 자동으로 열지 못했습니다.\n관리 연결은 유지됩니다.",
                "기기에서 MultiQuest Agent를 한 번 열고 화면 공유를 확인해 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: false,
                canReconnect: false,
                icon: "◇",
                severity:
                    ConnectionDiagnosticSeverity.Warning);
        }

        if (device.AdaptiveMirroringPhase ==
                RtspMirroringControlPhase.Limited)
        {
            return Create(
                "MQ-STREAM-004",
                "화면 공유를 잠시 멈춤",
                "통신이 불안정해 화면 공유 수신을 잠시 멈췄습니다.\n관리 연결은 유지합니다.",
                "네트워크가 회복되면 자동으로 영상 연결을 다시 확인합니다.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: true,
                canReconnect: true,
                recovering: true,
                icon: "Ⅱ",
                severity:
                    ConnectionDiagnosticSeverity.Information);
        }

        if (device.AdaptiveMirroringPhase ==
                RtspMirroringControlPhase.RecoveryProbe)
        {
            return Create(
                "MQ-STREAM-005",
                "화면 연결 다시 확인 중",
                "네트워크 회복 후 영상 연결을 다시 확인하고 있습니다.",
                "잠시 기다려 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: true,
                canReconnect: true,
                recovering: true,
                icon: "↻");
        }

        if (string.Equals(
                status.StreamState,
                "STARTING",
                StringComparison.OrdinalIgnoreCase) &&
            status.StateDurationMs <= 10_000)
        {
            return Create(
                "MQ-STREAM-001",
                "화면 연결 준비 중",
                "화면 연결을 준비하고 있습니다.",
                "잠시 기다려 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: true,
                canReconnect: false,
                recovering: true,
                icon: "◌");
        }

        if (IsCaptureUnhealthy(status))
        {
            return Create(
                "MQ-STREAM-001",
                "화면 연결 복구 중",
                "화면 연결을 복구하고 있습니다.",
                "자동 복구를 기다려 주세요.",
                input,
                0,
                lastSuccess,
                ReadCaptureRetry(status),
                automaticRecoveryAllowed: true,
                canReconnect: true,
                recovering: IsCaptureRecoveryActive(status),
                icon: "↻");
        }

        if (string.Equals(
                status.StreamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase) &&
        input.PlayerStalled)
        {
            return Create(
                "MQ-PLAYER-001",
                "영상 다시 연결 중",
                "관리자 화면을 다시 연결하고 있습니다.",
                "잠시 기다려 주세요.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: true,
                canReconnect: true,
                recovering: true,
                icon: "↻");
        }

        if ((power == AgentPowerObservation.Unknown ||
             power == AgentPowerObservation.Stale) &&
            HasReportedField(
                status,
                "powerSampleValid"))
        {
            return Create(
                "MQ-POWER-003",
                "기기 상태 확인 중",
                "전원 상태를 확인하지 못했습니다.\n관리 연결은 정상입니다.",
                "잠시 기다리면 자동으로 상태를 다시 확인합니다.",
                input,
                0,
                lastSuccess,
                null,
                automaticRecoveryAllowed: false,
                canReconnect: false,
                icon: "…",
                severity:
                    ConnectionDiagnosticSeverity.Information);
        }

        return NormalFromInput(
            input,
            lastSuccess,
            status);
    }

    public static FleetDiagnosticSnapshot EvaluateFleet(
        bool managerNetworkAvailable,
        IReadOnlyList<Device> devices)
    {
        devices ??= Array.Empty<Device>();
        if (!managerNetworkAvailable && devices.Count > 0)
        {
            return new FleetDiagnosticSnapshot
            {
                Code = "MQ-NET-001",
                Message = "컴퓨터의 네트워크 연결을 확인해 주세요.",
                AffectedCount = devices.Count,
                IsVisible = true
            };
        }

        Device[] failed = devices
            .Where(device =>
                device.ConnectionDiagnostic.IsVisible &&
                device.ConnectionDiagnostic.Snapshot.ConsecutiveFailures >= 3)
            .ToArray();

        bool mostlyFailed =
            failed.Length >= 3 &&
            failed.Length >= Math.Ceiling(devices.Count * 0.5);
        if (mostlyFailed)
        {
            return new FleetDiagnosticSnapshot
            {
                Code = "MQ-NET-002",
                Message =
                    "여러 기기와의 연결이 끊어졌습니다. " +
                    "공유기와 컴퓨터의 네트워크 연결을 확인해 주세요.",
                AffectedCount = failed.Length,
                IsVisible = true
            };
        }

        return new FleetDiagnosticSnapshot();
    }

    public static string BuildDetailText(
        Device device,
        bool maskDeviceId = true)
    {
        ConnectionDiagnosticSnapshot diagnostic =
            device.ConnectionDiagnostic.Snapshot;
        QuestAgentInfo? status = device.LastAgentStatus;
        string deviceId = device.AgentDeviceId ?? string.Empty;
        if (maskDeviceId && deviceId.Length > 8)
            deviceId = deviceId[..4] + "••••" + deviceId[^4..];

        return string.Join(
            Environment.NewLine,
            $"관리 번호: {device.DisplayNumber}",
            $"내부 DeviceId: {UnknownIfEmpty(deviceId)}",
            $"현재 또는 마지막 확인 IP: {UnknownIfEmpty(device.AgentHost)}",
            $"Agent 버전: {UnknownIfEmpty(status?.AgentVersion)}",
            $"API 버전: {(status?.ApiVersion > 0 ? status.ApiVersion : "Unknown")}",
            $"오류 코드: {UnknownIfEmpty(diagnostic.Code)}",
            $"확인된 사실: {UnknownIfEmpty(diagnostic.ConfirmedFacts)}",
            $"추정 원인: {UnknownIfEmpty(diagnostic.SuspectedCause)}",
            $"권장 조치: {UnknownIfEmpty(diagnostic.RecommendedAction)}",
            $"HTTP 응답: {diagnostic.Detail}",
            $"마지막 정상 연결: {FormatTime(diagnostic.LastSuccessfulConnectionUtc)}",
            $"마지막 상태 응답: {FormatTime(diagnostic.LastStatusResponseUtc)}",
            $"최근 응답 시간: {FormatMilliseconds(diagnostic.LastResponseMilliseconds)}",
            $"연속 실패 횟수: {diagnostic.ConsecutiveFailures}",
            $"streamState: {UnknownIfEmpty(status?.StreamState)}",
            $"streamGeneration: {status?.StreamGeneration?.ToString() ?? "Unknown"}",
            $"frameAgeMs: {status?.FrameAgeMs?.ToString() ?? "Unknown"}",
            $"captureServiceAlive: {FormatField(status, "captureServiceAlive", status?.CaptureServiceAlive.ToString())}",
            $"captureCleanupInProgress: {FormatField(status, "captureCleanupInProgress", status?.CaptureCleanupInProgress.ToString())}",
            $"interactive: {FormatField(status, "interactive", status?.Interactive.ToString())}",
            $"deviceIdle: {FormatField(status, "deviceIdle", status?.DeviceIdle.ToString())}",
            $"autoCapturePause: {FormatJson(status?.AutoCapturePause)}",
            $"captureRecovery: {FormatJson(status?.CaptureRecovery)}",
            $"powerSampleValid: {FormatField(status, "powerSampleValid", status?.PowerSampleValid?.ToString())}",
            $"powerSampleAgeMs: {status?.PowerSampleAgeMs?.ToString() ?? "Unknown"}",
            $"lastScreenPowerEvent: {UnknownIfEmpty(status?.LastScreenPowerEvent)}",
            $"lastScreenPowerEventAgeMs: {status?.LastScreenPowerEventAgeMs?.ToString() ?? "Unknown"}",
            $"keepAliveSampleValid: {FormatField(status, "keepAliveSampleValid", status?.KeepAliveSampleValid?.ToString())}",
            $"keepAliveSampleAgeMs: {status?.KeepAliveSampleAgeMs?.ToString() ?? "Unknown"}",
            $"마지막 capture 오류: {UnknownIfEmpty(status?.LastCaptureError)}",
            $"현재 복구 단계: {diagnostic.CurrentRecoveryStage}",
            $"다음 재시도: {FormatTime(diagnostic.NextRetryUtc)}",
            $"정보 수집 시각: {FormatTime(diagnostic.CollectedAtUtc)}");
    }

    private static ConnectionDiagnosticSnapshot EvaluateFailure(
        DeviceDiagnosticInput input,
        int failures,
        DateTimeOffset? lastSuccess,
        DateTimeOffset? nextRetry)
    {
        if (input.PreviousLastStatusResponseUtc.HasValue &&
            input.NowUtc -
                input.PreviousLastStatusResponseUtc.Value <=
                    TimeSpan.FromSeconds(30) &&
            AgentHealthObservationPolicy.EvaluatePower(
                input.Device.LastAgentStatus) ==
                    AgentPowerObservation.IdleEstimate)
        {
            return Create(
                "MQ-POWER-001",
                "절전 추정",
                "마지막 확인에서 기기가 절전 상태로 보였습니다.\n착용 후 자동으로 다시 확인합니다.",
                "기기를 착용하면 자동으로 연결을 다시 확인합니다.",
                input,
                failures,
                lastSuccess,
                nextRetry,
                automaticRecoveryAllowed: false,
                canReconnect: false,
                icon: "◐",
                severity:
                    ConnectionDiagnosticSeverity.Information);
        }

        return input.Result.FailureKind switch
        {
            AgentStatusFailureKind.ConnectionTimeout =>
                Create(
                    "MQ-AGENT-002",
                    "기기 응답 지연",
                    "기기 응답이 지연되고 있습니다.\n자동으로 다시 연결하고 있습니다.",
                    "잠시 기다리거나 Wi-Fi 연결을 확인해 주세요.",
                    input,
                    failures,
                    lastSuccess,
                    nextRetry,
                    automaticRecoveryAllowed: true,
                    canReconnect: true,
                    recovering: true,
                    icon: "◔"),
            AgentStatusFailureKind.ResponseBodyTimeout or
                AgentStatusFailureKind.ConnectionInterrupted or
                AgentStatusFailureKind.ConnectionRefused =>
                Create(
                    "MQ-AGENT-001",
                    "연결 확인 필요",
                    "전원과 Wi-Fi를 확인한 후\nMultiQuest Agent 앱을 실행해 주세요.",
                    "기기 전원, Wi-Fi와 Agent 실행 여부를 확인해 주세요.",
                    input,
                    failures,
                    lastSuccess,
                    nextRetry,
                    automaticRecoveryAllowed: true,
                    canReconnect: true,
                    icon: "⚠"),
            AgentStatusFailureKind.NetworkUnavailable =>
                Create(
                    "MQ-AGENT-001",
                    "연결 확인 필요",
                    "기기와 컴퓨터가 같은 내부 네트워크에 있는지 확인해 주세요.",
                    "공유기 연결과 같은 Wi-Fi 연결 여부를 확인해 주세요.",
                    input,
                    failures,
                    lastSuccess,
                    nextRetry,
                    automaticRecoveryAllowed: true,
                    canReconnect: true,
                    icon: "⌁"),
            AgentStatusFailureKind.HttpStatusError or
                AgentStatusFailureKind.InvalidJson or
                AgentStatusFailureKind.UnsupportedResponseFormat =>
                Create(
                    "MQ-AGENT-003",
                    "기기 관리 앱 확인 필요",
                    "기기 관리 앱의 상태를 확인해 주세요.",
                    "Agent 앱을 다시 연 뒤에도 계속되면 관리자에게 알려 주세요.",
                    input,
                    failures,
                    lastSuccess,
                    nextRetry,
                    automaticRecoveryAllowed: false,
                    canReconnect: true,
                    icon: "⚠"),
            AgentStatusFailureKind.DeviceIdentityMismatch or
                AgentStatusFailureKind.DeviceIdentityUnavailable =>
                Create(
                    "MQ-ID-001",
                    "기기 등록 확인 필요",
                    "등록된 기기의 고유 ID를 확인하지 못했습니다.\n기기 등록 정보를 확인해 주세요.",
                    "해당 주소의 기기 등록 정보를 확인해 주세요.",
                    input,
                    failures,
                    lastSuccess,
                    nextRetry,
                    automaticRecoveryAllowed: false,
                    canReconnect: false,
                    icon: "⚠"),
            _ =>
                Create(
                    "MQ-AGENT-001",
                    "연결 확인 필요",
                    "기기 전원과 Wi-Fi를 확인해 주세요.",
                    "기기와 컴퓨터의 네트워크를 확인한 뒤 다시 연결해 주세요.",
                    input,
                    failures,
                    lastSuccess,
                    nextRetry,
                    automaticRecoveryAllowed: true,
                    canReconnect: true,
                    icon: "⚠")
        };
    }

    private static bool HasReportedField(
        QuestAgentInfo status,
        string field) =>
        status.ReportedFields.Contains(
            field,
            StringComparer.OrdinalIgnoreCase);

    public static bool IsManualStop(QuestAgentInfo status)
    {
        if (status == null ||
            !TryGetJsonBoolean(
                status.AutoCapturePause,
                "paused",
                out bool paused) ||
            !paused ||
            !TryGetJsonBoolean(
                status.AutoCapturePause,
                "indefinite",
                out bool indefinite) ||
            !indefinite)
        {
            return false;
        }

        if (TryGetJsonString(
                status.AutoCapturePause,
                "reason",
                out string? reason))
        {
            string normalizedReason =
                reason ?? string.Empty;
            if (normalizedReason.Contains(
                    "MANUAL_STOP",
                    StringComparison.OrdinalIgnoreCase) ||
                normalizedReason.Contains(
                    "APP_STOP",
                    StringComparison.OrdinalIgnoreCase) ||
                normalizedReason.Contains(
                    "STOP_ALL",
                    StringComparison.OrdinalIgnoreCase) ||
                normalizedReason.Contains(
                    "UI_DISABLED",
                    StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(
                        status.StreamState,
                        "STOPPED",
                        StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(
                        status.StreamState,
                        "IDLE",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return CaptureIntentContract.TryRead(
                    status.AutoCapturePause,
                    out _);
            }
        }

        return string.Equals(
                   status.StreamState,
                   "STOPPED",
                   StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                status.StreamState,
                "IDLE",
                StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCaptureUnhealthy(QuestAgentInfo status)
    {
        bool failedState =
            string.Equals(
                status.StreamState,
                "FROZEN",
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                status.StreamState,
                "ERROR",
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                status.StreamState,
                "FAIL",
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                status.StreamState,
                "FAILED",
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                status.StreamState,
                "STOPPED",
                StringComparison.OrdinalIgnoreCase);
        return failedState ||
            string.Equals(
                status.StreamState,
                "STARTING",
                StringComparison.OrdinalIgnoreCase) &&
            status.StateDurationMs > 10_000 ||
            string.Equals(
                status.StreamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase) &&
            (
                HasReportedField(status, "frameAgeMs") &&
                    status.FrameAgeMs is null or < 0 or > 8_000 ||
                HasReportedField(status, "captureServiceAlive") &&
                    !status.CaptureServiceAlive
            );
    }

    private static bool IsCaptureRecoveryActive(
        QuestAgentInfo status) =>
        TryGetJsonBoolean(
            status.CaptureRecovery,
            "active",
            out bool active) &&
        active;

    private static DateTimeOffset? ReadCaptureRetry(
        QuestAgentInfo status)
    {
        if (!TryGetJsonInt64(
                status.CaptureRecovery,
                "retryAfterMs",
                out long retryAfterMs) ||
            retryAfterMs <= 0 ||
            retryAfterMs == long.MaxValue)
        {
            return null;
        }

        return DateTimeOffset.UtcNow.AddMilliseconds(retryAfterMs);
    }

    private static ConnectionDiagnosticSnapshot NormalFromInput(
        DeviceDiagnosticInput input,
        DateTimeOffset? lastSuccess,
        QuestAgentInfo status)
    {
        var normal = ConnectionDiagnosticSnapshot.Normal();
        return new ConnectionDiagnosticSnapshot
        {
            ConfirmedFacts = "최근 상태 응답과 화면 연결이 정상입니다.",
            LastSuccessfulConnectionUtc = lastSuccess,
            LastStatusResponseUtc = lastSuccess,
            LastResponseMilliseconds =
                input.Result.ElapsedMilliseconds,
            CollectedAtUtc = input.NowUtc,
            CurrentRecoveryStage = "정상",
            StatusSource = "Agent",
            LastCaptureError = status.LastCaptureError ?? string.Empty,
            ConsecutiveFailures = 0
        };
    }

    private static ConnectionDiagnosticSnapshot Create(
        string code,
        string title,
        string guidance,
        string recommendedAction,
        DeviceDiagnosticInput input,
        int failures,
        DateTimeOffset? lastSuccess,
        DateTimeOffset? nextRetry,
        bool automaticRecoveryAllowed,
        bool canReconnect,
        bool recovering = false,
        string icon = "⚠",
        ConnectionDiagnosticSeverity? severity = null)
    {
        QuestAgentInfo? status = input.Result.Status;
        string detail =
            $"{(int?)input.Result.StatusCode} / " +
            $"{input.Result.FailureKind} / " +
            $"{input.Result.ErrorMessage}";
        return new ConnectionDiagnosticSnapshot
        {
            Code = code,
            Title = title,
            Guidance = guidance,
            ActionText = recovering
                ? "자동 연결 중"
                : "다시 연결",
            Icon = icon,
            Severity = severity ??
                (automaticRecoveryAllowed
                    ? ConnectionDiagnosticSeverity.Warning
                    : ConnectionDiagnosticSeverity.Critical),
            IsVisible = failures > 0 ||
                recovering ||
                code == "MQ-AGENT-002" ||
                code.StartsWith(
                    "MQ-POWER",
                    StringComparison.Ordinal) ||
                code.StartsWith(
                    "MQ-STREAM",
                    StringComparison.Ordinal) ||
                code.StartsWith(
                    "MQ-PLAYER",
                    StringComparison.Ordinal) ||
                code.StartsWith(
                    "MQ-ID",
                    StringComparison.Ordinal) ||
                !input.ManagerNetworkAvailable,
            IsRecovering =
                recovering || input.RecoveryInProgress,
            CanRequestReconnect =
                canReconnect &&
                !input.RecoveryInProgress &&
                !input.ManualReconnectQueued,
            AutomaticRecoveryAllowed =
                automaticRecoveryAllowed,
            ConfirmedFacts = BuildFacts(input),
            SuspectedCause = title,
            RecommendedAction = recommendedAction,
            LastCaptureError = status?.LastCaptureError ?? string.Empty,
            LastSuccessfulConnectionUtc = lastSuccess,
            LastStatusResponseUtc = input.Result.IsSuccess
                ? input.NowUtc
                : input.PreviousLastStatusResponseUtc,
            ConsecutiveFailures = failures,
            LastResponseMilliseconds = input.Result.ElapsedMilliseconds,
            NextRetryUtc = nextRetry,
            CurrentRecoveryStage = input.RecoveryInProgress
                ? "복구 명령 진행 중"
                : recovering
                    ? "자동 복구 대기"
                    : "조치 필요",
            CommonOutage = false,
            StatusSource = input.Result.IsSuccess
                ? "Agent"
                : input.Result.FailureKind.ToString(),
            CollectedAtUtc = input.NowUtc,
            Detail = detail
        };
    }

    private static string BuildFacts(DeviceDiagnosticInput input)
    {
        if (input.Result.IsSuccess)
            return $"Agent 상태 응답 수신: " +
                $"{input.Result.Status?.StreamState ?? "Unknown"}";
        return $"최근 상태 조회 실패: {input.Result.FailureKind}";
    }

    private static bool TryGetJsonBoolean(
        JsonElement? element,
        string property,
        out bool value)
    {
        value = false;
        if (!(element.HasValue &&
            element.Value.ValueKind == JsonValueKind.Object &&
            element.Value.TryGetProperty(
                property,
                out JsonElement propertyValue) &&
            (propertyValue.ValueKind is
                JsonValueKind.True or
                JsonValueKind.False)))
        {
            return false;
        }

        value = propertyValue.GetBoolean();
        return true;
    }

    private static bool TryGetJsonString(
        JsonElement? element,
        string property,
        out string? value)
    {
        value = null;
        if (element is not { ValueKind: JsonValueKind.Object }
                json ||
            !json.TryGetProperty(
                property,
                out JsonElement propertyValue) ||
            propertyValue.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = propertyValue.GetString();
        return true;
    }

    private static bool TryGetJsonInt64(
        JsonElement? element,
        string property,
        out long value)
    {
        value = 0;
        return element.HasValue &&
            element.Value.ValueKind == JsonValueKind.Object &&
            element.Value.TryGetProperty(
                property,
                out JsonElement propertyValue) &&
            propertyValue.ValueKind == JsonValueKind.Number &&
            propertyValue.TryGetInt64(out value);
    }

    private static string FormatJson(JsonElement? element) =>
        element.HasValue &&
        element.Value.ValueKind != JsonValueKind.Undefined
            ? element.Value.GetRawText()
            : "Unknown";

    private static string FormatField(
        QuestAgentInfo? status,
        string field,
        string? value) =>
        status != null && HasReportedField(status, field)
            ? value ?? "Unknown"
            : "Unknown";

    private static string UnknownIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Unknown" : value;

    private static string FormatTime(DateTimeOffset? value) =>
        value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ??
        "Unknown";

    private static string FormatMilliseconds(double? value) =>
        value.HasValue ? $"{value.Value:F1} ms" : "Unknown";
}
