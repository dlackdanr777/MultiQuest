using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using MultiQuest.AgentSimulator;
using MultiQuest.TestTools;
using MultiQuest_Management;

internal static partial class Program
{
    private static async Task LocalVideoIntegrationAsync(
        int requestedCount,
        string[] args)
    {
        if (!global::MultiQuest_Management.Hf31T.ValidCount(requestedCount))
            throw new ArgumentOutOfRangeException(
                nameof(requestedCount),
                "로컬 실제 영상은 1~20대 범위만 지원합니다.");

        int durationMinutes =
            IntOption(
                args,
                "--duration-minutes",
                0);
        int durationSeconds =
            durationMinutes > 0
                ? durationMinutes * 60
                : IntOption(
                    args,
                    "--duration-seconds",
                    180);
        if (durationSeconds < 30)
            throw new ArgumentOutOfRangeException(
                nameof(durationSeconds),
                "실제 영상 시험은 30초 이상이어야 합니다.");

        string profile =
            Option(args, "--profile") ??
            "640x360-12";
        bool sleepGuard =
            Array.Exists(
                args,
                value =>
                    value ==
                    "--mq-test-sleep-guard");
        if (sleepGuard &&
            requestedCount != 13)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedCount),
                "SleepGuard 실제 검증은 13대를 사용해야 합니다.");
        }
        int sourceOutageSeconds =
            IntOption(
                args,
                "--source-outage-seconds",
                0);
        string scenarioRoot =
            Path.Combine(
                _output,
                "local-video-runtime");
        string manifest =
            Path.Combine(
                scenarioRoot,
                "manifest.json");
        string managerRoot =
            Path.Combine(
                scenarioRoot,
                "manager");
        Directory.CreateDirectory(
            scenarioRoot);

        int basePort =
            FindFreeLocalVideoBasePort(
                requestedCount);
        await using AgentSimulatorFleet fleet =
            await AgentSimulatorFleet.StartAsync(
                new SimulatorOptions
                {
                    Count = requestedCount,
                    BasePort = basePort,
                    SameIp = true,
                    Seed = 303,
                    ManifestPath = manifest,
                    LocalVideo = true,
                    VideoProfile = profile,
                    FfmpegPath =
                        Option(args, "--ffmpeg") ??
                        string.Empty,
                    VideoOutputRoot =
                        Path.Combine(
                            scenarioRoot,
                            "sources")
                });

        string managerPath =
            Path.Combine(
                AppContext.BaseDirectory,
                "MultiQuest-Management.exe");
        Require(
            File.Exists(managerPath),
            "Manager 실행 파일이 없습니다.");
        List<string> managerArgs =
        [
            "--mq-test-mode",
            "--mq-test-manifest",
            manifest,
            "--mq-test-data-root",
            managerRoot,
            "--mq-test-exit-after-ms",
            ((durationSeconds + 60) * 1000)
                .ToString(),
            "--mq-test-video-mode",
            "ProductTile",
            "--mq-test-product-tile-stage",
            "Video"
        ];
        string? nightTitle =
            Option(args, "--mq-test-night-title");
        if (!string.IsNullOrWhiteSpace(nightTitle))
        {
            managerArgs.Add("--mq-test-night-title");
            managerArgs.Add(nightTitle);
        }
        bool sharedMirror =
            Array.Exists(
                args,
                value =>
                    value ==
                    "--mq-test-shared-mirror");
        bool parkedJoin =
            Array.Exists(
                args,
                value =>
                    value ==
                    "--mq-test-parked-join");
        bool liveSync =
            Array.Exists(
                args,
                value =>
                    value ==
                    "--mq-test-live-sync");
        if (sharedMirror)
        {
            managerArgs.Add(
                "--mq-test-shared-mirror");
        }
        if (parkedJoin)
            managerArgs.Add(
                "--mq-test-parked-join");
        if (liveSync)
            managerArgs.Add(
                "--mq-test-live-sync");
        bool longIsolation =
            durationMinutes >= 240 &&
            requestedCount == 2;
        if (longIsolation)
            managerArgs.Add(
                "--mq-test-long-receive-isolation");

        Process? manager = null;
        using var processJob =
            new WindowsOwnedProcessJob();
        var checkpoints =
            new List<LocalVideoCheckpoint>();
        var resourceSamples =
            new List<LocalVideoResourceSample>();
        DateTimeOffset lastResourceUtc =
            DateTimeOffset.UtcNow;
        TimeSpan lastManagerCpu =
            TimeSpan.Zero;
        var lastEncoderCpu =
            new Dictionary<int, TimeSpan>();
        try
        {
            manager = StartProcess(
                managerPath,
                managerArgs);
            processJob.Assign(manager);
            if (parkedJoin)
            {
                fleet.Agents[0]
                    .AdvancePowerSamples = true;
            }
            await WaitForDecodedBaselineAsync(
                managerRoot,
                fleet,
                manager,
                TimeSpan.FromSeconds(
                    parkedJoin ? 90 : 45));
            long[] baselinePlayRequests =
                sharedMirror || sleepGuard || parkedJoin || liveSync
                    ? fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.RtspPlayRequestCount)
                        .ToArray()
                    : [];
            long[] baselineCaptureCommands =
                sharedMirror || sleepGuard || parkedJoin || liveSync
                    ? fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.CaptureCommandCount)
                        .ToArray()
                    : [];

            lastResourceUtc =
                DateTimeOffset.UtcNow;
            manager.Refresh();
            lastManagerCpu =
                manager.TotalProcessorTime;
            foreach (SimulatedAgent agent in
                     fleet.Agents)
            {
                int pid =
                    agent.LocalVideoEncoderProcessId;
                if (pid <= 0)
                    continue;
                try
                {
                    using Process encoder =
                        Process.GetProcessById(pid);
                    lastEncoderCpu[pid] =
                        encoder.TotalProcessorTime;
                }
                catch (ArgumentException)
                {
                }
            }

            IReadOnlyDictionary<string, int>
                baselinePlayerGenerations =
                ReadBaselinePlayerGenerations(
                    managerRoot,
                    requestedCount);
            JsonElement sleepBaseline =
                sleepGuard
                    ? ReadManagerSnapshot(managerRoot)
                    : default;
            var sleepObservations =
                new List<object>();
            Stopwatch clock =
                Stopwatch.StartNew();
            var fired = new HashSet<int>();
            int checkpointSeconds = 30;
            int nextCheckpoint =
                durationSeconds >= 1800
                    ? Math.Min(
                        300,
                        durationSeconds)
                    : Math.Min(
                        30,
                        durationSeconds);
            if (durationSeconds >= 1800)
                checkpointSeconds = 300;
            int[] longEvents =
                longIsolation
                    ? [3000, 4800]
                    : Array.Empty<int>();
            int endSeconds =
                durationSeconds;
            var gpu31T = new global::MultiQuest_Management.GpuSampler31T();
            int nextResourceSample = 5;

            while (
                clock.Elapsed.TotalSeconds <
                    endSeconds)
            {
                int elapsed =
                    (int)clock
                        .Elapsed
                        .TotalSeconds;
                if (elapsed >= nextResourceSample)
                {
                    resourceSamples.Add(
                        CaptureResourceSample(
                            manager,
                            fleet,
                            elapsed,
                            ref lastResourceUtc,
                            ref lastManagerCpu,
                            lastEncoderCpu));
                    var engine = gpu31T.Read();
                    resourceSamples[^1].HostGpuBusyPercent = engine.busy;
                    resourceSamples[^1].HostGpuDecodePercent = engine.decode;
                    if (requestedCount >= 20 && elapsed <= 60)
                    {
                        object sample31;
                        try
                        {
                            var snap31 = ReadManagerSnapshot(managerRoot);
                            var rows31 = ReadDeviceSnapshots(snap31);
                            sample31 = new {
                                delayMs=snap31.GetProperty("DispatcherDelayMs").GetDouble(),
                                pending=snap31.GetProperty("PendingRecoveries").GetInt32(),
                                rows=rows31.Select(row=>new {
                                    id=row.GetProperty("DeviceId").GetString(),
                                    playing=row.GetProperty("IsPlaying").GetBoolean(),
                                    clients=row.TryGetProperty("StatusRtspClientCount",out var cc) ? cc.GetInt32() : -1,
                                    shown=row.GetProperty("DisplayedPictures").GetInt64(),
                                    decoded=row.GetProperty("DecodedVideoBlocks").GetInt64(),
                                    lost=row.GetProperty("LostPictures").GetInt64()
                                }).ToArray()
                            };
                        }
                        catch(Exception error31) { sample31=new { missing=error31.GetType().Name }; }
                        await File.AppendAllTextAsync(Path.Combine(scenarioRoot,"hf31.jsonl"),
                            JsonSerializer.Serialize(new {
                                elapsed, utc=DateTime.UtcNow, pid=manager.Id,
                                requestedThreads2=Environment.GetEnvironmentVariable("MQ_HF31_AVCODEC2")=="1",
                                resource=resourceSamples[^1], snapshot=sample31,
                                sources=fleet.Agents.Select(a=>new {id=a.State.DeviceId,
                                    frames=a.State.EncodedFrameCount,play=a.RtspPlayRequestCount}).ToArray()
                            })+Environment.NewLine);
                    }
                    nextResourceSample += 5;
                }
                if (sleepGuard)
                {
                    ApplySleepGuardTimeline(
                        elapsed,
                        fleet,
                        fired);
                    CaptureSleepGuardObservation(
                        elapsed,
                        managerRoot,
                        fleet,
                        fired,
                        sleepObservations,
                        sleepBaseline,
                        baselinePlayerGenerations);
                }
                else if (
                    requestedCount == 2 &&
                    !longIsolation)
                {
                    await ApplyShortFaultTimelineAsync(
                        elapsed,
                        fleet,
                        fired,
                        sourceOutageSeconds);
                }
                foreach (int eventSecond in
                         longEvents)
                {
                    if (
                        elapsed < eventSecond ||
                        !fired.Add(eventSecond))
                    {
                        continue;
                    }
                    if (eventSecond == 3000)
                    {
                        fleet.Agents[1]
                            .SetManualCaptureStop();
                    }
                    else if (eventSecond == 4800)
                    {
                        await ResumeLocalVideoCaptureAsync(
                            fleet.Agents[1]);
                    }
                }

                if (elapsed >= nextCheckpoint)
                {
                    JsonElement snapshot =
                        ReadManagerSnapshot(
                            managerRoot);
                    checkpoints.Add(
                        CaptureCheckpoint(
                            elapsed,
                            snapshot,
                            manager,
                            fleet));
                    await WriteLocalVideoCheckpointsAsync(
                        scenarioRoot,
                        checkpoints);
                    await WriteLocalVideoResourceSamplesAsync(
                        scenarioRoot,
                        resourceSamples);
                    ValidateLocalVideoCheckpoint(
                        elapsed,
                        snapshot,
                        fleet,
                        baselinePlayerGenerations,
                        longIsolation,
                        sourceOutageSeconds);
                    nextCheckpoint +=
                        checkpointSeconds;
                }

                if (manager.HasExited)
                    throw new InvalidOperationException(
                        $"Manager가 {elapsed}초에 종료되었습니다. code={manager.ExitCode}");

                await Task.Delay(500);
            }

            JsonElement finalSnapshot =
                ReadManagerSnapshot(
                    managerRoot);
            checkpoints.Add(
                CaptureCheckpoint(
                    durationSeconds,
                    finalSnapshot,
                    manager,
                    fleet));
            await WriteLocalVideoCheckpointsAsync(
                scenarioRoot,
                checkpoints);
            await WriteLocalVideoResourceSamplesAsync(
                scenarioRoot,
                resourceSamples);
            ValidateFinalLocalVideoState(
                finalSnapshot,
                fleet,
                baselinePlayerGenerations,
                longIsolation);
            if (sharedMirror)
            {
                long[] finalPlayRequests =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.RtspPlayRequestCount)
                        .ToArray();
                long[] finalCaptureCommands =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.CaptureCommandCount)
                        .ToArray();
                long[] newPlayRequests =
                    finalPlayRequests
                        .Zip(
                            baselinePlayRequests,
                            (final, baseline) =>
                                final - baseline)
                        .ToArray();
                long[] newCaptureCommands =
                    finalCaptureCommands
                        .Zip(
                            baselineCaptureCommands,
                            (final, baseline) =>
                                final - baseline)
                        .ToArray();
                Require(
                    newPlayRequests.All(
                        count => count == 0),
                    "shared-mirror 전환 중 추가 RTSP PLAY가 발생했습니다.");
                Require(
                    newCaptureCommands.All(
                        count => count == 0),
                    "shared-mirror 전환 중 재캡처 명령이 발생했습니다.");
                await File.WriteAllTextAsync(
                    Path.Combine(
                        scenarioRoot,
                        "shared-mirror-source.json"),
                    JsonSerializer.Serialize(
                        new
                        {
                            BaselinePlayRequests =
                                baselinePlayRequests,
                            FinalPlayRequests =
                                finalPlayRequests,
                            NewPlayRequests =
                                newPlayRequests,
                            BaselineCaptureCommands =
                                baselineCaptureCommands,
                            FinalCaptureCommands =
                                finalCaptureCommands,
                            NewCaptureCommands =
                                newCaptureCommands
                        }));
            }
            if (sleepGuard)
            {
                int baselinePlayers =
                    sleepBaseline
                        .GetProperty("RtspLifetime")
                        .GetProperty("CreatedPlayers")
                        .GetInt32();
                int baselineMedia =
                    sleepBaseline
                        .GetProperty("RtspLifetime")
                        .GetProperty("CreatedMedia")
                        .GetInt32();
                int finalPlayers =
                    finalSnapshot
                        .GetProperty("RtspLifetime")
                        .GetProperty("CreatedPlayers")
                        .GetInt32();
                int finalMedia =
                    finalSnapshot
                        .GetProperty("RtspLifetime")
                        .GetProperty("CreatedMedia")
                        .GetInt32();
                long[] finalPlayRequests =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.RtspPlayRequestCount)
                        .ToArray();
                long[] finalCaptureCommands =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.CaptureCommandCount)
                        .ToArray();
                long[] newPlayRequests =
                    finalPlayRequests
                        .Zip(
                            baselinePlayRequests,
                            (final, baseline) =>
                                final - baseline)
                        .ToArray();
                long[] newCaptureCommands =
                    finalCaptureCommands
                        .Zip(
                            baselineCaptureCommands,
                            (final, baseline) =>
                                final - baseline)
                        .ToArray();
                Require(
                    finalPlayers == baselinePlayers &&
                    finalMedia == baselineMedia,
                    "절전 복귀 중 player/media가 재생성됐습니다.");
                Require(
                    newPlayRequests.All(
                        count => count == 0),
                    "절전 복귀 중 추가 RTSP PLAY가 발생했습니다.");
                Require(
                    newCaptureCommands.All(
                        count => count == 0),
                    "절전 복귀 중 Agent 재캡처 명령이 발생했습니다.");
                Require(
                    sleepObservations.Count == 3,
                    "SleepGuard 표본 3개가 수집되지 않았습니다.");
                await File.WriteAllTextAsync(
                    Path.Combine(
                        scenarioRoot,
                        "sleep-guard.json"),
                    JsonSerializer.Serialize(
                        new
                        {
                            BaselinePlayers =
                                baselinePlayers,
                            BaselineMedia =
                                baselineMedia,
                            FinalPlayers =
                                finalPlayers,
                            FinalMedia =
                                finalMedia,
                            NewPlayRequests =
                                newPlayRequests,
                            NewCaptureCommands =
                                newCaptureCommands,
                            Observations =
                                sleepObservations
                        }));
            }
            if (parkedJoin)
            {
                long[] playRequests =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.RtspPlayRequestCount)
                        .ToArray();
                long[] captureCommands =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.CaptureCommandCount)
                        .ToArray();
                JsonElement[] devices =
                    ReadDeviceSnapshots(
                        finalSnapshot);
                Require(
                    playRequests.Length == 1 &&
                    playRequests[0] == 1,
                    "parked join에서 최초 PLAY가 정확히 1회가 아닙니다.");
                Require(
                    captureCommands.All(
                        count => count == 0),
                    "parked join에서 Agent 재캡처가 발생했습니다.");
                Require(
                    devices.Length == 1 &&
                    devices[0]
                        .GetProperty(
                            "PlayerSessionGeneration")
                        .GetInt32() == 1,
                    "parked join player session이 유효하지 않습니다.");
                await File.WriteAllTextAsync(
                    Path.Combine(
                        scenarioRoot,
                        "parked-join.json"),
                    JsonSerializer.Serialize(
                        new
                        {
                            PlayRequests =
                                playRequests,
                            CaptureCommands =
                                captureCommands,
                            PlayerSessionGeneration =
                                devices[0]
                                    .GetProperty(
                                        "PlayerSessionGeneration")
                                    .GetInt32()
                        }));
            }
            if (liveSync)
            {
                long[] finalPlayRequests =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.RtspPlayRequestCount)
                        .ToArray();
                long[] finalCaptureCommands =
                    fleet.Agents
                        .OrderBy(agent => agent.Index)
                        .Select(
                            agent =>
                                agent.CaptureCommandCount)
                        .ToArray();
                long[] newPlayRequests =
                    finalPlayRequests
                        .Zip(
                            baselinePlayRequests,
                            (final, baseline) =>
                                final - baseline)
                        .ToArray();
                long[] newCaptureCommands =
                    finalCaptureCommands
                        .Zip(
                            baselineCaptureCommands,
                            (final, baseline) =>
                                final - baseline)
                        .ToArray();
                Require(
                    fleet.Agents.All(
                        agent =>
                            agent.LiveSyncCommandCount == 1),
                    "liveSync command count가 1회가 아닙니다.");
                Require(
                    newPlayRequests.All(
                        count => count == 0),
                    "liveSync 중 추가 RTSP PLAY가 발생했습니다.");
                Require(
                    newCaptureCommands.All(
                        count => count == 0),
                    "liveSync 중 Agent 재캡처가 발생했습니다.");
                await File.WriteAllTextAsync(
                    Path.Combine(
                        scenarioRoot,
                        "live-sync.json"),
                    JsonSerializer.Serialize(
                        new
                        {
                            LiveSyncCommands =
                                fleet.Agents
                                    .Select(
                                        agent =>
                                            agent.LiveSyncCommandCount)
                                    .ToArray(),
                            NewPlayRequests =
                                newPlayRequests,
                            NewCaptureCommands =
                                newCaptureCommands
                        }));
            }
            _report.Metrics.ManagerWorkingSetMb =
                manager.HasExited
                    ? 0
                    : manager.WorkingSet64 /
                        (1024d * 1024d);
            _report.Metrics.SimulatorWorkingSetMb =
                Process.GetCurrentProcess()
                    .WorkingSet64 /
                (1024d * 1024d);
        }
        finally
        {
            await StopOwnedProcessAsync(manager);
            manager?.Dispose();
        }
    }

    private static async Task WaitForDecodedBaselineAsync(
        string managerRoot,
        AgentSimulatorFleet fleet,
        Process manager,
        TimeSpan timeout)
    {
        Stopwatch wait =
            Stopwatch.StartNew();
        while (wait.Elapsed < timeout)
        {
            if (manager.HasExited)
                throw new InvalidOperationException(
                    $"Manager가 기준선 전에 종료되었습니다. code={manager.ExitCode}");
            try
            {
                JsonElement snapshot =
                    ReadManagerSnapshot(
                        managerRoot);
                JsonElement[] devices =
                    ReadDeviceSnapshots(
                        snapshot);
                if (
                    devices.Length ==
                        fleet.Agents.Count &&
                    devices.All(device =>
                        device
                            .GetProperty(
                                "IsPlaying")
                            .GetBoolean() &&
                        device
                            .GetProperty(
                                "HasVideoOutputEvidence")
                            .GetBoolean() &&
                        device
                            .GetProperty(
                                "DecodedVideoBlocks")
                            .GetInt64() > 0 &&
                        device
                            .GetProperty(
                                "DisplayedPictures")
                            .GetInt64() > 0 &&
                        !device
                            .GetProperty(
                                "IsFrozen")
                            .GetBoolean() &&
                        string.Equals(
                            device
                                .GetProperty(
                                    "VideoReadinessEvidence")
                                .GetString(),
                            "NativeDecodedAndDisplayed",
                            StringComparison.Ordinal)))
                {
                    return;
                }
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (IOException)
            {
            }
            catch (JsonException)
            {
            }

            await Task.Delay(250);
        }

        throw new TimeoutException(
            $"Local RTSP baseline {fleet.Agents.Count}대 디코딩이 45초 안에 준비되지 않았습니다.");
    }

    private static async Task ApplyShortFaultTimelineAsync(
        int elapsedSeconds,
        AgentSimulatorFleet fleet,
        HashSet<int> fired,
        int sourceOutageSeconds)
    {
        SimulatedAgent source =
            fleet.Agents[1];
        if (sourceOutageSeconds > 0)
        {
            if (
                elapsedSeconds >= 5 &&
                fired.Add(5))
            {
                await source
                    .PauseVideoPublishingAsync();
            }
            if (
                elapsedSeconds >=
                    5 + sourceOutageSeconds &&
                fired.Add(
                    5 + sourceOutageSeconds))
            {
                await source
                    .ResumeVideoPublishingAsync();
            }
            return;
        }

        if (
            elapsedSeconds >= 5 &&
            fired.Add(5))
        {
            await source
                .PauseVideoPublishingAsync();
        }
        if (
            elapsedSeconds >= 10 &&
            fired.Add(10))
        {
            await source
                .ResumeVideoPublishingAsync();
        }
        if (
            elapsedSeconds >= 20 &&
            fired.Add(20))
        {
            source.SetFault(
                NetworkFault.Delay,
                1200);
        }
        if (
            elapsedSeconds >= 25 &&
            fired.Add(25))
        {
            source.SetFault(
                NetworkFault.None);
        }
        if (
            elapsedSeconds >= 30 &&
            fired.Add(30))
        {
            source.SetFrameCounterFrozen(true);
        }
        if (
            elapsedSeconds >= 40 &&
            fired.Add(40))
        {
            source.SetFrameCounterFrozen(false);
        }
        if (
            elapsedSeconds >= 50 &&
            fired.Add(50))
        {
            source.SetManualCaptureStop();
        }
        if (
            elapsedSeconds >= 70 &&
            fired.Add(70))
        {
            await ResumeLocalVideoCaptureAsync(
                source);
        }
    }

    private static void ApplySleepGuardTimeline(
        int elapsedSeconds,
        AgentSimulatorFleet fleet,
        HashSet<int> fired)
    {
        SimulatedAgent source =
            fleet.Agents[fleet.Agents.Count - 1];
        if (elapsedSeconds >= 5 &&
            fired.Add(105))
            source.SetDisplayState(false, 5_000);
        if (elapsedSeconds >= 9 &&
            fired.Add(109))
            source.SetDisplayState(false, 5_000);
        if (elapsedSeconds >= 20 &&
            fired.Add(120))
            source.SetDisplayState(true, 20_000);
        if (elapsedSeconds >= 24 &&
            fired.Add(124))
            source.SetDisplayState(true, 24_000);
    }

    private static void CaptureSleepGuardObservation(
        int elapsedSeconds,
        string managerRoot,
        AgentSimulatorFleet fleet,
        HashSet<int> fired,
        List<object> observations,
        JsonElement baseline,
        IReadOnlyDictionary<string, int>
            baselineGenerations)
    {
        string? label = null;
        int trigger = 0;
        if (elapsedSeconds >= 10 &&
            fired.Add(1010))
        {
            label = "screen-off";
            trigger = 1;
        }
        else if (elapsedSeconds >= 18 &&
                 fired.Add(1018))
        {
            label = "sleep-sustained";
            trigger = 1;
        }
        else if (elapsedSeconds >= 27 &&
                 fired.Add(1027))
        {
            label = "wake-paired";
            trigger = 2;
        }
        if (trigger == 0)
            return;

        JsonElement snapshot =
            ReadManagerSnapshot(managerRoot);
        JsonElement[] devices =
            ReadDeviceSnapshots(snapshot);
        SimulatedAgent source =
            fleet.Agents[fleet.Agents.Count - 1];
        JsonElement target =
            devices.First(
                device =>
                    string.Equals(
                        device
                            .GetProperty("DeviceId")
                            .GetString(),
                        source.State.DeviceId,
                        StringComparison
                            .OrdinalIgnoreCase));
        int expectedDisplayState = trigger;
        Require(
            target
                .GetProperty("MirrorDisplayState")
                .GetInt32() ==
                expectedDisplayState,
            $"{label}: Manager display state mismatch");
        Require(
            target
                .GetProperty("Interactive")
                .GetBoolean() ==
                (trigger == 2) &&
            target
                .GetProperty("DeviceIdle")
                .GetBoolean() ==
                false,
            $"{label}: Manager power state mismatch");
        Require(
            snapshot
                .GetProperty("PendingRecoveries")
                .GetInt32() == 0,
            $"{label}: automatic recovery is pending");
        Require(
            snapshot
                .GetProperty("RtspLifetime")
                .GetProperty("CreatedPlayers")
                .GetInt32() ==
            baseline
                .GetProperty("RtspLifetime")
                .GetProperty("CreatedPlayers")
                .GetInt32(),
            $"{label}: player recreated");
        Require(
            target
                .GetProperty("PlayerSessionGeneration")
                .GetInt32() ==
            baselineGenerations[
                source.State.DeviceId],
            $"{label}: player session changed");
        observations.Add(
            new
            {
                Label = label,
                ElapsedSeconds =
                    elapsedSeconds,
                MirrorDisplayState =
                    expectedDisplayState,
                PendingRecoveries = 0,
                CreatedPlayers =
                    snapshot
                        .GetProperty("RtspLifetime")
                        .GetProperty("CreatedPlayers")
                        .GetInt32(),
                PlayerSessionGeneration =
                    target
                        .GetProperty("PlayerSessionGeneration")
                        .GetInt32()
            });
    }

    private static async Task ResumeLocalVideoCaptureAsync(
        SimulatedAgent source)
    {
        QuestAgentInfo? status =
            await AgentApi.GetStatusAsync(
                source.Host,
                source.Port);
        Require(
            status?.AutoCapturePause != null,
            "capture intent 상태가 없습니다.");
        AgentCommandReply reply =
            await AgentApi.StartCaptureUiDetailedAsync(
                source.Host,
                source.Port,
                expectedDeviceId:
                    source.State.DeviceId,
                captureIntentContext:
                    CaptureIntentCommandContext.Create(
                        status!.AutoCapturePause,
                        true));
        Require(
            reply.IsAcceptedSuccess,
            $"fresh capture start failed: {reply.Error}");
    }

    private static IReadOnlyDictionary<string, int>
        ReadBaselinePlayerGenerations(
        string managerRoot,
        int expectedCount)
    {
        JsonElement snapshot =
            ReadManagerSnapshot(managerRoot);
        JsonElement[] devices =
            ReadDeviceSnapshots(snapshot);
        Require(
            devices.Length == expectedCount,
            $"baseline devices={devices.Length}");
        return devices.ToDictionary(
            device =>
                device
                    .GetProperty("DeviceId")
                    .GetString() ??
                string.Empty,
            device =>
                device
                    .GetProperty(
                        "PlayerSessionGeneration")
                    .GetInt32(),
            StringComparer.OrdinalIgnoreCase);
    }

    private static LocalVideoCheckpoint CaptureCheckpoint(
        int elapsedSeconds,
        JsonElement snapshot,
        Process manager,
        AgentSimulatorFleet fleet)
    {
        JsonElement[] devices =
            ReadDeviceSnapshots(snapshot);
        long[] decoded =
            devices
                .Select(
                    device =>
                        device
                            .GetProperty(
                                "DecodedVideoBlocks")
                            .GetInt64())
                .ToArray();
        long[] displayed =
            devices
                .Select(
                    device =>
                        device
                            .GetProperty(
                                "DisplayedPictures")
                            .GetInt64())
                .ToArray();
        long[] lost =
            devices
                .Select(
                    device =>
                        device
                            .GetProperty(
                                "LostPictures")
                            .GetInt64())
                .ToArray();
        manager.Refresh();
        return new LocalVideoCheckpoint
        {
            ElapsedSeconds = elapsedSeconds,
            CapturedAtUtc = DateTime.UtcNow,
            ManagerPid = manager.Id,
            ManagerWorkingSetBytes =
                manager.WorkingSet64,
            ManagerPrivateBytes =
                manager.PrivateMemorySize64,
            ManagerHandleCount =
                manager.HandleCount,
            ManagerThreadCount =
                manager.Threads.Count,
            PendingRecoveries =
                snapshot
                    .GetProperty(
                        "PendingRecoveries")
                    .GetInt32(),
            DispatcherDelayMs =
                snapshot
                    .GetProperty(
                        "DispatcherDelayMs")
                    .GetDouble(),
            DeviceSnapshots = devices,
            Decoded = decoded,
            Displayed = displayed,
            Lost = lost,
            CreatedPlayers =
                snapshot
                    .GetProperty("RtspLifetime")
                    .GetProperty("CreatedPlayers")
                    .GetInt32(),
            DisposedPlayers =
                snapshot
                    .GetProperty("RtspLifetime")
                    .GetProperty("DisposedPlayers")
                    .GetInt32(),
            CreatedMedia =
                snapshot
                    .GetProperty("RtspLifetime")
                    .GetProperty("CreatedMedia")
                    .GetInt32(),
            DisposedMedia =
                snapshot
                    .GetProperty("RtspLifetime")
                    .GetProperty("DisposedMedia")
                    .GetInt32(),
            DarkWrites = fleet.Agents.OrderBy(a => a.Index).Select(a => a.DarkWrites).ToArray(),
            PostDarkWrites = fleet.Agents.OrderBy(a => a.Index).Select(a => a.PostDarkWrites).ToArray(),
            SourceDeviceIds = fleet.Agents.Select(a => a.State.DeviceId).ToArray(),
            SourceFrameCounts =
                fleet.Agents
                    .Select(
                        agent =>
                            agent.State
                                .EncodedFrameCount)
                    .ToArray()
        };
    }

    private static LocalVideoResourceSample
        CaptureResourceSample(
            Process manager,
            AgentSimulatorFleet fleet,
            int elapsedSeconds,
            ref DateTimeOffset previousUtc,
            ref TimeSpan previousManagerCpu,
            Dictionary<int, TimeSpan>
                previousEncoderCpu)
    {
        DateTimeOffset now =
            DateTimeOffset.UtcNow;
        double wallSeconds =
            Math.Max(
                0.001,
                (now - previousUtc)
                    .TotalSeconds);
        manager.Refresh();
        TimeSpan managerCpu =
            manager.TotalProcessorTime;
        double managerCpuPercent =
            (managerCpu -
                    previousManagerCpu)
                .TotalSeconds /
            (
                wallSeconds *
                Environment.ProcessorCount
            ) *
            100;

        double encoderCpuSeconds = 0;
        long encoderWorkingSet = 0;
        long encoderPrivate = 0;
        int encoderHandles = 0;
        int encoderThreads = 0;
        foreach (SimulatedAgent agent in
                 fleet.Agents)
        {
            int pid =
                agent.LocalVideoEncoderProcessId;
            if (pid <= 0)
                continue;
            try
            {
                using Process encoder =
                    Process.GetProcessById(
                        pid);
                encoder.Refresh();
                TimeSpan current =
                    encoder.TotalProcessorTime;
                if (
                    previousEncoderCpu.TryGetValue(
                        pid,
                        out TimeSpan previous))
                {
                    encoderCpuSeconds +=
                        (
                            current -
                            previous)
                        .TotalSeconds;
                }
                previousEncoderCpu[pid] =
                    current;
                encoderWorkingSet +=
                    encoder.WorkingSet64;
                encoderPrivate +=
                    encoder.PrivateMemorySize64;
                encoderHandles +=
                    encoder.HandleCount;
                encoderThreads +=
                    encoder.Threads.Count;
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        previousUtc = now;
        previousManagerCpu = managerCpu;
        return new LocalVideoResourceSample
        {
            ElapsedSeconds = elapsedSeconds,
            CapturedAtUtc = now,
            ManagerCpuPercent =
                managerCpuPercent,
            ManagerWorkingSetBytes =
                manager.WorkingSet64,
            ManagerPrivateBytes =
                manager.PrivateMemorySize64,
            ManagerHandleCount =
                manager.HandleCount,
            ManagerThreadCount =
                manager.Threads.Count,
            EncoderCpuPercent =
                encoderCpuSeconds /
                (
                    wallSeconds *
                    Environment.ProcessorCount
                ) *
                100,
            EncoderWorkingSetBytes =
                encoderWorkingSet,
            EncoderPrivateBytes =
                encoderPrivate,
            EncoderHandleCount =
                encoderHandles,
            EncoderThreadCount =
                encoderThreads
        };
    }

    private static void ValidateLocalVideoCheckpoint(
        int elapsedSeconds,
        JsonElement snapshot,
        AgentSimulatorFleet fleet,
        IReadOnlyDictionary<string, int>
            baselinePlayerGenerations,
        bool longIsolation,
        int sourceOutageSeconds)
    {
        JsonElement[] devices =
            ReadDeviceSnapshots(snapshot);
        Require(
            devices.Length ==
                fleet.Agents.Count,
            $"checkpoint {elapsedSeconds}s device count mismatch");
        bool allowBReceivePause =
            longIsolation &&
            (
                elapsedSeconds is >= 900 and < 2445 ||
                elapsedSeconds is >= 5400 and < 9045
            );
        bool manualStop =
            longIsolation
                ? elapsedSeconds >= 3000 &&
                    elapsedSeconds < 4845
                : elapsedSeconds >= 50 &&
                    elapsedSeconds < 70;
        bool sourceOutage =
            sourceOutageSeconds > 0 &&
            elapsedSeconds >= 5 &&
            elapsedSeconds <
                5 + sourceOutageSeconds;

        for (int index = 0;
             index < devices.Length;
             index++)
        {
            JsonElement device =
                devices[index];
            string deviceId =
                device
                    .GetProperty("DeviceId")
                    .GetString() ??
                string.Empty;
            int fleetIndex =
                fleet.Agents
                    .Select(
                        (agent, agentIndex) =>
                            new
                            {
                                agent.State
                                    .DeviceId,
                                Index =
                                    agentIndex
                            })
                    .Single(
                        item =>
                            string.Equals(
                                item.DeviceId,
                                deviceId,
                                StringComparison.OrdinalIgnoreCase))
                    .Index;
            bool expectsVideo =
                !(
                    fleetIndex == 1 &&
                    (
                        allowBReceivePause ||
                        manualStop ||
                        sourceOutage
                    ));
            if (expectsVideo)
            {
                Require(
                    device
                        .GetProperty(
                            "IsPlaying")
                        .GetBoolean(),
                    $"checkpoint {elapsedSeconds}s device {index + 1} not playing");
                Require(
                    device
                        .GetProperty(
                            "HasVideoOutputEvidence")
                        .GetBoolean(),
                    $"checkpoint {elapsedSeconds}s device {index + 1} missing decoded video");
                Require(
                    !device
                        .GetProperty(
                            "IsFrozen")
                        .GetBoolean(),
                    $"checkpoint {elapsedSeconds}s device {index + 1} frozen");
                Require(
                    string.Equals(
                        device
                            .GetProperty(
                                "VideoReadinessEvidence")
                            .GetString(),
                        "NativeDecodedAndDisplayed",
                        StringComparison.Ordinal),
                    $"checkpoint {elapsedSeconds}s device {index + 1} missing native decoded/displayed readiness");
            }
            if (fleetIndex == 0)
            {
                Require(
                    device
                        .GetProperty(
                            "PlayerSessionGeneration")
                        .GetInt32() ==
                    baselinePlayerGenerations[
                            deviceId],
                    $"checkpoint {elapsedSeconds}s normal A Player recreated");
            }
        }
        Require(
            snapshot
                .GetProperty(
                    "PendingRecoveries")
                .GetInt32() == 0,
            $"checkpoint {elapsedSeconds}s pending recovery residue");
    }

    private static void ValidateFinalLocalVideoState(
        JsonElement snapshot,
        AgentSimulatorFleet fleet,
        IReadOnlyDictionary<string, int>
            baselinePlayerGenerations,
        bool longIsolation)
    {
        JsonElement[] devices =
            ReadDeviceSnapshots(snapshot);
        Require(
            devices.All(
                device =>
                    device
                        .GetProperty(
                            "IsPlaying")
                        .GetBoolean() &&
                    device
                        .GetProperty(
                            "HasVideoOutputEvidence")
                        .GetBoolean() &&
                    string.Equals(
                        device
                            .GetProperty(
                                "VideoReadinessEvidence")
                            .GetString(),
                        "NativeDecodedAndDisplayed",
                        StringComparison.Ordinal)),
            "final video evidence missing");
        string normalId =
            fleet.Agents[0].State.DeviceId;
        JsonElement normalDevice =
            devices.Single(
                device =>
                    string.Equals(
                        device
                            .GetProperty(
                                "DeviceId")
                            .GetString(),
                        normalId,
                        StringComparison.OrdinalIgnoreCase));
        Require(
            normalDevice
                .GetProperty(
                    "PlayerSessionGeneration")
                .GetInt32() ==
            baselinePlayerGenerations[normalId],
            "normal A Player was recreated");
        JsonElement lifetime =
            snapshot.GetProperty(
                "RtspLifetime");
        int created =
            lifetime
                .GetProperty(
                    "CreatedTiles")
                .GetInt32();
        int disposed =
            lifetime
                .GetProperty(
                    "DisposedTiles")
                .GetInt32();
        Require(
            created >= fleet.Agents.Count,
            "not all ProductTiles were created");
        Require(
            snapshot
                .GetProperty(
                    "PendingRecoveries")
                .GetInt32() == 0,
            "pending recovery remains at end");
        if (!longIsolation)
        {
            Require(
                created - disposed <=
                    fleet.Agents.Count,
                "unexpected tile lifetime residue");
        }
    }

    private static JsonElement ReadManagerSnapshot(
        string managerRoot)
    {
        string path =
            Path.Combine(
                managerRoot,
                "Video",
                "manager-video.json");
        if (!File.Exists(path))
            throw new FileNotFoundException(
                "Manager video snapshot was not written.",
                path);
        IOException? lastError = null;
        for (int attempt = 0;
             attempt < 10;
             attempt++)
        {
            try
            {
                using var stream =
                    new FileStream(
                        path,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite |
                            FileShare.Delete);
                using var reader =
                    new StreamReader(
                        stream,
                        Encoding.UTF8,
                        true);
                using JsonDocument document =
                    JsonDocument.Parse(
                        reader.ReadToEnd());
                return document.RootElement.Clone();
            }
            catch (IOException ex)
            {
                lastError = ex;
                Thread.Sleep(25);
            }
            catch (JsonException)
                when (attempt < 9)
            {
                Thread.Sleep(25);
            }
        }

        throw new IOException(
            "Manager video snapshot stayed busy.",
            lastError);
    }

    private static JsonElement[] ReadDeviceSnapshots(
        JsonElement snapshot) =>
        snapshot
            .GetProperty("Devices")
            .EnumerateArray()
            .ToArray();

    private static async Task WriteLocalVideoCheckpointsAsync(
        string output,
        IReadOnlyList<LocalVideoCheckpoint> checkpoints)
    {
        Directory.CreateDirectory(output);
        if (checkpoints.Count >= 2)
            checkpoints[^1].CompareWith(checkpoints[^2]);
        await File.WriteAllTextAsync(
            Path.Combine(
                output,
                "checkpoints.json"),
            JsonSerializer.Serialize(
                checkpoints,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
    }

    private static async Task
        WriteLocalVideoResourceSamplesAsync(
            string output,
            IReadOnlyList<
                LocalVideoResourceSample>
                samples)
    {
        Directory.CreateDirectory(output);
        double[] managerCpu =
            samples
                .Select(
                    sample =>
                        sample
                            .ManagerCpuPercent)
                .ToArray();
        double[] encoderCpu =
            samples
                .Select(
                    sample =>
                        sample
                            .EncoderCpuPercent)
                .ToArray();
        var summary =
            new
            {
                Count = samples.Count,
                ManagerCpu = Summarize(
                    managerCpu),
                EncoderCpu = Summarize(
                    encoderCpu),
                ManagerPrivateMaxBytes =
                    samples.DefaultIfEmpty()
                        .Max(
                            sample =>
                                sample?
                                    .ManagerPrivateBytes ??
                                0),
                ManagerWorkingSetMaxBytes =
                    samples.DefaultIfEmpty()
                        .Max(
                            sample =>
                                sample?
                                    .ManagerWorkingSetBytes ??
                                0),
                ManagerHandleMax =
                    samples.DefaultIfEmpty()
                        .Max(
                            sample =>
                                sample?
                                    .ManagerHandleCount ??
                                0),
                ManagerThreadMax =
                    samples.DefaultIfEmpty()
                        .Max(
                            sample =>
                                sample?
                                    .ManagerThreadCount ??
                                0),
                EncoderWorkingSetMaxBytes =
                    samples.DefaultIfEmpty()
                        .Max(
                            sample =>
                                sample?
                                    .EncoderWorkingSetBytes ??
                                0),
                EncoderPrivateMaxBytes =
                    samples.DefaultIfEmpty()
                        .Max(
                            sample =>
                                sample?
                                    .EncoderPrivateBytes ??
                                0)
            };
        var options =
            new JsonSerializerOptions
            {
                WriteIndented = true
            };
        await File.WriteAllTextAsync(
            Path.Combine(
                output,
                "resource-samples.json"),
            JsonSerializer.Serialize(
                samples,
                options));
        await File.WriteAllTextAsync(
            Path.Combine(
                output,
                "performance-summary.json"),
            JsonSerializer.Serialize(
                summary,
                options));
    }

    private static object Summarize(
        IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return new
            {
                Average = 0d,
                P50 = 0d,
                P95 = 0d,
                Maximum = 0d
            };
        }
        double[] sorted =
            values
                .Order()
                .ToArray();
        return new
        {
            Average =
                values.Average(),
            P50 =
                sorted[
                    Math.Max(
                        0,
                        (int)Math.Ceiling(
                            sorted.Length *
                            0.50) -
                        1)],
            P95 =
                sorted[
                    Math.Max(
                        0,
                        (int)Math.Ceiling(
                            sorted.Length *
                            0.95) -
                        1)],
            Maximum =
                sorted[^1]
        };
    }

    private static int FindFreeLocalVideoBasePort(
        int count)
    {
        IPGlobalProperties properties =
            IPGlobalProperties.GetIPGlobalProperties();
        HashSet<int> tcp =
            properties
                .GetActiveTcpListeners()
                .Select(
                    endpoint =>
                        endpoint.Port)
                .ToHashSet();
        HashSet<int> udp =
            properties
                .GetActiveUdpListeners()
                .Select(
                    endpoint =>
                        endpoint.Port)
                .ToHashSet();
        for (int basePort = 24000;
             basePort <= 40000;
             basePort += 128)
        {
            bool free = true;
            for (int index = 0;
                 index < count;
                 index++)
            {
                int http =
                    basePort + index;
                int rtsp =
                    http + 10_000;
                int rtp =
                    http + 20_000;
                if (
                    tcp.Contains(http) ||
                    tcp.Contains(rtsp) ||
                    udp.Contains(rtp))
                {
                    free = false;
                    break;
                }
            }
            if (free)
                return basePort;
        }
        throw new IOException(
            "로컬 영상 포트 범위를 찾지 못했습니다.");
    }

    private sealed class LocalVideoCheckpoint
    {
        public double? SourceFpsMean { get; private set; }
        public double? DisplayEventsPerSecondMean { get; private set; }
        public double? DecodedBlocksPerSecondMean { get; private set; }
        // Source arrays retain simulator order. DeviceSnapshots and VLC counters use UI order.
        public string[] SourceDeviceIds { get; init; } = [];
        public VideoInterval[] Intervals { get; private set; } = [];
        public long? LostDelta { get; private set; }
        public long? PrivateBytesDelta { get; private set; }
        public int? HandlesDelta { get; private set; }
        public void CompareWith(LocalVideoCheckpoint old)
        {
            Intervals = MeasureIntervals(old, this);
            double seconds = (CapturedAtUtc - old.CapturedAtUtc).TotalSeconds;
            if (ManagerPid != old.ManagerPid || seconds <= 0) return;
            PrivateBytesDelta = ManagerPrivateBytes - old.ManagerPrivateBytes;
            HandlesDelta = ManagerHandleCount - old.ManagerHandleCount;
            int count = DeviceSnapshots.Length;
            if (count == 0 || old.DeviceSnapshots.Length != count) return;
            for (int i = 0; i < count; i++)
            {
                if (!DeviceSnapshots[i].TryGetProperty("DeviceId", out var id) ||
                    !old.DeviceSnapshots[i].TryGetProperty("DeviceId", out var prior) ||
                    id.ValueKind != JsonValueKind.String || prior.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(id.GetString()) || id.GetString() != prior.GetString()) return;
            }
            for (int i = 0; i < count; i++)
            {
                foreach (var key in new[] { "CaptureGeneration", "PlayerSessionGeneration" })
                {
                    if (!DeviceSnapshots[i].TryGetProperty(key, out var current) ||
                        !old.DeviceSnapshots[i].TryGetProperty(key, out var previous) ||
                        current.ValueKind != JsonValueKind.Number ||
                        current.GetRawText() != previous.GetRawText()) return;
                }
            }
            long? Delta(long[] before, long[] after)
            {
                if (before.Length != count || after.Length != count) return null;
                long sum = 0;
                for (int i = 0; i < count; i++)
                {
                    if (before[i] < 0 || after[i] < before[i]) return null;
                    long delta = after[i] - before[i];
                    if (delta > long.MaxValue - sum) return null;
                    sum += delta;
                }
                return sum;
            }
            double? Mean(long? value) => value.HasValue ?
                Hf31T.Rate(0, value.Value, seconds * count) : null;
            SourceFpsMean = Mean(Delta(old.SourceFrameCounts, SourceFrameCounts));
            DisplayEventsPerSecondMean = Mean(Delta(old.Displayed, Displayed));
            DecodedBlocksPerSecondMean = Mean(Delta(old.Decoded, Decoded));
            LostDelta = Delta(old.Lost, Lost);
        }
        public int PlayerBalance => CreatedPlayers - DisposedPlayers;
        public int MediaBalance => CreatedMedia - DisposedMedia;
        public string DisplayedUnit => "picture-events";
        public string DecoderExperiment => Environment.GetEnvironmentVariable("MQ_HF31T_THREADS1") == "1" ? "requested-1" : "default";
        public int ElapsedSeconds { get; init; }
        public DateTimeOffset CapturedAtUtc
        {
            get;
            init;
        }
        public int ManagerPid { get; init; }
        public long ManagerWorkingSetBytes
        {
            get;
            init;
        }
        public long ManagerPrivateBytes
        {
            get;
            init;
        }
        public int ManagerHandleCount { get; init; }
        public int ManagerThreadCount { get; init; }
        public int PendingRecoveries { get; init; }
        public double DispatcherDelayMs { get; init; }
        public JsonElement[] DeviceSnapshots
        {
            get;
            init;
        } = [];
        public long[] Decoded { get; init; } = [];
        public long[] Displayed { get; init; } = [];
        public long[] Lost { get; init; } = [];
        public int CreatedPlayers { get; init; }
        public int DisposedPlayers { get; init; }
        public int CreatedMedia { get; init; }
        public int DisposedMedia { get; init; }
        public long[] DarkWrites { get; init; } = [];
        public long[] PostDarkWrites { get; init; } = [];
        public long[] SourceFrameCounts
        {
            get;
            init;
        } = [];
    }

    private sealed class LocalVideoResourceSample
    {
        public int LogicalProcessors => Environment.ProcessorCount;
        public double? HostGpuBusyPercent { get; set; }
        public double? HostGpuDecodePercent { get; set; }
        public int ElapsedSeconds { get; init; }
        public DateTimeOffset CapturedAtUtc
        {
            get;
            init;
        }
        public double ManagerCpuPercent
        {
            get;
            init;
        }
        public long ManagerWorkingSetBytes
        {
            get;
            init;
        }
        public long ManagerPrivateBytes
        {
            get;
            init;
        }
        public int ManagerHandleCount
        {
            get;
            init;
        }
        public int ManagerThreadCount
        {
            get;
            init;
        }
        public double EncoderCpuPercent
        {
            get;
            init;
        }
        public long EncoderWorkingSetBytes
        {
            get;
            init;
        }
        public long EncoderPrivateBytes
        {
            get;
            init;
        }
        public int EncoderHandleCount
        {
            get;
            init;
        }
        public int EncoderThreadCount
        {
            get;
            init;
        }
    }
}
