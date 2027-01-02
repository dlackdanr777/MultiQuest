using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MultiQuest.TestTools;

namespace MultiQuest.AgentSimulator;

public sealed partial class SimulatedAgent : IAsyncDisposable
{
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, SimulatedOperation> _operations =
        new(StringComparer.Ordinal);
    private readonly int _seed;
    private readonly SimulatorOptions _options;
    private LoopbackRtspSource? _localVideoSource;
    private TcpListener? _listener;
    private CancellationTokenSource? _lifetime;
    private Task? _acceptTask;
    private long _requestSequence;
    private long _managerEvidenceRequestSequence;
    private long _stopAllSequence;
    public long StopAllExecuted => Interlocked.Read(ref _stopAllSequence);
    private long _executedCommandSequence;
    private long _nextOperation;
    private long _captureCommandSequence;
    private long _liveSyncCommandSequence;
    private long _liveSyncFrameSequence;
    private string _lastCaptureCommandBody = string.Empty;

    internal SimulatedAgent(
        int index,
        string host,
        int port,
        int seed,
        SimulatorOptions options)
    {
        Index = index;
        Host = host;
        Port = port;
        _seed = seed;
        _options =
            options ??
            throw new ArgumentNullException(
                nameof(options));
        State = CreateInitialState(index);
        var profile = LocalVideoProfile.Parse(options.VideoProfile);
        State.StreamWidth = profile.Width;
        State.StreamHeight = profile.Height;
        State.StreamFps = profile.FramesPerSecond;
        State.StreamBitrate = checked(profile.BitrateKbps * 1000);
        State.ExternalPower = State.IsCharging;
        State.EncodedFrameCount = 0;
        State.LastFrameAtMs = 0;
        State.FrameAgeMs = -1;
        State.BatterySampleAtElapsedMs = State.DeviceUptimeMs = Tick;
        State.PowerSampleAtElapsedMs = Tick;
        _generationSeen = State.StreamGeneration;
        if (!_options.LocalVideo) PublishSyntheticFrame(true);
    }

    public int Index { get; }
    public string Host { get; private set; }
    public int Port { get; private set; }
    public AgentSimulationState State { get; }
    public SimulatorFaultState Fault { get; } = new();
    public bool IsRunning => _listener != null;
    public long RequestCount => Interlocked.Read(ref _requestSequence);
    public long DarkWrites => _localVideoSource?.DarkWrites ?? 0;
    public long PostDarkWrites => _localVideoSource?.PostDarkWrites ?? 0;
    public long RtspPlayRequestCount =>
        _localVideoSource?.PlayRequestCount ?? 0;
    public int LocalVideoEncoderProcessId =>
        _localVideoSource?.EncoderProcessId ?? 0;
    public long ManagerEvidenceRequestCount =>
        Interlocked.Read(ref _managerEvidenceRequestSequence);
    public long ExecutedCommandCount =>
        Interlocked.Read(ref _executedCommandSequence);
    public long CaptureCommandCount =>
        Interlocked.Read(ref _captureCommandSequence);
    public long LiveSyncCommandCount =>
        Interlocked.Read(ref _liveSyncCommandSequence);
    public void SetDisplayState(bool on, long sampledAtElapsedMs, bool idle = false)
    {
        lock (_lock)
        {
            State.MirrorDisplayState = on ? 2 : 1;
            State.Interactive = on;
            State.DeviceIdle = idle;
            State.ClassroomDisplay = new { profile = "auto", state = on ? "idle" : "screen_off",
                held = false, remainingMs = 0L, proximityControl = "not_controlled" };
            if (!on || idle)
            {
                _screenSuppressed = true;
                _localVideoSource?.SetPublishing(false);
                _sampleStart = _sampleEnd = -1;
                _measured = null;
            }
            else if (_screenSuppressed)
            {
                _screenSuppressed = false;
                _localVideoSource?.SetPublishing(CanProduce);
            }
            State.PowerSampleValid = true;
            State.PowerSampleAtElapsedMs = sampledAtElapsedMs;
            State.PowerSampleAgeMs = 0;
            State.LastScreenEvent = on ? "SCREEN_ON" : "SCREEN_OFF";
            State.LastScreenEventAtElapsedMs = sampledAtElapsedMs;
            State.LastScreenEventAgeMs = 0;
        }
    }
    public string LastCaptureCommandBody =>
        Volatile.Read(ref _lastCaptureCommandBody);
    public string DeviceIdAfterNextStatus { get; set; } = string.Empty;
    public bool BoundCommandRoutesSupported { get; set; } = true;
    public bool DisableBoundCommandRoutesAfterNextStatus { get; set; }
    public bool AdvancePowerSamples { get; set; }

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        MoveToAsync(Host, Port, cancellationToken);

    public async Task MoveToAsync(
        string host,
        int port,
        CancellationToken cancellationToken = default)
    {
        await StopHttpAsync();
        Host = host;
        Port = port;
        ApplyEndpoint();
        var listener = new TcpListener(IPAddress.Parse(Host), Port);
        listener.Start();
        if (Port == 0)
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listener = listener;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        State.ManagementNetworkRevision++;
        State.LastManagerRequestAtElapsedMs = 0;
        if (!_options.LocalVideo) _clock = ProduceAsync(_lifetime.Token);
        _acceptTask = AcceptLoopAsync(listener, _lifetime.Token);
        ApplyEndpoint();
        if (_options.LocalVideo &&
            _localVideoSource == null)
        {
            await StartLocalVideoAsync(
                cancellationToken);
        }
    }

    public async Task StopAsync()
    {
        await StopHttpAsync();
        LoopbackRtspSource? source =
            _localVideoSource;
        _localVideoSource = null;
        if (source != null)
            await source.DisposeAsync();
    }

    private async Task StopHttpAsync()
    {
        CancellationTokenSource? lifetime = _lifetime;
        TcpListener? listener = _listener;
        Task? acceptTask = _acceptTask;
        _listener = null;
        _lifetime = null;
        lifetime?.Cancel();
        listener?.Stop();
        if (acceptTask != null)
        {
            try
            {
                await acceptTask.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
        }
        if (_clock != null) await _clock.ConfigureAwait(false);
        _clock = null;
        lifetime?.Dispose();
        _acceptTask = null;
    }

    public void SetFault(NetworkFault mode, int delayMs = 0)
    {
        Fault.Mode = mode;
        Fault.DelayMs = delayMs;
        if (mode == NetworkFault.ConnectionRefused)
            _ = StopHttpAsync();
    }

    public async Task SetStreamStateAsync(
        string state,
        bool advanceFrames = true)
    {
        lock (_lock)
        {
            State.StreamState = state;
            State.UserManuallyStopped =
                state.Equals("STOPPED", StringComparison.OrdinalIgnoreCase);
            if (State.UserManuallyStopped)
            {
                State.AutoCapturePause.Paused = true;
                State.AutoCapturePause.Indefinite = true;
                State.AutoCapturePause.Reason =
                    "MANUAL_STOP";
                State.AutoCapturePause.CaptureIntentRevision++;
                State.AutoCapturePause.PauseUntilMs =
                    long.MaxValue;
                State.AutoCapturePause.RemainingMs =
                    long.MaxValue;
            }
            if (advanceFrames && state == "RUNNING" && !ManualFrames)
                PublishSyntheticFrame(true);
        }
        if (_options.LocalVideo &&
            _localVideoSource != null)
        {
            _localVideoSource
                .SetPublishing(CanProduce);
            _localVideoSource.SetGeneration(
                (int)State.StreamGeneration);
        }
        await Task.CompletedTask;
    }

    public void SetManualCaptureStop(
        string reason = "MANUAL_STOP",
        string? replacementSessionId = null)
    {
        lock (_lock)
        {
            State.StreamState = "STOPPED";
            State.UserManuallyStopped = true;
            State.CaptureServiceAlive = false;
            State.AutoCapturePause.Paused = true;
            State.AutoCapturePause.Indefinite = true;
            State.AutoCapturePause.Reason =
                string.IsNullOrWhiteSpace(reason)
                    ? "MANUAL_STOP"
                    : reason;
            if (!string.IsNullOrWhiteSpace(
                    replacementSessionId))
            {
                State.AutoCapturePause
                    .CaptureIntentSessionId =
                        replacementSessionId;
            }
            State.AutoCapturePause.CaptureIntentRevision++;
            State.AutoCapturePause.PauseUntilMs =
                long.MaxValue;
            State.AutoCapturePause.RemainingMs =
                long.MaxValue;
        }
        _localVideoSource?.SetPublishing(false);
    }

    public async Task ResumeCaptureExplicitlyAsync()
    {
        lock (_lock)
        {
            State.AutoCapturePause.Paused =
                false;
            State.AutoCapturePause.Indefinite =
                false;
            State.AutoCapturePause.Reason =
                string.Empty;
            State.AutoCapturePause
                .CaptureIntentRevision++;
            State.AutoCapturePause.PauseUntilMs =
                0;
            State.AutoCapturePause.RemainingMs =
                0;
            State.StreamGeneration++;
            State.StreamState = "RUNNING";
            State.CaptureServiceAlive = true;
            State.CaptureCleanupInProgress = false;
            State.UserManuallyStopped = false;
            State.ScreenShareApproved = true;
            ResetEvidence();
            ApplyEndpoint();
        }
        _localVideoSource?.SetGeneration(
            (int)State.StreamGeneration);
        _localVideoSource?.SetPublishing(CanProduce);
        await Task.CompletedTask;
    }

    public Task PauseVideoPublishingAsync()
    {
        lock (_lock)
        {
            _paused = true;
            _localVideoSource?.SetPublishing(false);
        }
        return Task.CompletedTask;
    }

    public Task ResumeVideoPublishingAsync()
    {
        lock (_lock)
        {
            _paused = false;
            _localVideoSource?.SetPublishing(CanProduce);
        }
        return Task.CompletedTask;
    }

    public async Task DisconnectVideoClientsAsync()
    {
        if (_localVideoSource != null)
            await _localVideoSource
                .DisconnectClientsAsync();
    }

    public void SetFrameCounterFrozen(bool frozen)
    {
        Fault.FreezeEncodedFrames = frozen;
    }

    public void AdvanceVideoGeneration()
    {
        lock (_lock)
        {
            State.StreamGeneration++;
            ResetEvidence();
            ApplyEndpoint();
            _localVideoSource?.SetGeneration(
                (int)State.StreamGeneration);
        }
    }

    public async Task DisconnectAsync()
    {
        Fault.Mode = NetworkFault.ConnectionRefused;
        await StopHttpAsync();
    }

    public Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        Fault.Mode = NetworkFault.None;
        return StartAsync(cancellationToken);
    }

    public SimulatorManifestAgent ManifestEntry =>
        new()
        {
            Index = Index,
            Host = Host,
            Port = Port,
            DeviceId = State.DeviceId,
            Name = State.DeviceName,
            RtspHost =
                _localVideoSource?.Host ??
                string.Empty,
            RtspPort =
                _localVideoSource?.RtspPort ??
                0,
            Source =
                _localVideoSource == null
                    ? string.Empty
                    : "local-rtsp"
        };

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task StartLocalVideoAsync(
        CancellationToken cancellationToken)
    {
        int rtspPort = State.RtspPort;
        int rtpPort = rtspPort + 10_000 <= 65535
            ? rtspPort + 10_000
            : rtspPort - 10_000;
        string outputRoot =
            string.IsNullOrWhiteSpace(
                _options.VideoOutputRoot)
                ? Path.Combine(
                    Path.GetTempPath(),
                    "MultiQuest-LocalVideo")
                : _options.VideoOutputRoot;
        var source =
            new LoopbackRtspSource(
                new LoopbackRtspSourceOptions
                {
                    RtspPort = rtspPort,
                    RtpPort = rtpPort,
                    SourceId = State.DeviceId,
                    TestDarkInterval = Index == 12 && _seed == 303 &&
                        Environment.GetEnvironmentVariable("MQ06Z_TEST_DARK_13") == "1",
                    Generation =
                        (int)State.StreamGeneration,
                    Profile =
                        LocalVideoProfile.Parse(
                            _options.VideoProfile),
                    FfmpegPath =
                        _options.FfmpegPath,
                    OutputDirectory =
                        Path.Combine(
                            outputRoot,
                            $"agent-{Index + 1:D2}")
                });
        try
        {
            await source.StartAsync(
                cancellationToken);
            _localVideoSource = source;
        }
        catch
        {
            await source.DisposeAsync();
            throw;
        }
    }

    private AgentSimulationState CreateInitialState(int index)
    {
        var random = new Random(_seed + index * 7919);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string identitySource = $"mq-simulator:{_seed}:{index}";
        string id = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(identitySource)))[..16];
        string name = $"Quest-Sim-{index + 1:D2}";
        return new AgentSimulationState
        {
            DeviceName = name,
            DeviceNameUpdatedAtMs = now,
            DeviceId = id,
            DeviceIdReason = "deterministic-test-id",
            Serial = $"MQSIM{index + 1:D6}",
            Battery = 55 + (index * 7 + _seed) % 45,
            IsCharging = index % 3 == 0,
            ChargingStatus = index % 3 == 0 ? "Charging" : "Discharging",
            StreamGeneration = 1 + index,
            EncodedFrameCount = 0,
            LastFrameAtMs = 0,
            StateDurationMs = 10_000,
            ActiveCaptureOperationId = $"op-capture-{index + 1}",
            LatestOperation = new SimulatedOperation
            {
                OperationId = $"op-initial-{index + 1}",
                AcceptedAtMs = now,
                UpdatedAtMs = now,
                CompletedAtMs = now
            },
            AutoCapturePause =
                new SimulatedCapturePauseStatus
                {
                    CaptureIntentSessionId =
                        $"sim-{id}",
                    CaptureIntentRevision = 1
                }
        };
    }

    private void ApplyEndpoint()
    {
        State.Ip = Host;
        State.StatusPort = Port;
        State.RtspPort = Port + 10_000 <= 65535
            ? Port + 10_000
            : Port - 10_000;
        State.RtspUrl = Host is "" or "0.0.0.0" ? "" :
            $"rtsp://{Host}:{State.RtspPort}/live/{State.StreamGeneration}";
    }

    private async Task AcceptLoopAsync(
        TcpListener listener,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            _ = HandleClientSafelyAsync(client, cancellationToken);
        }
    }

    private async Task HandleClientSafelyAsync(
        TcpClient client,
        CancellationToken cancellationToken)
    {
        try
        {
            await HandleClientAsync(client, cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException)
        {
        }
        catch (SocketException)
        {
        }
    }

    private async Task HandleClientAsync(
        TcpClient client,
        CancellationToken serverCancellation)
    {
        using (client)
        {
            client.NoDelay = true;
            NetworkStream stream = client.GetStream();
            HttpRequest? request = await ReadRequestAsync(
                stream,
                serverCancellation);
            if (request == null)
                return;

            long sequence = Interlocked.Increment(ref _requestSequence);
            long revision = State.ManagementNetworkRevision;
            bool evidence = request.Method == "GET" &&
                (request.Path is "/" or "/status") &&
                request.Headers.TryGetValue(
                    "X-MultiQuest-Manager",
                    out string? managerValue) &&
                managerValue == "MultiQuest-1";
            if (evidence)
            {
                Interlocked.Increment(
                    ref _managerEvidenceRequestSequence);
            }
            if (!await ApplyPreResponseFaultAsync(
                    client,
                    sequence,
                    serverCancellation))
            {
                return;
            }

            (int status, string contentType, string body) =
                await RouteAsync(request, serverCancellation);

            if (Fault.Mode == NetworkFault.InvalidJson &&
                request.Path == "/status")
            {
                body = "{\"ok\":true,\"apiVersion\":";
                status = 200;
            }
            else if (Fault.Mode == NetworkFault.HttpError &&
                request.Path == "/status")
            {
                status = 503;
                body = "{\"ok\":false,\"error\":\"simulated_http_error\"}";
            }
            else if (Fault.Mode == NetworkFault.MissingRequiredFields &&
                request.Path == "/status")
            {
                JsonObject incomplete =
                    JsonNode.Parse(body)!.AsObject();
                incomplete.Remove("deviceId");
                incomplete.Remove("streamState");
                body = incomplete.ToJsonString();
            }

            if (Fault.Mode == NetworkFault.CloseDuringResponse)
            {
                byte[] partial = Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 {status} Test\r\nContent-Length: 999999\r\n" +
                    "Connection: close\r\n\r\n{\"ok\"");
                await stream.WriteAsync(partial, serverCancellation);
                client.Close();
                return;
            }

            byte[] payload = Encoding.UTF8.GetBytes(body);
            string head =
                $"HTTP/1.1 {status} {ReasonPhrase(status)}\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {payload.Length}\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), serverCancellation);
            if (Fault.Mode == NetworkFault.ResponseBodyTimeout)
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(10),
                    serverCancellation);
                return;
            }
            if (request.Method != "HEAD")
                await stream.WriteAsync(payload, serverCancellation);
            await stream.FlushAsync(serverCancellation);
            if (evidence && status == 200)
                lock (_lock)
                    if (State.ManagementNetworkRevision == revision) State.LastManagerRequestAtElapsedMs = Tick;
        }
    }

    private async Task<bool> ApplyPreResponseFaultAsync(
        TcpClient client,
        long sequence,
        CancellationToken cancellationToken)
    {
        int delay = Fault.Mode switch
        {
            NetworkFault.Delay => Fault.DelayMs > 0 ? Fault.DelayMs : 100,
            NetworkFault.Timeout => 10_000,
            NetworkFault.LateResponse => 3_000,
            _ => 0
        };
        if (delay > 0)
            await Task.Delay(delay, cancellationToken);

        bool drop = Fault.Mode == NetworkFault.IntermittentDrop &&
            sequence % Math.Max(2, Fault.DropEveryNthRequest) == 0;
        if (!drop && Fault.Mode != NetworkFault.IntermittentDrop)
            return true;
        if (Fault.Mode == NetworkFault.IntermittentDrop && !drop)
            return true;

        client.Close();
        return false;
    }

    private async Task<(int, string, string)> RouteAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Method == "OPTIONS")
            return (204, "text/plain", string.Empty);

        if (request.Method == "HEAD" && (request.Path is "/" or "/status"))
            return (200, "application/json", "");
        if (request.Method == "GET" && request.Path == "/logs")
            return (200, "application/json", "{\"ok\":true,\"count\":0,\"simulated\":true,\"logs\":[]}");
        if (request.Method == "GET" &&
            request.Path is "/" or "/status")
        {
            string json;
            lock (_lock)
            {
                if (AdvancePowerSamples)
                {
                    State.PowerSampleValid = true;
                    State.PowerSampleAtElapsedMs =
                        Environment.TickCount64;
                    State.PowerSampleAgeMs = 0;
                }
                Snapshot();
                json = State.ToJson();
                if (!string.IsNullOrWhiteSpace(
                        DeviceIdAfterNextStatus))
                {
                    State.DeviceId = DeviceIdAfterNextStatus;
                    DeviceIdAfterNextStatus = string.Empty;
                }
                if (DisableBoundCommandRoutesAfterNextStatus)
                {
                    BoundCommandRoutesSupported = false;
                    DisableBoundCommandRoutesAfterNextStatus = false;
                }
            }
            return (200, "application/json", json);
        }

        if (request.Method == "GET" && request.Path == "/health")
            return (200, "text/plain", "ok");
        if (request.Method == "GET" && request.Path == "/operations/latest")
            return (200, "application/json", JsonSerializer.Serialize(
                new { ok = true, operation = State.LatestOperation },
                SimulatorJson.Options));
        if (request.Method == "GET" &&
            request.Path.StartsWith("/operations/", StringComparison.Ordinal))
        {
            string id = request.Path["/operations/".Length..];
            if (_operations.TryGetValue(id, out SimulatedOperation? operation) ||
                State.LatestOperation.OperationId == id)
            {
                operation ??= State.LatestOperation;
                return (200, "application/json", JsonSerializer.Serialize(
                    new { ok = true, operation },
                    SimulatorJson.Options));
            }

            return (404, "application/json",
                "{\"ok\":false,\"error\":\"operation_not_found\"}");
        }

        if (request.Method == "POST" &&
            request.Path.StartsWith("/command/", StringComparison.Ordinal))
        {
            string commandPath = request.Path;
            const string boundPrefix = "/command/target/";
            string? boundDeviceId = null;
            if (commandPath.StartsWith(
                    boundPrefix,
                    StringComparison.Ordinal))
            {
                if (!BoundCommandRoutesSupported)
                {
                    return (404, "application/json",
                        "{\"ok\":false,\"error\":\"unknown_command\"}");
                }
                string remainder =
                    commandPath[boundPrefix.Length..];
                int separator =
                    remainder.IndexOf('/');
                if (separator <= 0 ||
                    separator >= remainder.Length - 1)
                {
                    return (404, "application/json",
                        "{\"ok\":false,\"error\":\"unknown_command\"}");
                }

                boundDeviceId =
                    remainder[..separator];
                commandPath =
                    "/command/" +
                    remainder[(separator + 1)..];
            }

            if (!KnownCommandPaths.Contains(commandPath))
            {
                return (404, "application/json",
                    "{\"ok\":false,\"error\":\"unknown_command\"}");
            }
            if (request.Headers.TryGetValue(
                    "X-MultiQuest-Expected-DeviceId",
                    out string? expectedDeviceId) &&
                (
                    !string.Equals(
                        expectedDeviceId,
                        State.DeviceId,
                        StringComparison.OrdinalIgnoreCase) ||
                    boundDeviceId != null &&
                    !string.Equals(
                        boundDeviceId,
                        expectedDeviceId,
                        StringComparison.OrdinalIgnoreCase)
                ))
            {
                return (409, "application/json",
                    JsonSerializer.Serialize(
                        new
                        {
                            ok = false,
                            error = "device_identity_mismatch",
                            expected = expectedDeviceId,
                            observed = State.DeviceId
                        },
                        SimulatorJson.Options));
            }
            if (boundDeviceId != null &&
                !request.Headers.ContainsKey(
                    "X-MultiQuest-Expected-DeviceId"))
            {
                return (409, "application/json",
                    "{\"ok\":false," +
                    "\"error\":\"device_identity_mismatch\"}");
            }
            Interlocked.Increment(
                ref _executedCommandSequence);
            return await HandleCommandAsync(
                commandPath == request.Path
                    ? request
                    : new HttpRequest
                    {
                        Method = request.Method,
                        Path = commandPath,
                        Headers = request.Headers,
                        Body = request.Body
                    },
                cancellationToken);
        }

        return (404, "application/json",
            "{\"ok\":false,\"error\":\"not_found\"}");
    }

    private async Task<(int, string, string)> HandleCommandAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        JsonDocument? body = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(request.Body))
                body = JsonDocument.Parse(request.Body);
        }
        catch (JsonException)
        {
            return (400, "application/json",
                "{\"ok\":false,\"error\":\"invalid_json\"}");
        }

        using (body)
        {
            if (body != null && body.RootElement.ValueKind != JsonValueKind.Object)
                return (400, "application/json", "{\"ok\":false,\"error\":\"invalid_json\"}");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string operationId =
                $"sim-op-{Index + 1}-{Interlocked.Increment(ref _nextOperation)}";
            var operation = new SimulatedOperation
            {
                Accepted = true,
                Completed = true,
                OperationId = operationId,
                Type = request.Path["/command/".Length..],
                State = "COMPLETED",
                AcceptedAtMs = now,
                UpdatedAtMs = now,
                CompletedAtMs = now
            };
            string responseState = "COMPLETED";

            lock (_lock)
            {
                bool fail = Fault.FailCommandsAfterAcceptance ||
                    (request.Path == "/command/appCommand" && Fault.RejectLessonBeforeDispatch);
                if (request.Path is "/command/launch" or "/command/stop" or "/command/home" or
                    "/command/stopAllStoryWing" or "/command/appCommand") _retry = null;
                bool pending = Fault.OldCommandResponse;
                string pkg = BodyString(body, "packageName");
                string expected = BodyString(body, "expectedDeviceId");
                string cmd = BodyString(body, "command");
                string requestKey = BodyString(body, "requestId");
                operation.Target = pkg;
                if (request.Headers.TryGetValue("X-MultiQuest-Expected-DeviceId", out var guard) &&
                    (!State.DeviceIdAvailable || !string.Equals(guard, State.DeviceId, StringComparison.OrdinalIgnoreCase)))
                    return Reject(409, "device_identity_mismatch");
                if (request.Path == "/command/launch" && _armedPackage == pkg && _armedDevice == State.DeviceId)
                {
                    _armedPackage = _armedDevice = null;
                    fail = true;
                }
                if (fail || pending)
                {
                    // A failed or still pending operation has not changed application state.
                    operation.CompletedAtMs = 0;
                }
                else if (request.Path == "/command/testFailNextLaunchBeforeDispatch")
                {
                    if (string.IsNullOrWhiteSpace(pkg) || !expected.Equals(State.DeviceId, StringComparison.OrdinalIgnoreCase))
                        return Reject(400, "invalid_test_fault");
                    if (!EnableDebugFaults) return Reject(404, "debug_fault_unavailable");
                    _armedPackage = pkg;
                    _armedDevice = State.DeviceId;
                }
                else if (request.Path is "/command/retryRejectedLesson" or "/command/retryFailedLaunch")
                {
                    bool lesson = request.Path == "/command/retryRejectedLesson";
                    string previous = BodyString(body, "failedOperationId");
                    if (string.IsNullOrWhiteSpace(pkg) || pkg != pkg.Trim() || string.IsNullOrWhiteSpace(previous) ||
                        string.IsNullOrWhiteSpace(expected) ||
                        (lesson && (body == null || body.RootElement.EnumerateObject().Count() != 5 ||
                            string.IsNullOrWhiteSpace(cmd) || string.IsNullOrWhiteSpace(requestKey))))
                        return Reject(400, "invalid_json");
                    if (!expected.Equals(State.DeviceId, StringComparison.OrdinalIgnoreCase))
                        return Reject(409, "device_identity_mismatch");
                    if (_retry is not { } saved || saved.Id != previous || saved.Package != pkg ||
                        saved.Device != State.DeviceId || saved.Lesson != lesson || saved.Revision != State.ManagementNetworkRevision ||
                        Tick - saved.Created is < 0 or > 30000 ||
                        (lesson && (saved.Command != cmd || saved.Request != requestKey || !_appOpen || _package != pkg)))
                        return Reject(409, lesson ? "stale_lesson_retry" : "stale_launch_retry");
                    _retry = null;
                    if (lesson) LastAppCommand = cmd;
                    else SetApp(pkg, true);
                    operation.Details = new { simulated = true, replayOf = previous, appAckVerified = false };
                }
                else if (request.Path == "/command/setDeviceName")
                {
                    string name = BodyString(body, "deviceName");
                    bool clear = BodyBoolean(body, "explicitClear") || BodyBoolean(body, "clear");
                    name = new string(name.Trim().Where(ch => !char.IsControl(ch)).Take(64).ToArray()).Trim();
                    if (!clear && (name.Length == 0 || name.Any(char.IsControl)))
                        return (400, "application/json", "{\"ok\":false,\"error\":\"invalid_device_name\"}");
                    State.DeviceName = clear ? "Quest3_" + new string(State.DeviceId.Take(4).ToArray()) : name;
                    State.DeviceNameSource = clear ? "generated" : "custom";
                    State.DeviceNameExplicitlyCleared = clear;
                    State.DeviceNameRevision++;
                    State.DeviceNameUpdatedAtMs = now;
                }
                else if (request.Path == "/command/liveSync")
                {
                    long generation = -1;
                    if (body != null &&
                        body.RootElement.TryGetProperty(
                            "generation",
                            out JsonElement generationElement) &&
                        generationElement.ValueKind ==
                            JsonValueKind.Number)
                    {
                        generationElement.TryGetInt64(
                            out generation);
                    }
                    string expectedDeviceId =
                        BodyString(body, "expectedDeviceId");
                    lock (_lock)
                    {
                        if (generation <= 0 ||
                            generation != State.StreamGeneration ||
                            string.IsNullOrWhiteSpace(
                                expectedDeviceId) ||
                            !string.Equals(
                                expectedDeviceId,
                                State.DeviceId,
                                StringComparison.OrdinalIgnoreCase) ||
                            State.StreamState != "RUNNING" ||
                            State.UserManuallyStopped ||
                            State.AutoCapturePause.Paused ||
                            State.MirrorDisplayState == 1 ||
                            !State.CaptureServiceAlive ||
                            !State.Interactive ||
                            State.DeviceIdle)
                        {
                            return (409, "application/json",
                                "{\"ok\":false,\"accepted\":false,\"completed\":false,\"retryable\":false,\"error\":\"live_sync_blocked\",\"message\":\"Session unavailable\"}");
                        }
                    }
                    Interlocked.Increment(
                        ref _liveSyncCommandSequence);
                    // Only a subsequent synthetic key event or published IDR is evidence.
                }
                else if (request.Path == "/command/restartCapture" ||
                    request.Path == "/command/startCaptureUi")
                {
                    Interlocked.Increment(
                        ref _captureCommandSequence);
                    Volatile.Write(
                        ref _lastCaptureCommandBody,
                        request.Body);
                    bool accepted;
                    bool asleep;
                    lock (_lock)
                    {
                        accepted =
                            IsCaptureCommandAuthorized(body);
                        asleep =
                            accepted &&
                            (Fault.CaptureCommandAsleepOnce || !State.Interactive || State.DeviceIdle || State.MirrorDisplayState == 1);
                        if (asleep)
                        {
                            Fault.CaptureCommandAsleepOnce =
                                false;
                        }
                        if (accepted && !asleep)
                        {
                            if (State.AutoCapturePause.Paused)
                            {
                                State.AutoCapturePause
                                    .CaptureIntentRevision++;
                            }
                            State.AutoCapturePause.Paused =
                                false;
                            State.AutoCapturePause.Indefinite =
                                false;
                            State.AutoCapturePause.Reason =
                                string.Empty;
                            State.AutoCapturePause.PauseUntilMs =
                                0;
                            State.AutoCapturePause.RemainingMs =
                                0;
                            State.StreamGeneration++;
                            State.StreamState = "RUNNING";
                            State.CaptureServiceAlive = true;
                            State.CaptureCleanupInProgress =
                                false;
                            State.UserManuallyStopped = false;
                            State.ScreenShareApproved = true;
                            ResetEvidence();
                            ApplyEndpoint();
                        }
                    }
                    if (
                        accepted &&
                        !asleep)
                    {
                        _localVideoSource?.SetGeneration(
                            (int)State.StreamGeneration);
                        _localVideoSource?.SetPublishing(CanProduce);
                    }

                    if (!accepted)
                    {
                        return (409, "application/json",
                            "{\"ok\":false," +
                            "\"accepted\":false," +
                            "\"completed\":false," +
                            "\"retryable\":false," +
                            "\"error\":\"capture_manually_stopped\"," +
                            "\"message\":\"Capture intent is stale\"}");
                    }

                    if (asleep)
                    {
                        return (503, "application/json",
                            "{\"ok\":false," +
                            "\"accepted\":false," +
                            "\"completed\":false," +
                            "\"retryable\":true," +
                            "\"error\":\"device_asleep\"," +
                            "\"retryAfterMs\":5000," +
                            "\"message\":\"Device is not interactive\"}");
                    }

                }
                else if (request.Path is "/command/launch" or "/command/stop")
                {
                    pkg = pkg.Trim();
                    if (pkg.Length == 0)
                        return (400, "application/json", "{\"ok\":false,\"error\":\"bad_request\"}");
                    operation.Target = pkg;
                    if (request.Path == "/command/launch") SetApp(pkg, true);
                    else
                    {
                        if (_appOpen && _package == pkg) SetApp(pkg, false);
                        if (Option(body, "disableUi", true)) SetManualCaptureStop("APP_STOP_UI_DISABLED");
                    }
                }
                else if (request.Path is "/command/stopAllStoryWing" or "/command/home")
                {
                    if (request.Path == "/command/stopAllStoryWing") Interlocked.Increment(ref _stopAllSequence);
                    if (request.Path == "/command/home" || _package.StartsWith("com.StoryWing.", StringComparison.OrdinalIgnoreCase))
                        SetApp(_package, false);
                    State.LatestError = string.Empty;
                }
                else if (request.Path == "/command/wake") SetDisplayState(true, Tick);
                else if (request.Path == "/command/appCommand")
                {
                    operation.Target = BodyString(body, "packageName");
                    LastAppCommand = BodyString(body, "command");
                    operation.Details = new { simulated = true, dispatched = true, appAckVerified = false };
                }
                else if (request.Path == "/command/keepAwake")
                {
                    State.KeepAliveEnabled = Option(body, "enabled", true);
                    if (!State.KeepAliveEnabled) KeepAwakeVisible = false;
                }
                else if (request.Path == "/command/showKeepAwake") KeepAwakeVisible = true;
                else if (request.Path == "/command/hideKeepAwake") KeepAwakeVisible = false;

                if (fail)
                {
                    if (request.Path == "/command/launch" ||
                        (request.Path == "/command/appCommand" && Fault.RejectLessonBeforeDispatch))
                    {
                        _retry = new RetryRecord(operationId, pkg, State.DeviceId, request.Path == "/command/appCommand",
                            cmd, requestKey, Tick, State.ManagementNetworkRevision);
                    }
                    operation.CompletedAtMs = now;
                    operation.Completed = false;
                    operation.Failed = true;
                    operation.Retryable = _retry?.Id == operationId;
                    operation.State = "FAILED";
                    operation.Message = "simulated execution failure";
                    responseState = "FAILED";
                }
                else if (pending)
                {
                    responseState = "ACCEPTED";
                    operation.Completed = false;
                    operation.State = "ACCEPTED";
                }

                _operations[operationId] = operation;
                State.LatestOperation = operation;
                if (operation.Completed && (request.Path is "/command/restartCapture" or "/command/startCaptureUi"))
                {
                    State.ActiveCaptureOperationId = operationId;
                    State.CaptureRecovery = new CaptureRecoveryStatus { RecoveryGeneration = State.StreamGeneration };
                }
            }
            if (Fault.LoseCommandResponse)
            {
                await Task.Delay(10, cancellationToken);
                throw new IOException("simulated lost command response");
            }

            var response = new
            {
                ok = !operation.Failed,
                accepted = true,
                completed = operation.Completed,
                operationId,
                state = responseState,
                streamGeneration = State.StreamGeneration,
                retryable = operation.Retryable,
                error = operation.Failed ? "execution_failed" : string.Empty,
                message = operation.Message
            };
            return (
                operation.Failed
                    ? 500
                    : operation.Completed
                        ? 200
                        : 202,
                "application/json",
                JsonSerializer.Serialize(response, SimulatorJson.Options));
        }
    }

    private static string BodyString(JsonDocument? body, string name) =>
        body != null &&
        body.RootElement.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private bool IsCaptureCommandAuthorized(
        JsonDocument? body)
    {
        bool explicitlyAllowed =
            BodyBoolean(
                body,
                "allowManualStopResume");
        JsonElement sessionElement = default;
        JsonElement revisionElement = default;
        bool hasSession =
            body != null &&
            body.RootElement.TryGetProperty(
                "expectedCaptureIntentSessionId",
                out sessionElement);
        bool hasRevision =
            body != null &&
            body.RootElement.TryGetProperty(
                "expectedCaptureIntentRevision",
                out revisionElement);
        bool hasContract =
            hasSession || hasRevision;
        string session =
            hasSession &&
            sessionElement.ValueKind ==
                JsonValueKind.String
                ? sessionElement.GetString()?.Trim() ??
                    string.Empty
                : string.Empty;
        long revision = -1;
        bool validRevision =
            hasRevision &&
            revisionElement.ValueKind ==
                JsonValueKind.Number &&
            revisionElement.TryGetInt64(out revision) &&
            revision >= 0;
        if (hasContract &&
            (!hasSession ||
             !hasRevision ||
             string.IsNullOrWhiteSpace(session) ||
             !validRevision ||
             !string.Equals(
                 session,
                 State.AutoCapturePause
                     .CaptureIntentSessionId,
                 StringComparison.Ordinal) ||
             revision !=
                 State.AutoCapturePause
                     .CaptureIntentRevision))
        {
            return false;
        }

        bool explicitlyStopped =
            State.AutoCapturePause.Paused &&
            State.AutoCapturePause.Indefinite &&
            (
                State.AutoCapturePause.Reason.Contains(
                    "MANUAL_STOP",
                    StringComparison.OrdinalIgnoreCase) ||
                State.AutoCapturePause.Reason.Contains(
                    "APP_STOP",
                    StringComparison.OrdinalIgnoreCase) ||
                State.AutoCapturePause.Reason.Contains(
                    "STOP_ALL",
                    StringComparison.OrdinalIgnoreCase) ||
                State.AutoCapturePause.Reason.Contains(
                    "UI_DISABLED",
                    StringComparison.OrdinalIgnoreCase)
            );
        return !explicitlyStopped ||
            explicitlyAllowed && hasContract;
    }

    private static bool BodyBoolean(JsonDocument? body, string name) =>
        body != null &&
        body.RootElement.TryGetProperty(name, out JsonElement value) &&
        (value.ValueKind is JsonValueKind.True or JsonValueKind.False) &&
        value.GetBoolean();

    private static async Task<HttpRequest?> ReadRequestAsync(
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        byte[] bytes = new byte[4096];
        while (buffer.Length < 256 * 1024)
        {
            int count = await stream.ReadAsync(bytes, cancellationToken);
            if (count <= 0)
                return null;
            buffer.Write(bytes, 0, count);
            byte[] all = buffer.ToArray();
            int headerEnd = IndexOf(all, "\r\n\r\n"u8);
            if (headerEnd < 0)
                continue;

            string headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
            string[] lines = headerText.Split(
                "\r\n",
                StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
                return null;
            string[] requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2)
                return null;
            int contentLength = 0;
            var headers = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.Skip(1))
            {
                string[] parts = line.Split(':', 2);
                if (parts.Length != 2)
                    continue;
                headers[parts[0].Trim()] = parts[1].Trim();
                if (parts[0].Equals(
                        "Content-Length",
                        StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(parts[1], out contentLength);
                }
            }

            int bodyStart = headerEnd + 4;
            int wanted = bodyStart + contentLength;
            while (all.Length < wanted)
            {
                count = await stream.ReadAsync(bytes, cancellationToken);
                if (count <= 0)
                    return null;
                buffer.Write(bytes, 0, count);
                all = buffer.ToArray();
            }

            return new HttpRequest
            {
                Method = requestLine[0].ToUpperInvariant(),
                Path = requestLine[1].Split('?', 2)[0],
                Headers = headers,
                Body = contentLength > 0
                    ? Encoding.UTF8.GetString(
                        all,
                        bodyStart,
                        contentLength)
                    : string.Empty
            };
        }

        return null;
    }

    private static int IndexOf(byte[] source, ReadOnlySpan<byte> pattern)
    {
        for (int index = 0; index <= source.Length - pattern.Length; index++)
        {
            if (source.AsSpan(index, pattern.Length).SequenceEqual(pattern))
                return index;
        }
        return -1;
    }

    private static string ReasonPhrase(int status) =>
        status switch
        {
            200 => "OK",
            202 => "Accepted",
            204 => "No Content",
            400 => "Bad Request",
            404 => "Not Found",
            409 => "Conflict",
            500 => "Internal Server Error",
            503 => "Service Unavailable",
            _ => "Result"
        };

    private static readonly HashSet<string> KnownCommandPaths =
        new(StringComparer.Ordinal)
        {
            "/command/retryFailedLaunch",
            "/command/retryRejectedLesson",
            "/command/testFailNextLaunchBeforeDispatch",
            "/command/launch",
            "/command/stop",
            "/command/stopAllStoryWing",
            "/command/home",
            "/command/restartCapture",
            "/command/startCaptureUi",
            "/command/liveSync",
            "/command/appCommand",
            "/command/wake",
            "/command/keepAwake",
            "/command/showKeepAwake",
            "/command/hideKeepAwake",
            "/command/setDeviceName"
        };

    private sealed class HttpRequest
    {
        public string Method { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public IReadOnlyDictionary<string, string> Headers { get; init; } =
            new Dictionary<string, string>();
        public string Body { get; init; } = string.Empty;
    }
}
