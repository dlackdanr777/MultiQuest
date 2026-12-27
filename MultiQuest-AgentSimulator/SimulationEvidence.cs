using System.Text.Json;

namespace MultiQuest.AgentSimulator;

public sealed partial class SimulatedAgent
{
    // Test-only replay model. Never dispatch Android commands or claim a Unity acknowledgement.
    private sealed record RetryRecord(string Id, string Package, string Device, bool Lesson,
        string Command, string Request, long Created, long Revision);
    private RetryRecord? _retry;
    private string? _armedPackage, _armedDevice;
    public bool EnableDebugFaults { get; set; }
    private static (int, string, string) Reject(int code, string reason) =>
        (code, "application/json", JsonSerializer.Serialize(new { ok = false, accepted = false, error = reason }));
    private Task? _clock;
    private long _firstTick = -1, _lastTick = -1, _firstCount, _keyTick = -1;
    private long _generationSeen = -1, _videoBase, _keyBase;
    private long _sampleStart = -1, _sampleEnd = -1;
    private double? _measured;
    private bool _paused, _screenSuppressed;
    private string _package = "";
    private long _lastActive;
    private bool _appOpen;
    public bool KeepAwakeVisible { get; private set; }
    public string LastAppCommand { get; private set; } = "";
    public bool ManualFrames { get; set; }
    public string ClassroomMode { get; set; } = "lesson";
    private static long Tick => Environment.TickCount64;
    private static long Utc => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private bool CanProduce => State.StreamState == "RUNNING" &&
        State.Interactive && !State.DeviceIdle && (State.MirrorDisplayState is null or 2) &&
        State.CaptureServiceAlive && !State.CaptureCleanupInProgress &&
        !State.UserManuallyStopped && !State.AutoCapturePause.Paused && !_paused;

    private void ResetEvidence()
    {
        _generationSeen = State.StreamGeneration;
        _firstTick = _lastTick = _keyTick = -1;
        _firstCount = _liveSyncFrameSequence = 0;
        _sampleStart = _sampleEnd = -1;
        _measured = null;
        _videoBase = _localVideoSource?.PublishedFrameCount ?? 0;
        _keyBase = _localVideoSource?.PublishedIdrs ?? 0;
        State.EncodedFrameCount = State.LastFrameAtMs = 0;
        State.FrameAgeMs = -1;
    }

    public void PublishSyntheticFrame(bool key)
    {
        lock (_lock)
        {
            if (_options.LocalVideo || !CanProduce || Fault.FreezeEncodedFrames) return;
            if (_generationSeen != State.StreamGeneration) ResetEvidence();
            State.EncodedFrameCount++;
            State.LastFrameAtMs = Utc;
            State.FrameAgeMs = 0;
            _lastTick = Tick;
            if (key) { _liveSyncFrameSequence++; _keyTick = _lastTick; }
            RecordFirst();
        }
    }

    private void RecordFirst()
    {
        if (_firstTick < 0) _firstTick = _lastTick;
        if (_sampleStart >= 0 && _lastTick - _sampleStart < 5000) return;
        if (_sampleStart >= 0)
        {
            _measured = 1000d * (State.EncodedFrameCount - _firstCount) / (_lastTick - _sampleStart);
            _sampleEnd = _lastTick;
        }
        _sampleStart = _lastTick;
        _firstCount = State.EncodedFrameCount;
    }

    private async Task ProduceAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1d / Math.Max(1, State.StreamFps)));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                lock (_lock)
                {
                    if (!ManualFrames && !token.IsCancellationRequested)
                        PublishSyntheticFrame(_keyTick < 0 || Tick - _keyTick >= 1000);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    // Called under _lock. Snapshot independently produced data, never generate frames here.
    private void Snapshot()
    {
        if (_generationSeen != State.StreamGeneration) ResetEvidence();
        long now = Tick;
        State.DeviceUptimeMs = now;
        if (State.BatterySampleValid && now - State.BatterySampleAtElapsedMs >= 10000)
            State.BatterySampleAtElapsedMs = now;
        State.BatterySampleAgeMs = Math.Max(0, now - State.BatterySampleAtElapsedMs);
        if (State.LastScreenEventAtElapsedMs >= 0)
            State.LastScreenEventAgeMs = Math.Max(0, now - State.LastScreenEventAtElapsedMs);
        var video = _localVideoSource;
        if (video != null)
        {
            State.RtspClientCount = video.ActiveClientCount;
            if (CanProduce && !Fault.FreezeEncodedFrames)
            {
                long count = video.PublishedFrameCount - _videoBase;
                if (count > State.EncodedFrameCount)
                {
                    State.EncodedFrameCount = count;
                    State.LastFrameAtMs = video.LastFrameAtUtcMilliseconds;
                    _lastTick = now - Math.Max(0, Utc - State.LastFrameAtMs);
                    _liveSyncFrameSequence = Math.Max(0, video.PublishedIdrs - _keyBase);
                    if (_liveSyncFrameSequence > 0) _keyTick = video.LastIdrTick;
                    RecordFirst();
                }
            }
        }
        long age = _lastTick >= 0 ? Math.Max(0, now - _lastTick) :
            State.LastFrameAtMs > 0 ? Math.Max(0, Utc - State.LastFrameAtMs) : -1;
        State.FrameAgeMs = Fault.FreezeEncodedFrames ? Math.Max(State.FrameAgeMs, age) : age;
        long span = _firstTick < 0 ? 0 : Math.Max(0, _lastTick - _firstTick);
        double? rate = _sampleEnd >= 0 && now - _sampleEnd is >= 0 and < 6000 &&
            State.FrameAgeMs is >= 0 and < 1000 && CanProduce && !Fault.FreezeEncodedFrames
            ? _measured : null;
        State.EncoderCadence = State.StreamState != "RUNNING" || !State.CaptureServiceAlive ||
            State.CaptureCleanupInProgress ? null : new
        {
            generation = State.StreamGeneration, profile = "full", cap = "requested",
            powerProfile = State.AgentPowerProfile, classroom = ClassroomMode,
            width = State.StreamWidth, height = State.StreamHeight, targetFps = State.StreamFps,
            bitrate = State.StreamBitrate, codecName = video == null ? "synthetic" : "libx264",
            codecKind = video == null ? "simulated" : "software", codecSelection = "test",
            borrowedUnits = 0, avoidedPayloadBytes = 0L, outputFps = rate,
            outputBuffers = State.EncodedFrameCount, outputSpanMs = span, syncFrames = _liveSyncFrameSequence,
            lastSyncAgeMs = _keyTick < 0 ? -1L : Math.Max(0, now - _keyTick),
            periodicDeferred = 0, periodicSent = 0,
            // Synthetic source. No actual Android socket timings are implied.
            wakeGuard = 435, pushBusyMs = 0L, lastPushMs = -1L, maxPushMs = -1L,
            slowPushes = 0L, liveWriteAgeMs = State.RtspClientCount > 0 ? age : -1L,
            writeTimeouts = 0L, offSkips = 0L, wakeRequests = 0L
        };
    }

    private void SetApp(string pkg, bool open)
    {
        long now = Utc;
        if (open) { _package = pkg; _lastActive = now; }
        _appOpen = open;
        State.LastApp = new
        {
            hasLastApp = _package.Length > 0, packageName = _package, activityName = "",
            appOpen = open, restoreAllowed = open, lastActiveAt = _lastActive,
            lastClosedAt = open ? 0L : now, sleepSnapshotAt = 0L, updatedAt = now
        };
        State.LessonActiveSinceMs = open ? Tick : null;
        State.PerfPackage = open ? new { pkg, version = "sim-1", code = 1L, updated = 1L } : null;
        State.AppLaunchGuard = new { active = false, packageName = _package, foregroundReady = open,
            firstFrameProtectionActive = false, remainingMs = 0L, sessionAgeMs = 0L, persistentSession = false };
    }

    private static bool Option(JsonDocument? doc, string key, bool fallback) =>
        doc != null && doc.RootElement.TryGetProperty(key, out var v) &&
        v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
}
