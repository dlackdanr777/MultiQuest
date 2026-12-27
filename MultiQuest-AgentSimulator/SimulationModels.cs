using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MultiQuest.AgentSimulator;

public enum NetworkFault
{
    None,
    Delay,
    Timeout,
    ConnectionRefused,
    CloseDuringResponse,
    IntermittentDrop,
    InvalidJson,
    HttpError,
    LateResponse,
    ResponseBodyTimeout,
    MissingRequiredFields
}

public sealed class SimulatorOptions
{
    public int Count { get; init; } = 1;
    public int BasePort { get; init; } = 19080;
    public bool SameIp { get; init; } = true;
    public int Seed { get; init; } = 303;
    public string ManifestPath { get; init; } = string.Empty;
    public string Fault { get; init; } = string.Empty;
    public bool LocalVideo { get; init; }
    public string VideoProfile { get; init; } =
        "640x360-12";
    public string FfmpegPath { get; init; } = string.Empty;
    public string VideoOutputRoot { get; init; } = string.Empty;
}

public sealed class AgentSimulationState
{
    public bool Ok { get; set; } = true;
    public int ApiVersion { get; set; } = 7;
    public string DeviceName { get; set; } = string.Empty;
    public string DeviceNameSource { get; set; } = "custom";
    public long DeviceNameUpdatedAtMs { get; set; }
    public long DeviceNameRevision { get; set; } = 1;
    public bool DeviceNameExplicitlyCleared { get; set; }
    public string DeviceNameChangeReason { get; set; } = "simulator";
    public string DeviceId { get; set; } = string.Empty;
    public bool DeviceIdAvailable { get; set; } = true;
    public string DeviceIdState { get; set; } = "stable";
    public string DeviceIdReason { get; set; } = "test";
    public string Model { get; set; } = "Meta Quest 3 Simulator";
    public string Serial { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
    public int StatusPort { get; set; }
    public int RtspPort { get; set; }
    public string RtspUrl { get; set; } = string.Empty;
    public int Battery { get; set; } = 80;
    public bool? ExternalPower { get; set; }
    public long? StaticFrameReplayAgeMs { get; set; } = -1;
    public string AgentPowerProfile { get; set; } = "balanced";
    public string KeepAliveIdleMode { get; set; } = "simulated";
    public int KeepAliveIdleTransitions { get; set; }
    public int KeepAliveIdleRestores { get; set; }
    public bool ManagementNetworkAvailable { get; set; } = true;
    public long ManagementNetworkRevision { get; set; }
    public string ManagementIpv4 => ManagementNetworkAvailable ? Ip : "";
    public bool ManagementServerReady { get; set; } = true;
    public string ManagementServerState => ManagementServerReady ? "READY" : "STOPPED";
    public int ManagementServerRetryCount { get; set; }
    public string ManagementServerError { get; set; } = "";
    public long LastManagerRequestAtElapsedMs { get; set; }
    public bool ManagerConnected => ManagementNetworkAvailable && ManagementServerReady &&
        LastManagerRequestAtElapsedMs > 0 &&
        DeviceUptimeMs - LastManagerRequestAtElapsedMs is >= 0 and <= 30000;
    public object ClassroomDisplay { get; set; } = new
        { profile = "auto", state = "idle", held = false, remainingMs = 0L, proximityControl = "not_controlled" };
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LessonActiveSinceMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? PerfPackage { get; set; }
    public bool IsCharging { get; set; }
    public string ChargingStatus { get; set; } = "Discharging";
    public int Temperature { get; set; } = 330;
    public double BatteryTemperatureC { get; set; } = 33;
    public bool BatterySampleValid { get; set; } = true;
    public long BatterySampleAtElapsedMs { get; set; } = 1_000;
    public long BatterySampleAgeMs { get; set; }
    public object BatteryTrend { get; set; } = new
    {
        state = "INSUFFICIENT_DATA",
        sampleCount = 1,
        sampleCapacity = 1,
        oldestSampleAtElapsedMs = 1_000L,
        newestSampleAtElapsedMs = 1_000L,
        durationMs = 0L,
        levelChange = 0,
        levelChangePerHour = (double?)null,
        estimatedTimeToBoundaryMs = (long?)null
    };
    public bool Interactive { get; set; } = true;
    public bool DeviceIdle { get; set; }
    public bool PowerSampleValid { get; set; } = true;
    public long PowerSampleAtElapsedMs { get; set; } = 1_000;
    public long PowerSampleAgeMs { get; set; }
    public string LastScreenEvent { get; set; } = string.Empty;
    public long LastScreenEventAtElapsedMs { get; set; } = -1;
    public long LastScreenEventAgeMs { get; set; } = -1;
    public string LastDeviceIdleEvent { get; set; } = string.Empty;
    public long LastDeviceIdleEventAtElapsedMs { get; set; } = -1;
    public long LastDeviceIdleEventAgeMs { get; set; } = -1;
    public string LastPowerEvent { get; set; } = string.Empty;
    public long LastPowerEventAtElapsedMs { get; set; } = -1;
    public long LastPowerEventAgeMs { get; set; } = -1;
    public string LastScreenPowerEvent { get; set; } = string.Empty;
    public long LastScreenPowerEventAtElapsedMs { get; set; } = -1;
    public long LastScreenPowerEventAgeMs { get; set; } = -1;
    public long DeviceUptimeMs { get; set; } = 1_000;
    public int ThermalStatus { get; set; }
    public string ThermalStatusName { get; set; } = "NONE";
    public double? ThermalHeadroom { get; set; } = 5;
    public string AndroidVersion { get; set; } = "Test-14";
    public string BuildNumber { get; set; } = "MQ-SIM";
    public string AgentVersion { get; set; } = "rtsp-agent-1.7.1-test";
    public string StreamState { get; set; } = "RUNNING";
    public long StreamGeneration { get; set; } = 1;
    public long EncodedFrameCount { get; set; }
    public long LastFrameAtMs { get; set; }
    public long FrameAgeMs { get; set; }
    public long StateDurationMs { get; set; }
    public int RtspClientCount { get; set; }
    public int? MirrorDisplayState { get; set; } = 2;
    public bool LiveSyncSupported { get; set; } = true;
    public object? EncoderCadence { get; set; }
    public int StreamWidth { get; set; } = 640;
    public int StreamHeight { get; set; } = 360;
    public int StreamFps { get; set; } = 12;
    public int StreamBitrate { get; set; } = 900_000;
    public bool CaptureServiceAlive { get; set; } = true;
    public bool CaptureCleanupInProgress { get; set; }
    public string ActiveCaptureOperationId { get; set; } = string.Empty;
    public string LastCaptureError { get; set; } = string.Empty;
    [JsonIgnore]
    public string LatestError { get; set; } = string.Empty;
    [JsonIgnore]
    public bool ScreenShareApproved { get; set; } = true;
    [JsonIgnore]
    public bool UserManuallyStopped { get; set; }
    [JsonIgnore]
    public string AgentState { get; set; } = "RUNNING";
    public bool KeepAliveEnabled { get; set; } = true;
    public bool CpuWakeLockHeld { get; set; }
    public bool WifiLockHeld { get; set; }
    public bool KeepAliveSampleValid { get; set; } = true;
    public long KeepAliveSampleAtElapsedMs { get; set; } = 1_000;
    public long KeepAliveSampleAgeMs { get; set; }
    public bool CommandTargetValidationSupported { get; set; } = true;
    public CaptureRecoveryStatus CaptureRecovery { get; set; } = new();
    public SimulatedCapturePauseStatus AutoCapturePause
    {
        get;
        set;
    } = new();
    public object AppLaunchGuard { get; set; } = new
        { active = false, packageName = "", foregroundReady = false, firstFrameProtectionActive = false,
          remainingMs = 0L, sessionAgeMs = 0L, persistentSession = false };
    public object LastApp { get; set; } = new
        { hasLastApp = false, packageName = "", activityName = "", appOpen = false, restoreAllowed = false,
          lastActiveAt = 0L, lastClosedAt = 0L, sleepSnapshotAt = 0L, updatedAt = 0L };
    public SimulatedOperation LatestOperation { get; set; } = new();
    public long Timestamp { get; set; }

    public string ToJson()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Timestamp = now;
        return JsonSerializer.Serialize(
            this,
            SimulatorJson.Options);
    }
}

public sealed class SimulatedCapturePauseStatus
{
    public bool Paused { get; set; }
    public bool Indefinite { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string CaptureIntentSessionId { get; set; } =
        string.Empty;
    public long CaptureIntentRevision { get; set; }
    public long PauseUntilMs { get; set; }
    public long RemainingMs { get; set; }
}

public sealed class CaptureRecoveryStatus
{
    public bool Active { get; set; }
    public string OperationId { get; set; } = "";
    public long RecoveryGeneration { get; set; }
    public string Trigger { get; set; } = "";
    public bool Explicit { get; set; }
    public string RequestOrigin { get; set; } = "";
    public long ElapsedMs { get; set; }
    public int AutomaticFailureCount { get; set; }
    public bool AutomaticExhausted { get; set; }
    public long RetryAfterMs { get; set; }
    [JsonIgnore] public bool Enabled { get; set; } = true;
    [JsonIgnore] public int Attempts { get => AutomaticFailureCount; set => AutomaticFailureCount = value; }
    [JsonIgnore] public bool InProgress { get => Active; set => Active = value; }
}

public sealed class SimulatedOperation
{
    public object Details { get; set; } = new { };
    public bool Exists { get; set; } = true;
    public bool Accepted { get; set; } = true;
    public bool Completed { get; set; } = true;
    public bool Failed { get; set; }
    public bool Cancelled { get; set; }
    public bool Retryable { get; set; }
    public string OperationId { get; set; } = "op-initial";
    public string Type { get; set; } = "simulator";
    public string Target { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string State { get; set; } = "COMPLETED";
    public string Message { get; set; } = string.Empty;
    public long AcceptedAtMs { get; set; }
    public long UpdatedAtMs { get; set; }
    public long CompletedAtMs { get; set; }
}

public sealed class SimulatorFaultState
{
    public NetworkFault Mode { get; set; }
    public int DelayMs { get; set; }
    public int DropEveryNthRequest { get; set; } = 3;
    public bool RejectLessonBeforeDispatch { get; set; }
    public bool FailCommandsAfterAcceptance { get; set; }
    public bool LoseCommandResponse { get; set; }
    public bool OldCommandResponse { get; set; }
    public bool FreezeEncodedFrames { get; set; }
    public bool CaptureCommandAsleepOnce { get; set; }
}

public sealed class SimulatorManifest
{
    public string Kind { get; init; } = "multiquest-agent-simulator";
    public int Seed { get; init; }
    public int Count { get; init; }
    public List<SimulatorManifestAgent> Agents { get; init; } = [];
}

public sealed class SimulatorManifestAgent
{
    public int Index { get; init; }
    public string Host { get; init; } = string.Empty;
    public int Port { get; init; }
    public string DeviceId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string RtspHost { get; init; } = string.Empty;
    public int RtspPort { get; init; }
    public string Source { get; init; } = string.Empty;
}

public static class SimulatorJson
{
    public static JsonSerializerOptions Options { get; } =
        new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
}
