using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MultiQuest.AgentSimulator;
using MultiQuest.TestTools;
using MultiQuest_Management;

internal static partial class Program
{
    // Independent API 7 key inventory from Android 94da6e0, not from the simulator DTO.
    private static async Task WireParityAsync()
    {
        await using var fleet = await StartFleetAsync(1);
        var a = fleet.Agents[0];
        a.ManualFrames = true;
        await a.ResumeCaptureExplicitlyAsync();
        a.SetDisplayState(true, Environment.TickCount64);
        a.State.IsCharging = false;
        a.State.ExternalPower = true;
        a.State.ChargingStatus = "Not charging";
        a.PublishSyntheticFrame(true);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://{a.Host}:{a.Port}/"), Timeout = TimeSpan.FromSeconds(3)
        };
        async Task<JsonObject> Read() => JsonNode.Parse(await client.GetStringAsync("status"))!.AsObject();
        async Task<int> Send(string path, object args)
        {
            using var body = new StringContent(JsonSerializer.Serialize(args), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync("command/" + path, body);
            return (int)response.StatusCode;
        }
        static void Keys(JsonNode? value, string expected)
        {
            var map = value!.AsObject();
            foreach (var name in expected.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (!map.ContainsKey(name)) throw new InvalidDataException($"Missing {map.GetPath()}.{name}");
        }
        var start = await Read();
        Require(!start["managerConnected"]!.GetValue<bool>(), "plain GET created teacher presence");
        var manager = await AgentApi.GetStatusDetailedAsync(a.Host, a.Port, managerConnectionEvidence: true);
        Require(manager.IsSuccess, "teacher request rejected");
        var marked = await Read();
        for (int i = 0; i < 10 && !marked["managerConnected"]!.GetValue<bool>(); i++)
        {
            await Task.Delay(20);
            marked = await Read();
        }
        Require(marked["managerConnected"]!.GetValue<bool>(), "teacher mark missing");
        a.State.LastManagerRequestAtElapsedMs = Environment.TickCount64 - 31000;
        Require(!(await Read())["managerConnected"]!.GetValue<bool>(), "expired teacher mark");
        Require(start["externalPower"]!.GetValue<bool>() && !start["isCharging"]!.GetValue<bool>(), "external power");
        Require(start["encoderCadence"]!["outputFps"] == null, "first buffer must have no measured FPS");
        Require(start["encoderCadence"]!["classroom"]!.GetValue<string>() == "lesson", "wire type");
        Require(!start.ContainsKey("lessonActiveSinceMs") && !start.ContainsKey("perfPackage"), "idle lesson");
        for (int i = 0; i < 10; ++i)
        {
            var again = await Read();
            Require(JsonNode.DeepEquals(again["encodedFrameCount"], start["encodedFrameCount"]) &&
                JsonNode.DeepEquals(again["lastFrameAtMs"], start["lastFrameAtMs"]), "poll produced frames");
        }
        Require(await Send("liveSync", new { generation = a.State.StreamGeneration, expectedDeviceId = a.State.DeviceId }) == 200,
            "sync request");
        var pending = await Read();
        Require(JsonNode.DeepEquals(pending["encoderCadence"]!["syncFrames"], start["encoderCadence"]!["syncFrames"]),
            "request counted as IDR");
        a.SetDisplayState(false, Environment.TickCount64, idle: false);
        a.PublishSyntheticFrame(true);
        var dark = await Read();
        Require(!dark["interactive"]!.GetValue<bool>() && !dark["deviceIdle"]!.GetValue<bool>() &&
            dark["mirrorDisplayState"]!.GetValue<int>() == 1 &&
            JsonNode.DeepEquals(dark["encodedFrameCount"], start["encodedFrameCount"]), "OFF without idle");
        var off = await AgentApi.GetStatusAsync(a.Host, a.Port);
        Require(off?.DeviceId == a.State.DeviceId && off?.Interactive == false, "sleeping device lost");
        Require(await Send("wake", new { }) == 200, "wake");
        a.PublishSyntheticFrame(true);
        var awake = await Read();
        Require(awake["mirrorDisplayState"]!.GetValue<int>() == 2 &&
            awake["encodedFrameCount"]!.GetValue<long>() > start["encodedFrameCount"]!.GetValue<long>() &&
            JsonNode.DeepEquals(start["streamGeneration"], awake["streamGeneration"]), "same generation wake");
        const string pkg = "com.StoryWing.Synthetic";
        Require(await Send("launch", new { packageName = pkg }) == 200, "launch");
        var live = await Read();
        Keys(live, "activeCaptureOperationId agentPowerProfile agentVersion androidVersion apiVersion appLaunchGuard autoCapturePause battery batterySampleAgeMs batterySampleAtElapsedMs batterySampleValid batteryTemperatureC batteryTrend buildNumber captureCleanupInProgress captureRecovery captureServiceAlive chargingStatus classroomDisplay commandTargetValidationSupported cpuWakeLockHeld deviceId deviceIdAvailable deviceIdReason deviceIdState deviceIdle deviceName deviceNameChangeReason deviceNameExplicitlyCleared deviceNameRevision deviceNameSource deviceNameUpdatedAtMs deviceUptimeMs encodedFrameCount encoderCadence externalPower frameAgeMs interactive ip isCharging keepAliveEnabled keepAliveIdleMode keepAliveIdleRestores keepAliveIdleTransitions keepAliveSampleAgeMs keepAliveSampleAtElapsedMs keepAliveSampleValid lastApp lastCaptureError lastDeviceIdleEvent lastDeviceIdleEventAgeMs lastDeviceIdleEventAtElapsedMs lastFrameAtMs lastManagerRequestAtElapsedMs lastPowerEvent lastPowerEventAgeMs lastPowerEventAtElapsedMs lastScreenEvent lastScreenEventAgeMs lastScreenEventAtElapsedMs lastScreenPowerEvent lastScreenPowerEventAgeMs lastScreenPowerEventAtElapsedMs latestOperation lessonActiveSinceMs liveSyncSupported managementIpv4 managementNetworkAvailable managementNetworkRevision managementServerError managementServerReady managementServerRetryCount managementServerState managerConnected mirrorDisplayState model ok perfPackage powerSampleAgeMs powerSampleAtElapsedMs powerSampleValid rtspClientCount rtspPort rtspUrl serial stateDurationMs staticFrameReplayAgeMs statusPort streamBitrate streamFps streamGeneration streamHeight streamState streamWidth temperature thermalHeadroom thermalStatus thermalStatusName timestamp wifiLockHeld");
        Keys(live["encoderCadence"], "avoidedPayloadBytes bitrate borrowedUnits cap classroom codecKind codecName codecSelection generation height lastSyncAgeMs outputBuffers outputFps outputSpanMs periodicDeferred periodicSent powerProfile profile syncFrames targetFps width wakeGuard pushBusyMs lastPushMs maxPushMs slowPushes liveWriteAgeMs writeTimeouts offSkips wakeRequests");
        Keys(live["autoCapturePause"], "captureIntentRevision captureIntentSessionId indefinite pauseUntilMs paused reason remainingMs");
        Keys(live["captureRecovery"], "active automaticExhausted automaticFailureCount elapsedMs explicit operationId recoveryGeneration requestOrigin retryAfterMs trigger");
        Keys(live["latestOperation"], "accepted acceptedAtMs cancelled completed completedAtMs details exists failed message operationId reason retryable state target type updatedAtMs");
        Keys(live["appLaunchGuard"], "active firstFrameProtectionActive foregroundReady packageName persistentSession remainingMs sessionAgeMs");
        Keys(live["lastApp"], "activityName appOpen hasLastApp lastActiveAt lastClosedAt packageName restoreAllowed sleepSnapshotAt updatedAt");
        Keys(live["classroomDisplay"], "held profile proximityControl remainingMs state");
        Keys(live["batteryTrend"], "durationMs estimatedTimeToBoundaryMs levelChange levelChangePerHour newestSampleAtElapsedMs oldestSampleAtElapsedMs sampleCapacity sampleCount state");
        Keys(live["perfPackage"], "pkg version code updated");
        Require(live["lastApp"]!["appOpen"]!.GetValue<bool>() &&
            live["lessonActiveSinceMs"]!.GetValue<long>() <= live["deviceUptimeMs"]!.GetValue<long>(), "app evidence");
        Require(await Send("stop", new { packageName = pkg, disableUi = false }) == 200, "stop app");
        var closed = await Read();
        Require(!closed.ContainsKey("lessonActiveSinceMs") && closed["streamState"]!.GetValue<string>() == "RUNNING",
            "stop app and capture conflated");
        Require(await Send("stop", new { disableUi = true }) == 400, "missing package");
        Require(await Send("setDeviceName", new { deviceName = "   " }) == 400, "empty name");
        Require(await Send("retryRejectedLesson", new { }) == 400, "invalid replay");
        string expectedDeviceId = a.State.DeviceId;
        var launch = new { expectedDeviceId, packageName = pkg };
        Require(await Send("testFailNextLaunchBeforeDispatch", launch) == 404, "debug default");
        a.EnableDebugFaults = true;
        Require(await Send("testFailNextLaunchBeforeDispatch", launch) == 200, "arm debug");
        Require(await Send("launch", launch) == 500, "failed launch");
        var retry = new { expectedDeviceId, packageName = pkg, failedOperationId = a.State.LatestOperation.OperationId };
        Require(await Send("retryFailedLaunch", retry) == 200 && await Send("retryFailedLaunch", retry) == 409, "one retry");
        a.Fault.RejectLessonBeforeDispatch = true;
        var lesson = new { expectedDeviceId, packageName = pkg, command = "lesson", requestId = "sim-1" };
        Require(await Send("appCommand", lesson) == 500, "lesson rejection");
        a.Fault.RejectLessonBeforeDispatch = false;
        var replay = new { expectedDeviceId, packageName = pkg, lesson.command, lesson.requestId,
            failedOperationId = a.State.LatestOperation.OperationId };
        Require(await Send("retryRejectedLesson", replay) == 200 &&
            await Send("retryRejectedLesson", replay) == 409, "lesson retry consumed");
        a.SetManualCaptureStop();
        a.PublishSyntheticFrame(true);
        var stopped = await Read();
        Require(stopped["encoderCadence"] == null && stopped["autoCapturePause"]!["paused"]!.GetValue<bool>(), "stop");
        foreach (var pair in new[] { ("800x448-8",800), ("960x540-10",1500), ("1280x720-12",2500) })
            Require(LocalVideoProfile.Parse(pair.Item1).BitrateKbps == pair.Item2, "profile mismatch");
    }
}
