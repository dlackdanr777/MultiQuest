using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MultiQuest.AgentSimulator;
using MultiQuest.TestTools;
using MultiQuest_Management;

internal static partial class Program
{
    private static readonly List<double> HttpDurations = [];
    private static TestRunReport _report = new() { Kind = "integration" };
    private static string _output = string.Empty;
    private static int _failures;

    private static async Task<int> Main(string[] args)
    {
        string suite = (Option(args, "--suite") ?? "integration")
            .ToLowerInvariant();
        if (suite is not ("integration" or "faults" or "diagnostics" or "video" or "local-video" or "stop-ui" or "video-delta" or "all"))
        {
            Console.Error.WriteLine($"지원하지 않는 suite: {suite}");
            return 2;
        }
        _output = Path.GetFullPath(
            Option(args, "--output") ??
            Path.Combine(
                FindRepositoryRoot(),
                "TestResults",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"),
                suite));
        int requestedCount = IntOption(args, "--count", 16);
        if (!global::MultiQuest_Management.Hf31T.ValidCount(requestedCount))
        {
            Console.Error.WriteLine("기기 수는 1~20이어야 합니다.");
            return 2;
        }
        string repositoryRoot = FindRepositoryRoot();
        _report = new TestRunReport
        {
            StartedAtUtc = DateTime.UtcNow.ToString("O"),
            Kind = suite,
            ManagerSha = ReadGitSha(repositoryRoot),
            AgentSha = ReadGitSha(
                Path.Combine(Directory.GetParent(repositoryRoot)!.FullName, "MultiQuestAgent")),
            VirtualDeviceCount = Math.Max(1, requestedCount),
            Environment = ReadEnvironment()
        };

        if (suite is "integration" or "all")
        {
            await Scenario("HF31T 용량과 계측 경계", () =>
            {
                Require(Hf31T.MaxDevices == 20 && Hf31T.CanAdd(19) && !Hf31T.CanAdd(20), "목록 상한");
                Require(Hf31T.ValidCount(20) && !Hf31T.ValidCount(21) &&
                    !Hf31T.ValidCount(0) && !Hf31T.ValidCount(30), "명령 상한");
                Require(Hf31T.Cpu(1250,1000,20) == 6.25 && Hf31T.Cpu(-1,1000,20) == null &&
                    Hf31T.Cpu(1,0,20) == null, "CPU 정규화");
                Require(Hf31T.Rate(10,130,10) == 12 && Hf31T.Rate(20,10,3) == null &&
                    Hf31T.Rate(0,0,0) == null, "카운터 초기화");
                Require(Hf31T.DecoderThreads(false,false,"1") == 2 &&
                    Hf31T.DecoderThreads(false,true,"1") == 1 &&
                    Hf31T.DecoderThreads(true,false,null) == 1, "운영 설정 격리");
                return Task.CompletedTask;
            });
            await Scenario("Android API 7 독립 송신 계약", WireParityAsync);
            await Scenario(
                "가상 Agent 용량 및 계약",
                () => CapacityAndContractAsync(requestedCount));
            await Scenario("제품 AgentApi HTTP 계약 및 16대 병렬 발견", DiscoveryAndApiAsync);
            await Scenario("기기 상태와 이름 명령", StateAndNameCommandsAsync);
            await Scenario(
                "wake 후 STOP 지연 캡처 명령의 최초 의도 보존",
                CaptureIntentWakeStopRetryAsync);
            await Scenario("부분 장애 격리와 제품 제한 확인", PartialFailureIsolationAsync);
            await Scenario("연결 해제 재연결과 IP 교환", DisconnectReconnectAndSwapAsync);
            await Scenario(
                "동일 IP 지연 DeviceId 불일치 응답",
                SameIpLateIdentityMismatchAsync);
            await Scenario(
                "Fleet 느린 기기 병렬 격리",
                FleetSlowDeviceIsolationAsync);
            await Scenario(
                "Fleet 동시 기기 20대 hard cap",
                FleetTwentyDeviceCapAsync);
            await Scenario(
                "Fleet stage queue 취소 무늦은 실행",
                FleetQueuedCancellationAsync);
            await Scenario(
                "Fleet 32대 synthetic scale 제한",
                FleetThirtyTwoSyntheticScaleAsync);
            await Scenario("ID 중복과 무효 ID 충돌 판정", IdentityCollisionAsync);
            await Scenario("절전 화면공유 및 미러링 상태", MirrorStateTransitionsAsync);
            await Scenario("앱 명령 성공 실패 응답유실 연속 클릭", CommandRecoveryAsync);
            await Scenario("운영 데이터 격리", TestDataIsolationAsync);
            await Scenario("종료 후 포트 리소스 정리", CleanupPortsAsync);
        }

        if (suite is "faults" or "all")
        {
            await Scenario("100ms 500ms 1초 3초 5초 지연", DelayFaultAsync);
            await Scenario("요청 시간 초과 및 재연결", TimeoutFaultAsync);
            await Scenario("연결 중단 잘못된 JSON HTTP 오류", NetworkResponseFaultAsync);
            await Scenario("간헐적 응답 누락과 재시도", IntermittentDropAsync);
            await Scenario("이전 generation과 늦은 응답", StaleGenerationAndLateResponseAsync);
        }

        if (suite is "video")
        {
            await Scenario(
                "영상 검증 도구 상태",
                VideoToolAvailabilityAsync);
        }

        if (suite == "stop-ui")
            await Scenario("일괄 종료 결과창 닫기와 재개방", () => StopUiAsync(requestedCount, args));

        if (suite is "video-delta" or "all")
            await Scenario("기기별 영상 카운터와 세대 경계", VerifyIntervals);

        if (suite is "local-video")
        {
            await Scenario(
                "독립 loopback RTSP 실제 디코딩",
                () => LocalVideoIntegrationAsync(
                    requestedCount,
                    args));
        }

        if (suite is "diagnostics" or "all")
        {
            await Scenario(
                "01 정상 Agent 상태",
                DiagnosticNormalAsync);
            await Scenario(
                "02 제한 내 지연 성공은 상세 시간만 기록",
                DiagnosticResponseDelayAsync);
            await Scenario(
                "03 연결 시간 초과",
                DiagnosticConnectionTimeoutAsync);
            await Scenario(
                "04 응답 본문 시간 초과",
                DiagnosticBodyTimeoutAsync);
            await Scenario(
                "05 연결 거절",
                DiagnosticConnectionRefusedAsync);
            await Scenario(
                "06 응답 중 연결 종료",
                DiagnosticConnectionClosedAsync);
            await Scenario(
                "07 간헐적 응답 누락",
                DiagnosticIntermittentAsync);
            await Scenario(
                "08 HTTP 오류",
                () => DiagnosticNetworkFaultAsync(
                    NetworkFault.HttpError,
                    AgentStatusFailureKind.HttpStatusError,
                    "MQ-AGENT-003"));
            await Scenario(
                "09 손상된 JSON",
                () => DiagnosticNetworkFaultAsync(
                    NetworkFault.InvalidJson,
                    AgentStatusFailureKind.InvalidJson,
                    "MQ-AGENT-003"));
            await Scenario(
                "10 필수 상태 정보 누락",
                () => DiagnosticNetworkFaultAsync(
                    NetworkFault.MissingRequiredFields,
                    AgentStatusFailureKind.DeviceIdentityUnavailable,
                    "MQ-ID-001"));
            await Scenario(
                "11 이전 요청 늦은 응답",
                DiagnosticLateResponseAsync);
            await Scenario(
                "12 절전 상태",
                DiagnosticSleepAsync);
            await Scenario(
                "13 화면 공유 승인 대기",
                () => DiagnosticStreamStateAsync(
                    "WAITING_PERMISSION",
                    "MQ-STREAM-002"));
            await Scenario(
                "14 사용자 미러링 중지",
                DiagnosticManualStopAsync);
            await Scenario(
                "15 인코딩 프레임 정지",
                DiagnosticFrozenFrameAsync);
            await Scenario(
                "16 PC 플레이어 재생 중단",
                DiagnosticPlayerStallAsync);
            await Scenario(
                "17 ID 충돌",
                DiagnosticIdentityCollisionAsync);
            await Scenario(
                "18 ID 확인 대기",
                DiagnosticIdentityPendingAsync);
            await Scenario(
                "19 정상 복구 후 오류 제거",
                DiagnosticRecoveryClearAsync);
            await Scenario(
                "20 16대 중 1대 장애",
                () => DiagnosticFleetFailureAsync(16, 1));
            await Scenario(
                "21 16대 중 여러 기기 장애",
                () => DiagnosticFleetFailureAsync(16, 8));
            await Scenario(
                "22 전체 연결 해제 복구",
                DiagnosticFullFleetRecoveryAsync);
            await Scenario(
                "23 20대 정책 상한",
                () => DiagnosticFleetScaleAsync(20));
            await Scenario(
                "24 수동 재연결 연속 클릭",
                DiagnosticManualReconnectGuardAsync);
            await Scenario(
                "25 종료 중 취소",
                DiagnosticCancellationAsync);
            await Scenario(
                "26 레거시 선택 필드 누락",
                DiagnosticLegacyAgentAsync);
            await Scenario(
                "27 폐쇄망 내부 정상",
                DiagnosticClosedNetworkAsync);
            await Scenario(
                "28 자동 복구 중복 명령 방지",
                DiagnosticRecoveryDeduplicationAsync);
            await Scenario(
                "29 관리자 네트워크 연결 해제",
                DiagnosticManagerNetworkDownAsync);
            await Scenario(
                "30 전원 sample 무효 UNKNOWN",
                DiagnosticPowerSampleInvalidAsync);
            await Scenario(
                "31 절전 확인 후 통신 지연 유지",
                DiagnosticSleepThenTimeoutAsync);
            await Scenario(
                "32 IDLE 정상 관리 상태",
                DiagnosticIdleCaptureAsync);
            await Scenario(
                "33 시간 초과 뒤 늦은 정상 응답으로 경고 해제",
                DiagnosticDelayedRecoveryAsync);
            await Scenario(
                "34 지연 응답에서도 기기 ID 불일치 차단",
                DiagnosticDelayedMismatchAsync);
            await Scenario(
                "35 지연 응답에서도 수동 중지 보존",
                DiagnosticDelayedManualStopAsync);
        }

        if (HttpDurations.Count > 0)
        {
            double[] ordered = HttpDurations.Order().ToArray();
            _report.Metrics.HttpMedianMs =
                ordered[ordered.Length / 2];
            _report.Metrics.HttpP95Ms =
                ordered[Math.Min(
                    ordered.Length - 1,
                    (int)Math.Ceiling(ordered.Length * 0.95) - 1)];
        }
        if (_report.Scenarios.Count == 0)
        {
            Console.Error.WriteLine("실행된 시나리오가 없습니다.");
            return 1;
        }
        if (_report.Metrics.ManagerWorkingSetMb == 0 ||
            _report.Metrics.SimulatorWorkingSetMb == 0)
        {
            _report.Warnings.Add(
                "관리자/시뮬레이터 별도 프로세스 CPU·메모리 중 일부를 측정하지 못했습니다.");
        }

        string path = TestRunReportWriter.Write(_report, _output);
        Console.WriteLine(
            $"RESULT total={_report.Scenarios.Count} " +
            $"passed={_report.Scenarios.Count(x => x.Status == "PASS")} " +
            $"failed={_failures} output={path}");
        return _failures == 0 ? 0 : 1;
    }

    private static async Task CapacityAndContractAsync(int requestedCount)
    {
        int[] counts = new[] { 1, 2, 4, 8, 16, 20, requestedCount }
            .Where(count => count is >= 1 and <= 20)
            .Distinct()
            .Order()
            .ToArray();
        foreach (int count in counts)
        {
            await using AgentSimulatorFleet fleet =
                await StartFleetAsync(count, useSameIp: count % 2 == 0);
            Require(fleet.Agents.Count == count, $"count={count}");
            Require(
                fleet.Agents.Select(agent => agent.State.DeviceId)
                    .Distinct(StringComparer.Ordinal)
                    .Count() == count,
                "DeviceId는 기기별로 독립이어야 합니다.");
            Require(
                fleet.Agents.All(agent =>
                    AgentHttpContract.IsTestOrQuestDeviceId(agent.State.DeviceId)),
                "테스트 DeviceId 형식이 잘못되었습니다.");

            if (count == 16)
            {
                QuestAgentInfo? status =
                    await AgentApi.GetStatusAsync(
                        fleet.Agents[0].Host,
                        fleet.Agents[0].Port);
                Require(status != null, "제품 AgentApi가 status를 읽지 못했습니다.");
                ContractValidationResult contract =
                    AgentHttpContract.ValidateStatus(
                        JsonSerializer.Serialize(
                            fleet.Agents[0].State,
                            SimulatorJson.Options));
                Require(contract.IsValid, string.Join("; ", contract.Errors));
                JsonObject malformed =
                    JsonNode.Parse(
                        JsonSerializer.Serialize(
                            fleet.Agents[0].State,
                            SimulatorJson.Options))!.AsObject();
                malformed["deviceId"] = 42;
                ContractValidationResult invalid =
                    AgentHttpContract.ValidateStatus(
                        malformed.ToJsonString());
                Require(
                    !invalid.IsValid,
                    "deviceId 자료형 오류가 계약 검사를 통과했습니다.");
            }
        }
    }

    private static async Task DiscoveryAndApiAsync()
    {
        string manifest = Path.Combine(_output, "discovery-manifest.json");
        await using AgentSimulatorFleet fleet = await StartFleetAsync(
            16,
            useSameIp: true,
            manifest);
        IntegrationTestRuntime.Configure(
        [
            "--mq-test-mode",
            "--mq-test-manifest", manifest,
            "--mq-test-data-root", Path.Combine(_output, "test-data")
        ]);

        double firstDiscoveryMs = 0;
        Stopwatch discovery = Stopwatch.StartNew();
        List<QuestAgentInfo> discovered =
            await AgentMdnsDiscovery.DiscoverAutomaticallyAsync(
                Array.Empty<RegisteredAgentTarget>(),
                mdnsTimeoutMs: 0,
                registeredProbeTimeoutMs: 5_000,
                onDiscovered: _ =>
                {
                    if (firstDiscoveryMs == 0)
                        firstDiscoveryMs = discovery.Elapsed.TotalMilliseconds;
                });
        discovery.Stop();
        _report.Metrics.FirstDiscoveryMs = firstDiscoveryMs;
        _report.Metrics.AllDiscoveryMs = discovery.Elapsed.TotalMilliseconds;
        Require(discovered.Count == 16, $"발견={discovered.Count}, expected=16");
        Require(
            discovered.Select(agent => agent.DeviceId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count() == 16,
            "기기 16대가 안정 ID로 구분되지 않았습니다.");
        Require(
            fleet.Agents.All(agent =>
                agent.ManagerEvidenceRequestCount == 0),
            "단순 검색 요청이 관리자 연결 증거로 기록되었습니다.");

        Task<QuestAgentInfo?>[] requests = fleet.Agents
            .Select(async agent =>
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                QuestAgentInfo? status =
                    await AgentApi.GetStatusAsync(agent.Host, agent.Port);
                stopwatch.Stop();
                if (status != null)
                    HttpDurations.Add(stopwatch.Elapsed.TotalMilliseconds);
                return status;
            })
            .ToArray();
        QuestAgentInfo?[] statuses = await Task.WhenAll(requests);
        Require(statuses.All(status => status != null), "병렬 status 실패가 있습니다.");
        Require(
            fleet.Agents.All(agent =>
                agent.ManagerEvidenceRequestCount == 0),
            "일반 AgentApi 상태 조회가 관리자 연결 증거로 기록되었습니다.");
        AgentStatusResult managerStatus =
            await AgentApi.GetStatusDetailedAsync(
                fleet.Agents[0].Host,
                fleet.Agents[0].Port,
                managerConnectionEvidence: true);
        Require(
            managerStatus.IsSuccess &&
            fleet.Agents[0].ManagerEvidenceRequestCount == 1,
            "등록 기기 상태 조회가 관리자 연결 증거를 기록하지 않았습니다.");
        _report.Metrics.ConnectionSuccesses =
            statuses.Count(status => status != null);
    }

    private static async Task StateAndNameCommandsAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(2);
        SimulatedAgent agent = fleet.Agents[0];
        using var client = new HttpClient();
        using var options = await client.SendAsync(
            new HttpRequestMessage(
                HttpMethod.Options,
                $"http://{agent.Host}:{agent.Port}/status"));
        Require(options.StatusCode == HttpStatusCode.NoContent, "OPTIONS 계약 불일치");
        using var unknown = await client.PostAsync(
            $"http://{agent.Host}:{agent.Port}/command/unknown",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Require(unknown.StatusCode == HttpStatusCode.NotFound,
            "알 수 없는 명령이 성공으로 처리되었습니다.");
        AgentCommandReply nameReply =
            await AgentApi.SetDeviceNameDetailedAsync(
                agent.Host,
                agent.Port,
                "통합 테스트 Quest",
                expectedDeviceId: agent.State.DeviceId);
        Require(nameReply.IsAcceptedSuccess, nameReply.RawResponse);
        QuestAgentInfo? changed =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(changed?.DeviceName == "통합 테스트 Quest", "이름 변경 미반영");

        AgentCommandReply clear =
            await AgentApi.ClearDeviceNameDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId);
        Require(clear.IsAcceptedSuccess, clear.RawResponse);
        Require(agent.State.DeviceNameExplicitlyCleared, "명시적 초기화 플래그 없음");

        agent.State.Battery = 24;
        agent.State.IsCharging = true;
        QuestAgentInfo? battery =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(
            battery?.Battery == 24 && battery.IsCharging,
            "배터리 또는 충전 상태 갱신 실패");

        AgentCommandReply capture =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId);
        Require(capture.IsAcceptedSuccess, capture.RawResponse);
        Require(agent.State.StreamGeneration > 1, "generation 갱신 실패");
    }

    private static async Task CaptureIntentWakeStopRetryAsync()
    {
        await using AgentSimulatorFleet fleet =
            await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        AgentStatusResult initial =
            await AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                TimeSpan.FromSeconds(2),
                agent.State.DeviceId);
        Require(
            initial.IsSuccess,
            initial.ErrorMessage ??
                "최초 capture intent 상태 조회 실패");
        CaptureIntentCommandContext commandContext =
            CaptureIntentCommandContext.Create(
                initial.Status!.AutoCapturePause,
                statusEvidenceCurrent: true);
        string sessionId =
            agent.State.AutoCapturePause
                .CaptureIntentSessionId;
        long requestRevision =
            agent.State.AutoCapturePause
                .CaptureIntentRevision;
        agent.Fault.CaptureCommandAsleepOnce = true;

        AgentCommandReply asleep =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId,
                allowManualStopResume: true,
                captureIntentContext: commandContext);
        Require(
            asleep.Error == "device_asleep",
            asleep.RawResponse ??
                "device_asleep 재시도 조건 미생성");
        RequireLastCaptureIntent(
            agent,
            sessionId,
            requestRevision);

        agent.SetManualCaptureStop();
        long stopRevision =
            agent.State.AutoCapturePause
                .CaptureIntentRevision;
        Require(
            stopRevision > requestRevision,
            "수동 STOP revision이 증가하지 않았습니다.");
        AgentCommandReply staleRetry =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId,
                allowManualStopResume: true,
                captureIntentContext: commandContext);
        Require(
            !staleRetry.IsAcceptedSuccess &&
            staleRetry.StatusCode == HttpStatusCode.Conflict,
            staleRetry.RawResponse ??
                "지연 명령이 거절되지 않았습니다.");
        RequireLastCaptureIntent(
            agent,
            sessionId,
            requestRevision);
        Require(
            agent.State.StreamState == "STOPPED" &&
            agent.State.UserManuallyStopped &&
            agent.State.AutoCapturePause
                .CaptureIntentRevision == stopRevision,
            "이전 명령 재시도가 사용자 STOP을 해제했습니다.");

        AgentStatusResult afterStop =
            await AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                TimeSpan.FromSeconds(2),
                agent.State.DeviceId);
        CaptureIntentCommandContext freshContext =
            CaptureIntentCommandContext.Create(
                afterStop.Status!.AutoCapturePause,
                statusEvidenceCurrent: true);
        AgentCommandReply freshStart =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId,
                allowManualStopResume: true,
                captureIntentContext: freshContext);
        Require(
            freshStart.IsAcceptedSuccess,
            freshStart.RawResponse);
        Require(
            agent.State.StreamState == "RUNNING" &&
            !agent.State.UserManuallyStopped,
            "STOP 이후 새 명시적 시작이 실패했습니다.");
        RequireLastCaptureIntent(
            agent,
            sessionId,
            stopRevision);

        agent.SetManualCaptureStop(
            replacementSessionId:
                "sim-process-replaced");
        AgentCommandReply replacedSession =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId,
                allowManualStopResume: true,
                captureIntentContext: freshContext);
        Require(
            !replacedSession.IsAcceptedSuccess,
            replacedSession.RawResponse ??
                "이전 Agent 세션 명령이 승인되었습니다.");
        Require(
            agent.State.StreamState == "STOPPED",
            "세션 교체 뒤 이전 명령이 캡처를 재개했습니다.");

        AgentStatusResult replacedStatus =
            await AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                TimeSpan.FromSeconds(2),
                agent.State.DeviceId);
        CaptureIntentCommandContext replacedContext =
            CaptureIntentCommandContext.Create(
                replacedStatus.Status!.AutoCapturePause,
                statusEvidenceCurrent: true);
        AgentCommandReply replacedStart =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId,
                allowManualStopResume: true,
                captureIntentContext: replacedContext);
        Require(
            replacedStart.IsAcceptedSuccess,
            replacedStart.RawResponse);
        Require(
            agent.State.StreamState == "RUNNING",
            "교체 세션의 새 명시적 시작이 실패했습니다.");

        long commandsBeforeLegacyGuard =
            agent.CaptureCommandCount;
        agent.State.AutoCapturePause
            .CaptureIntentSessionId = string.Empty;
        agent.State.AutoCapturePause
            .CaptureIntentRevision = -1;
        AgentCommandReply unsupportedGuard =
            await AgentApi.StartCaptureUiDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId);
        Require(
            unsupportedGuard.Error ==
                "capture_intent_guard_unsupported" &&
            agent.CaptureCommandCount ==
                commandsBeforeLegacyGuard,
            "계약 미지원 Agent에 수동 재개 명령이 전송됐습니다.");
    }

    private static void RequireLastCaptureIntent(
        SimulatedAgent agent,
        string expectedSessionId,
        long expectedRevision)
    {
        using JsonDocument body =
            JsonDocument.Parse(
                agent.LastCaptureCommandBody);
        Require(
            body.RootElement
                .GetProperty(
                    "expectedCaptureIntentSessionId")
                .GetString() ==
            expectedSessionId,
            "HTTP 본문의 최초 sessionId가 보존되지 않았습니다.");
        Require(
            body.RootElement
                .GetProperty(
                    "expectedCaptureIntentRevision")
                .GetInt64() ==
            expectedRevision,
            "HTTP 본문에 최신 STOP revision이 재부여됐습니다.");
    }

    private static async Task PartialFailureIsolationAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(16);
        fleet.Agents[5].SetFault(NetworkFault.HttpError);
        fleet.Agents[9].SetFault(NetworkFault.Delay, 600);
        QuestAgentInfo?[] statuses = await Task.WhenAll(
            fleet.Agents.Select(agent =>
                AgentApi.GetStatusAsync(agent.Host, agent.Port)));
        int failures = statuses.Count(status => status == null);
        Require(failures == 1, $"실패={failures}, expected=1");
        Require(statuses.Count(status => status != null) == 15,
            "일부 장애가 정상 기기에 전파되었습니다.");

        var registered = fleet.Agents.Select((agent, index) =>
            new RegisteredAgentTarget
            {
                DeviceId = agent.State.DeviceId,
                Host = agent.Host,
                Port = agent.Port
            }).ToArray();
        IReadOnlyList<QuestAgentInfo> discovered =
            await AgentMdnsDiscovery.DiscoverAutomaticallyAsync(
                registered,
                mdnsTimeoutMs: 0,
                registeredProbeTimeoutMs: 1_000);
        Require(discovered.Count == 15, "정상 15대 발견 예상");

        await using AgentSimulatorFleet twentyDevices =
            await StartFleetAsync(20);
        var coordinator = new QuestFleetCoordinator();
        IReadOnlyList<FleetDeviceResult> coordinatorResults =
            await coordinator.LaunchAndStartCaptureAsync(
                twentyDevices.Agents.Select(agent =>
                    new QuestEndpoint
                    {
                        Name = agent.State.DeviceName,
                        Host = agent.Host,
                        Port = agent.Port,
                        DeviceId = agent.State.DeviceId
                    }),
                "com.StoryWing.Integration");
        Require(
            coordinatorResults.Count == 20,
            $"제품 제한={coordinatorResults.Count}, expected=20");
        Require(
            coordinatorResults.All(result => result.Success),
            "20대 제한 내 명령 흐름 실패");
    }

    private static async Task DisconnectReconnectAndSwapAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(
            2,
            useSameIp: true);
        SimulatedAgent first = fleet.Agents[0];
        SimulatedAgent second = fleet.Agents[1];
        string firstId = first.State.DeviceId;
        string secondId = second.State.DeviceId;
        await first.DisconnectAsync();
        Require(
            await AgentApi.GetStatusAsync(first.Host, first.Port) == null,
            "연결 해제가 반영되지 않았습니다.");

        Stopwatch reconnect = Stopwatch.StartNew();
        await first.ReconnectAsync();
        QuestAgentInfo? restored = null;
        for (int attempt = 0; attempt < 10 && restored == null; attempt++)
        {
            restored = await AgentApi.GetStatusAsync(first.Host, first.Port);
            if (restored == null)
                await Task.Delay(20);
        }
        reconnect.Stop();
        Require(restored != null, "재연결에 실패했습니다.");
        _report.Metrics.ReconnectMs = reconnect.Elapsed.TotalMilliseconds;
        Require(restored!.DeviceId == firstId, "재연결 후 DeviceId 변경");

        await fleet.SwapEndpointsAsync(0, 1);
        QuestAgentInfo? nowFirst =
            await AgentApi.GetStatusAsync(first.Host, first.Port);
        QuestAgentInfo? nowSecond =
            await AgentApi.GetStatusAsync(second.Host, second.Port);
        Require(nowFirst?.DeviceId == firstId, "첫 IP/포트 교환 추적 실패");
        Require(nowSecond?.DeviceId == secondId, "둘 IP/포트 교환 추적 실패");

        first.SetFault(NetworkFault.LateResponse);
        Task<QuestAgentInfo?> late =
            AgentApi.GetStatusAsync(first.Host, first.Port);
        await Task.Delay(100);
        first.Fault.Mode = NetworkFault.None;
        await fleet.MoveAsync(
            0,
            first.Host,
            first.Port + 1_000);
        QuestAgentInfo? moved =
            await AgentApi.GetStatusAsync(first.Host, first.Port);
        Require(moved?.DeviceId == firstId, "네트워크 변경 후 현재 응답 실패");
        Require(await late == null, "이전 주소의 늦은 응답이 성공 처리되었습니다.");
    }

    private static async Task SameIpLateIdentityMismatchAsync()
    {
        await using AgentSimulatorFleet fleet =
            await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        string oldDeviceId =
            agent.State.DeviceId;
        const string replacementDeviceId =
            "BBBBBBBBBBBBBBBB";
        Require(
            !string.Equals(
                oldDeviceId,
                replacementDeviceId,
                StringComparison.OrdinalIgnoreCase),
            "동일 IP 교체 시나리오의 DeviceId가 중복됐습니다.");

        agent.SetFault(
            NetworkFault.Delay,
            300);
        long requestCount =
            agent.RequestCount;
        Task<AgentStatusResult> old =
            AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                TimeSpan.FromSeconds(2),
                oldDeviceId);

        for (int attempt = 0;
             attempt < 200 &&
             agent.RequestCount == requestCount;
             attempt++)
        {
            await Task.Delay(5);
        }
        Require(
            agent.RequestCount > requestCount,
            "지연 동일 IP 요청이 Agent에 도착하지 않았습니다.");

        agent.SetFault(NetworkFault.None);
        agent.State.DeviceId =
            replacementDeviceId;
        AgentStatusResult current =
            await AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                TimeSpan.FromSeconds(2),
                replacementDeviceId);
        Require(
            current.IsSuccess,
            $"교체 기기 최신 응답 실패: {current.FailureKind}");

        long appliedSequence = 0;
        Require(
            AgentStatusSequencePolicy.TryAdvance(
                ref appliedSequence,
                candidateSequence: 2),
            "최신 동일 IP 응답 sequence가 적용되지 않았습니다.");

        AgentStatusResult stale = await old;
        Require(
            stale.FailureKind ==
                AgentStatusFailureKind
                    .DeviceIdentityMismatch &&
            stale.ObservedDeviceId ==
                replacementDeviceId,
            "늦은 이전 DeviceId 응답이 mismatch로 분류되지 않았습니다.");
        Require(
            !AgentStatusSequencePolicy.TryAdvance(
                ref appliedSequence,
                candidateSequence: 1) &&
            appliedSequence == 2,
            "늦은 동일 IP mismatch가 최신 유효 응답을 덮어썼습니다.");
    }

    private static async Task FleetSlowDeviceIsolationAsync()
    {
        var slowRelease =
            new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var fastCompleted =
            new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var executor =
            new DeterministicFleetExecutor(
                async (device, stage, cancellationToken) =>
                {
                    if (device.Name == "slow" &&
                        stage == "wake")
                    {
                        await slowRelease.Task
                            .WaitAsync(cancellationToken);
                    }
                    if (device.Name == "fast" &&
                        stage == "capture")
                    {
                        fastCompleted.TrySetResult();
                    }
                });
        var coordinator = new QuestFleetCoordinator(
            maxConcurrentWake: 2,
            maxConcurrentLaunch: 2,
            maxConcurrentCapture: 2,
            maxConcurrentDevices: 2,
            executor: executor);
        QuestEndpoint[] devices =
        [
            SyntheticEndpoint(0, "slow"),
            SyntheticEndpoint(1, "fast")
        ];

        Task<IReadOnlyList<FleetDeviceResult>> run =
            coordinator.LaunchAndStartCaptureAsync(
                devices,
                "com.MultiQuest.Test");
        await fastCompleted.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(
            !run.IsCompleted,
            "느린 기기가 완료되기 전에 전체 Fleet가 종료됐습니다.");

        slowRelease.TrySetResult();
        IReadOnlyList<FleetDeviceResult> results =
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        FleetDeviceResult fast =
            results.Single(result =>
                result.Device.Name == "fast");
        Require(
            fast.Success &&
            fast.StageTimings.Count == 3 &&
            fast.WakeElapsedMilliseconds.HasValue &&
            fast.LaunchQueueWaitMilliseconds.HasValue &&
            fast.CaptureElapsedMilliseconds.HasValue,
            "빠른 기기의 stage timing 또는 partial result가 누락됐습니다.");
        Require(
            results.All(result => result.Success),
            "느린 기기가 다른 기기의 결과에 영향을 줬습니다.");
    }

    private static async Task FleetTwentyDeviceCapAsync()
    {
        var executor =
            new DeterministicFleetExecutor(
                async (_, stage, cancellationToken) =>
                {
                    if (stage == "wake")
                    {
                        await Task.Delay(
                            Timeout.InfiniteTimeSpan,
                            cancellationToken);
                    }
                });
        var coordinator = new QuestFleetCoordinator(
            maxConcurrentWake: 32,
            maxConcurrentLaunch: 32,
            maxConcurrentCapture: 32,
            maxConcurrentDevices: 32,
            executor: executor);
        using var cancellation =
            new CancellationTokenSource();
        Task<IReadOnlyList<FleetDeviceResult>> run =
            coordinator.LaunchAndStartCaptureAsync(
                Enumerable.Range(0, 32)
                    .Select(index =>
                        SyntheticEndpoint(index)),
                "com.MultiQuest.Test",
                cancellationToken: cancellation.Token);

        await WaitUntilAsync(
            () => executor.WakeStartedCount == 20,
            TimeSpan.FromSeconds(2));
        Require(
            executor.WakeStartedCount == 20,
            $"동시 wake 시작 수={executor.WakeStartedCount}, expected=20");
        cancellation.Cancel();
        IReadOnlyList<FleetDeviceResult> results =
            await run.WaitAsync(TimeSpan.FromSeconds(2));
        Require(
            results.Count == 20 &&
            results.All(result => result.Cancelled),
            "32대 입력의 hard cap 또는 취소 결과가 20대와 다릅니다.");
        await Task.Delay(50);
        Require(
            executor.WakeStartedCount == 20,
            "취소 뒤 21번째 기기 실행이 늦게 시작됐습니다.");
    }

    private static async Task FleetQueuedCancellationAsync()
    {
        var executor =
            new DeterministicFleetExecutor(
                async (_, stage, cancellationToken) =>
                {
                    if (stage == "wake")
                    {
                        await Task.Delay(
                            Timeout.InfiniteTimeSpan,
                            cancellationToken);
                    }
                });
        var coordinator = new QuestFleetCoordinator(
            maxConcurrentWake: 1,
            maxConcurrentLaunch: 1,
            maxConcurrentCapture: 1,
            maxConcurrentDevices: 3,
            executor: executor);
        using var cancellation =
            new CancellationTokenSource();
        Task<IReadOnlyList<FleetDeviceResult>> run =
            coordinator.LaunchAndStartCaptureAsync(
                Enumerable.Range(0, 3)
                    .Select(index =>
                        SyntheticEndpoint(index)),
                "com.MultiQuest.Test",
                cancellationToken: cancellation.Token);
        await WaitUntilAsync(
            () => executor.WakeStartedCount == 1,
            TimeSpan.FromSeconds(2));
        await Task.Delay(50);
        cancellation.Cancel();

        IReadOnlyList<FleetDeviceResult> results =
            await run.WaitAsync(TimeSpan.FromSeconds(2));
        Require(
            results.All(result =>
                result.Cancelled &&
                result.CancellationStage == "wake"),
            "worker 또는 stage queue 취소가 기기별 partial result로 보존되지 않았습니다.");
        Require(
            results.Count(result =>
                result.StageTimings.Any(timing =>
                    timing.Stage == "wake" &&
                    timing.Cancelled &&
                    !timing.Started)) >= 2,
            "대기 stage가 취소 상태와 queue wait timing을 보존하지 않았습니다.");
        await Task.Delay(50);
        Require(
            executor.WakeStartedCount == 1,
            "queue 취소 뒤 wake action이 늦게 실행됐습니다.");
    }

    private static async Task FleetThirtyTwoSyntheticScaleAsync()
    {
        var executor =
            new DeterministicFleetExecutor(
                async (_, _, cancellationToken) =>
                {
                    await Task.Delay(2, cancellationToken);
                });
        var coordinator = new QuestFleetCoordinator(
            executor: executor);
        IReadOnlyList<FleetDeviceResult> results =
            await coordinator.LaunchAndStartCaptureAsync(
                Enumerable.Range(0, 32)
                    .Select(index =>
                        SyntheticEndpoint(index)),
                "com.MultiQuest.Test");

        Require(
            results.Count == 20,
            $"32 synthetic 결과={results.Count}, expected=20");
        Require(
            results.All(result =>
                result.Success &&
                result.StageTimings.Count == 3 &&
                result.TotalManagerElapsedMilliseconds >= 0),
            "32대 synthetic flow에서 partial timing 결과가 손실됐습니다.");
        Require(
            executor.WakeStartedCount == 20 &&
            executor.MaximumActiveOperations <= 20,
            "32대 scale에서 실행 흐름이 20대를 초과했습니다.");
    }

    private static async Task IdentityCollisionAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(2);
        long executedBefore =
            fleet.Agents[0].ExecutedCommandCount;
        AgentCommandReply unguarded =
            await AgentApi.LaunchAppDetailedAsync(
                fleet.Agents[0].Host,
                fleet.Agents[0].Port,
                "com.StoryWing.Unguarded");
        Require(
            unguarded.Error == "expected_device_id_required" &&
            fleet.Agents[0].ExecutedCommandCount == executedBefore,
            "등록 DeviceId 없는 상태 변경 명령이 차단되지 않았습니다.");

        fleet.Agents[1].State.DeviceId = fleet.Agents[0].State.DeviceId;
        AgentIdentityMatch duplicate = AgentIdentity.FindMatch(
            new[]
            {
                Snapshot(fleet.Agents[0], "first"),
                Snapshot(fleet.Agents[1], "second")
            },
            Snapshot(fleet.Agents[1], "incoming"));
        Require(
            duplicate.Kind == AgentIdentityMatchKind.Collision,
            "동일 ID 충돌 경로가 변경되었습니다.");
        _report.Metrics.DuplicateRegistrations++;

        fleet.Agents[1].State.DeviceId = "invalid";
        Require(
            !AgentIdentity.IsValidDeviceId(fleet.Agents[1].State.DeviceId),
            "무효 ID가 허용되었습니다.");

        const string expectedDeviceId = "AAAAAAAAAAAAAAAA";
        await using AgentSimulatorFleet replacementFleet =
            await StartFleetAsync(1);
        SimulatedAgent replacement = replacementFleet.Agents[0];
        replacement.State.DeviceId = expectedDeviceId;
        replacement.DeviceIdAfterNextStatus = "BBBBBBBBBBBBBBBB";

        AgentCommandReply blocked =
            await AgentApi.StopAllStoryWingFastDetailedAsync(
                replacement.Host,
                replacement.Port,
                expectedDeviceId: expectedDeviceId);
        Require(
            blocked.Error == "device_identity_mismatch",
            $"명령 직전 기기 교체가 차단되지 않았습니다. error={blocked.Error}");
        Require(
            replacement.ExecutedCommandCount == 0,
            "잘못된 DeviceId로 상태 변경 명령이 Agent에서 실행되었습니다.");

        replacement.State.DeviceId = expectedDeviceId;
        replacement.DeviceIdAfterNextStatus = string.Empty;
        replacement.SetFault(
            NetworkFault.MissingRequiredFields);
        long commandsBeforeMissingIdentity =
            replacement.ExecutedCommandCount;
        AgentCommandReply unavailableIdentity =
            await AgentApi.StopAllStoryWingFastDetailedAsync(
                replacement.Host,
                replacement.Port,
                expectedDeviceId: expectedDeviceId);
        replacement.SetFault(NetworkFault.None);
        Require(
            unavailableIdentity.Error ==
                "device_identity_unavailable" &&
            replacement.ExecutedCommandCount ==
                commandsBeforeMissingIdentity,
            "누락 DeviceId 응답에 상태 변경 명령이 전송되었습니다.");

        await using AgentSimulatorFleet legacyReplacementFleet =
            await StartFleetAsync(1);
        SimulatedAgent legacyReplacement =
            legacyReplacementFleet.Agents[0];
        legacyReplacement.State.DeviceId = expectedDeviceId;
        legacyReplacement.DeviceIdAfterNextStatus =
            "BBBBBBBBBBBBBBBB";
        legacyReplacement
            .DisableBoundCommandRoutesAfterNextStatus = true;

        AgentCommandReply legacyBlocked =
            await AgentApi.StopAllStoryWingFastDetailedAsync(
                legacyReplacement.Host,
                legacyReplacement.Port,
                expectedDeviceId: expectedDeviceId);
        Require(
            !legacyBlocked.IsAcceptedSuccess &&
            legacyReplacement.ExecutedCommandCount == 0,
            "사전 확인 후 교체된 구버전 Agent가 명령을 실행했습니다.");
    }

    private static async Task MirrorStateTransitionsAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        foreach (string state in
                 new[]
                 {
                     "RUNNING",
                     "STARTING",
                     "FROZEN",
                     "ERROR",
                     "WAITING_PERMISSION",
                     "STOPPED"
                 })
        {
            await agent.SetStreamStateAsync(state);
            QuestAgentInfo? status =
                await AgentApi.GetStatusAsync(agent.Host, agent.Port);
            Require(status?.StreamState == state, $"state={state}");
        }

        long stoppedFrames = agent.State.EncodedFrameCount;
        await Task.Delay(20);
        QuestAgentInfo? stopped =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(
            stopped?.EncodedFrameCount == stoppedFrames,
            "수동 중지 상태에서 프레임 수가 증가했습니다.");

        agent.State.DeviceIdle = true;
        agent.State.Interactive = false;
        agent.State.ScreenShareApproved = false;
        QuestAgentInfo? sleeping =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(sleeping?.DeviceIdle == true, "절전 상태 미반영");
        Require(sleeping?.Interactive == false, "화면 off 상태 미반영");

        agent.ManualFrames = true;
        agent.SetDisplayState(true, Environment.TickCount64);
        await agent.ResumeCaptureExplicitlyAsync();
        agent.PublishSyntheticFrame(true);
        QuestAgentInfo? awake =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(awake?.StreamState == "RUNNING", "절전 해제 미반영");
        long? frames = awake?.EncodedFrameCount;
        agent.PublishSyntheticFrame(false);
        QuestAgentInfo? next =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(next?.EncodedFrameCount > frames, "프레임 증가가 없습니다.");

        long generation = agent.State.StreamGeneration;
        agent.State.StreamGeneration--;
        Require(agent.State.StreamGeneration < generation, "이전 generation 재현 실패");
    }

    private static async Task CommandRecoveryAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        AgentCommandReply accepted =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Test",
                expectedDeviceId: agent.State.DeviceId);
        Require(accepted.IsAcceptedSuccess, accepted.RawResponse);

        agent.Fault.FailCommandsAfterAcceptance = true;
        AgentCommandReply failed =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Fail",
                expectedDeviceId: agent.State.DeviceId);
        Require(failed.IsExplicitFailure, "실행 실패가 명시적으로 처리되지 않았습니다.");
        agent.Fault.FailCommandsAfterAcceptance = false;

        agent.Fault.LoseCommandResponse = true;
        AgentCommandReply lost =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Lost",
                expectedDeviceId: agent.State.DeviceId);
        agent.Fault.LoseCommandResponse = false;
        Require(lost.IsDeliveryUncertain, "응답 유실이 delivery uncertain으로 분류되지 않았습니다.");
        AgentOperationInfo? stored =
            await AgentApi.GetOperationAsync(
                agent.Host,
                agent.Port,
                agent.State.LatestOperation.OperationId);
        Require(stored?.Completed == true, "실제 완료 후 operation 조회 실패");

        agent.Fault.OldCommandResponse = true;
        AgentCommandReply staleCommand =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Stale",
                expectedDeviceId: agent.State.DeviceId);
        Require(
            staleCommand.IsAcceptedSuccess && !staleCommand.Completed,
            "이전 명령 응답의 접수 상태가 재현되지 않았습니다.");
        agent.Fault.OldCommandResponse = false;

        AgentCommandReply stopped =
            await AgentApi.StopAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Stale",
                expectedDeviceId: agent.State.DeviceId);
        AgentCommandReply launchedAfterStop =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Restart",
                expectedDeviceId: agent.State.DeviceId);
        Require(
            stopped.IsAcceptedSuccess &&
            launchedAfterStop.IsAcceptedSuccess,
            "종료 직후 실행 요청 실패");

        long commandsBeforeLostStop =
            agent.ExecutedCommandCount;
        agent.Fault.LoseCommandResponse = true;
        AgentCommandReply lostStop =
            await AgentApi.StopAllStoryWingFastDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId);
        agent.Fault.LoseCommandResponse = false;
        Require(
            lostStop.IsDeliveryUncertain,
            "STOP 응답 유실이 delivery uncertain으로 분류되지 않았습니다.");
        await Task.Delay(350);
        Require(
            agent.ExecutedCommandCount ==
                commandsBeforeLostStop + 1,
            "응답 유실 STOP이 Manager 백그라운드 재전송으로 중복 실행됐습니다.");

        AgentCommandReply[] burst = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ =>
                AgentApi.LaunchAppDetailedAsync(
                    agent.Host,
                    agent.Port,
                    "com.StoryWing.Repeat",
                    expectedDeviceId: agent.State.DeviceId)));
        Require(burst.All(reply => reply.IsAcceptedSuccess || reply.IsDeliveryUncertain),
            "연속 클릭 시 응답 분류 실패");
    }

    private static async Task TestDataIsolationAsync()
    {
        string productionDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MultiQuest Management");
        string[] productionFiles =
        [
            Path.Combine(AppContext.BaseDirectory, "settings.json"),
            .. SnapshotFiles(productionDirectory)
        ];
        Dictionary<string, string> before =
            await SnapshotChecksumsAsync(productionFiles);
        string testRoot = Path.Combine(_output, "isolated-data");
        string processManifest = Path.Combine(testRoot, "process-manifest.json");
        Directory.CreateDirectory(testRoot);
        IntegrationTestRuntime.Configure(
        [
            "--mq-test-mode",
            "--mq-test-manifest", processManifest,
            "--mq-test-data-root", testRoot
        ]);
        AgentNameRecoveryStore store = AgentNameRecoveryStore.Load();
        Require(
            store.RegistryFilePath.StartsWith(
                testRoot,
                StringComparison.OrdinalIgnoreCase),
            "운영 registry 경로로 설정되었습니다.");
        await store.FlushAsync();

        string managerPath = Path.Combine(
            AppContext.BaseDirectory,
            "MultiQuest-Management.exe");
        string simulatorPath = Path.Combine(
            AppContext.BaseDirectory,
            "MultiQuest-AgentSimulator.exe");
        Require(File.Exists(managerPath), "관리자 실행 파일이 없습니다.");
        Require(File.Exists(simulatorPath), "시뮬레이터 실행 파일이 없습니다.");

        Process? simulator = null;
        Process? manager = null;
        using var processJob =
            new WindowsOwnedProcessJob();
        try
        {
            simulator = StartProcess(
                simulatorPath,
                new[]
                {
                    "--count", "1",
                    "--base-port", FindConsecutivePortRange(1).ToString(),
                    "--duration-seconds", "4",
                    "--manifest", processManifest
                });
            processJob.Assign(simulator);
            Stopwatch manifestWait = Stopwatch.StartNew();
            while (!File.Exists(processManifest) &&
                   manifestWait.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(50);
            }
            Require(File.Exists(processManifest), "시뮬레이터 매니페스트 생성 실패");
            manager = StartProcess(
                managerPath,
                new[]
                {
                    "--mq-test-mode",
                    "--mq-test-manifest", processManifest,
                    "--mq-test-data-root", testRoot,
                    "--mq-test-exit-after-ms", "2500"
                });
            processJob.Assign(manager);
            await Task.Delay(1_000);
            Require(!manager.HasExited, "관리자가 조기 종료되었습니다.");
            Require(!simulator.HasExited, "시뮬레이터가 조기 종료되었습니다.");
            RecordProcessMetrics(manager, simulator);
            await manager.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await simulator.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Require(manager.ExitCode == 0, $"관리자 종료 코드={manager.ExitCode}");
            Require(simulator.ExitCode == 0, $"시뮬레이터 종료 코드={simulator.ExitCode}");
            Require(
                Directory.Exists(Path.Combine(testRoot, "Settings")) &&
                Directory.Exists(Path.Combine(testRoot, "AgentRegistry")) &&
                Directory.Exists(Path.Combine(testRoot, "StartupProfiles")),
                "실제 관리자 프로세스의 테스트 격리 산출물이 부족합니다.");

            Dictionary<string, string> after =
                await SnapshotChecksumsAsync(
                [
                    .. productionFiles,
                    .. SnapshotFiles(productionDirectory)
                ]);
            Require(
                SnapshotEqual(before, after),
                "실제 관리자 테스트 모드가 운영 데이터 파일을 변경했습니다.");
        }
        finally
        {
            await StopOwnedProcessAsync(manager);
            await StopOwnedProcessAsync(simulator);
            manager?.Dispose();
            simulator?.Dispose();
        }
    }

    private static async Task CleanupPortsAsync()
    {
        int[] ports;
        await using (AgentSimulatorFleet fleet = await StartFleetAsync(4))
        {
            ports = fleet.Agents.Select(agent => agent.Port).ToArray();
        }

        foreach (int port in ports)
        {
            using var client = new TcpClient();
            bool connected = false;
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
                connected = true;
            }
            catch (SocketException)
            {
            }
            Require(!connected, $"종료 후 포트가 열려 있습니다: {port}");
        }
        _report.Metrics.RemainingPorts.Clear();
    }

    private static async Task DelayFaultAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        foreach (int delay in new[] { 100, 500, 1_000, 3_000, 5_000 })
        {
            agent.SetFault(NetworkFault.Delay, delay);
            Stopwatch stopwatch = Stopwatch.StartNew();
            QuestAgentInfo? status =
                await AgentApi.GetStatusAsync(agent.Host, agent.Port);
            stopwatch.Stop();
            if (delay < 5_000)
                Require(status != null, $"delay={delay} 응답 실패");
            Require(
                stopwatch.Elapsed.TotalMilliseconds >=
                (delay == 5_000 ? 4_500 : delay * 0.8),
                $"delay={delay} 주입이 적용되지 않았습니다.");
        }
        agent.SetFault(NetworkFault.None);
    }

    private static async Task TimeoutFaultAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.SetFault(NetworkFault.Timeout);
        QuestAgentInfo? status =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(status == null, "5초 시간 초과가 감지되지 않았습니다.");
        await agent.DisconnectAsync();
        Require(
            await AgentApi.GetStatusAsync(agent.Host, agent.Port) == null,
            "연결 거절 상태가 감지되지 않았습니다.");
        Stopwatch stopwatch = Stopwatch.StartNew();
        await agent.ReconnectAsync();
        Require(
            await AgentApi.GetStatusAsync(agent.Host, agent.Port) != null,
            "재연결 후 복구 실패");
        _report.Metrics.ReconnectMs =
            Math.Max(_report.Metrics.ReconnectMs, stopwatch.Elapsed.TotalMilliseconds);
    }

    private static async Task NetworkResponseFaultAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        foreach (NetworkFault fault in
                 new[]
                 {
                     NetworkFault.CloseDuringResponse,
                     NetworkFault.InvalidJson,
                     NetworkFault.HttpError
                 })
        {
            agent.SetFault(fault);
            Require(
                await AgentApi.GetStatusAsync(agent.Host, agent.Port) == null,
                $"{fault}가 null로 분류되지 않았습니다.");
        }
        agent.SetFault(NetworkFault.None);
        Require(
            await AgentApi.GetStatusAsync(agent.Host, agent.Port) != null,
            "장애 복구 후 정상 응답 없음");
    }

    private static async Task IntermittentDropAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.Fault.DropEveryNthRequest = 2;
        agent.SetFault(NetworkFault.IntermittentDrop);
        int success = 0;
        long requestCountBefore = agent.RequestCount;
        for (int index = 0; index < 8; index++)
        {
            if (await AgentApi.GetStatusAsync(agent.Host, agent.Port) != null)
                success++;
        }
        long handledRequests = agent.RequestCount - requestCountBefore;
        Require(success > 0, $"간헐 성공={success}");
        Require(handledRequests > 8, $"자동 재시도 요청={handledRequests}");
        _report.Metrics.RetryCount +=
            Math.Max(0, (int)(handledRequests - 8));
    }

    private static async Task StaleGenerationAndLateResponseAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        long current = 10;
        agent.State.StreamGeneration = current - 1;
        QuestAgentInfo? stale =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(stale?.StreamGeneration < current, "이전 generation 응답 재현 실패");
        var baseline = new QuestAgentInfo
        {
            ApiVersion = 7,
            StreamState = "RUNNING",
            CaptureServiceAlive = true,
            CaptureCleanupInProgress = false,
            EncodedFrameCount = 1,
            FrameAgeMs = 0,
            StreamGeneration = current
        };
        Require(
            !MirroringReadinessPolicy.IsNewCaptureReady(
                stale,
                baseline,
                current),
            "제품 정책이 이전 generation을 새 캡처로 승인했습니다.");
        agent.State.StreamGeneration = current;
        agent.SetFault(NetworkFault.LateResponse, 3_000);
        Require(
            await AgentApi.GetStatusAsync(agent.Host, agent.Port) != null,
            "늦은 응답을 읽지 못했습니다.");
    }

    private static Task VideoToolAvailabilityAsync()
    {
        bool ffmpeg =
            MediaToolResolver.TryResolve(
                "ffmpeg",
                out _,
                FindRepositoryRoot());
        if (!ffmpeg)
        {
            _report.Warnings.Add(
                "FFmpeg가 없어 로컬 RTSP 영상 재생(B)과 송출 CPU 측정은 SKIP입니다.");
            return Task.CompletedTask;
        }
        _report.Warnings.Add(
            "FFmpeg는 확인됐지만 송출 RTSP 서버가 지정되지 않아 영상 재생은 SKIP입니다.");
        return Task.CompletedTask;
    }

    private static async Task DiagnosticNormalAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        (ConnectionDiagnosticSnapshot diagnostic, AgentStatusResult result) =
            await ProbeDiagnosticAsync(fleet.Agents[0]);
        Require(result.IsSuccess, result.FailureKind.ToString());
        Require(!diagnostic.IsVisible, diagnostic.Code);
    }

    private static async Task DiagnosticResponseDelayAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        await RequireDelayedSuccessAsync(agent, CreateDiagnosticDevice(agent));
    }

    private static async Task RequireDelayedSuccessAsync(SimulatedAgent agent, Device device)
    {
        agent.SetFault(NetworkFault.Delay, 1_200);
        var (diagnostic, result) = await ProbeDiagnosticAsync(
            agent, TimeSpan.FromSeconds(2), device: device);
        Require(result.IsSuccess && result.Stage == AgentStatusRequestStage.Completed,
            $"지연 응답 실패 {result.FailureKind} / {result.Stage}");
        Require(result.ElapsedMilliseconds >= 1_100 &&
                diagnostic.LastResponseMilliseconds == result.ElapsedMilliseconds,
            $"지연 주입 또는 응답 시간 기록 누락 {result.ElapsedMilliseconds:F1} ms");
        Require(string.IsNullOrEmpty(diagnostic.Code) && !diagnostic.IsVisible &&
                !diagnostic.IsRecovering && !diagnostic.AutomaticRecoveryAllowed,
            $"정상 응답에 경고 또는 복구가 남았습니다. {diagnostic.Code}");
        Require(diagnostic.ConsecutiveFailures == 0 && diagnostic.NextRetryUtc == null &&
                diagnostic.LastSuccessfulConnectionUtc.HasValue &&
                diagnostic.LastStatusResponseUtc == diagnostic.LastSuccessfulConnectionUtc,
            "성공한 조회의 실패 횟수, 재시도 예약 또는 마지막 성공 시각 오류");
        Require(ConnectionDiagnosticPolicy.BuildDetailText(device).Contains(
                $"최근 응답 시간: {result.ElapsedMilliseconds:F1} ms", StringComparison.Ordinal),
            "상세 정보에서 지연 시간을 확인할 수 없습니다.");
    }

    private static async Task DiagnosticDelayedRecoveryAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        Device device = CreateDiagnosticDevice(agent);
        agent.SetFault(NetworkFault.Timeout);
        var (warning, result) = await ProbeDiagnosticAsync(
            agent, TimeSpan.FromMilliseconds(100), device: device);
        RequireCode(warning, "MQ-AGENT-002");
        Require(result.FailureKind == AgentStatusFailureKind.ConnectionTimeout &&
                warning.IsVisible && warning.ConsecutiveFailures == 1 &&
                warning.NextRetryUtc.HasValue && warning.AutomaticRecoveryAllowed,
            "실제 연결 시간 초과의 경고 또는 재시도 누락");
        await RequireDelayedSuccessAsync(agent, device);
    }

    private static async Task DiagnosticDelayedMismatchAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        Device device = CreateDiagnosticDevice(agent);
        device.AgentDeviceId = agent.State.DeviceId == "1111111111111111"
            ? "2222222222222222" : "1111111111111111";
        agent.SetFault(NetworkFault.Delay, 1_200);
        var (warning, result) = await ProbeDiagnosticAsync(agent, device: device);
        Require(result.ElapsedMilliseconds >= 1_100 &&
                result.FailureKind == AgentStatusFailureKind.DeviceIdentityMismatch,
            $"지연된 ID 불일치 분류 오류 {result.FailureKind}");
        RequireCode(warning, "MQ-ID-001");
        Require(warning.IsVisible && !warning.AutomaticRecoveryAllowed &&
                !warning.CanRequestReconnect, "ID 불일치 시 재연결 차단 실패");
    }

    private static async Task DiagnosticDelayedManualStopAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.State.StreamState = "STOPPED";
        agent.State.UserManuallyStopped = true;
        agent.State.AutoCapturePause.Paused = true;
        agent.State.AutoCapturePause.Indefinite = true;
        agent.State.AutoCapturePause.Reason = "MANUAL_STOP";
        agent.State.AutoCapturePause.PauseUntilMs = long.MaxValue;
        agent.SetFault(NetworkFault.Delay, 1_200);
        var (warning, result) = await ProbeDiagnosticAsync(agent);
        Require(result.IsSuccess && result.ElapsedMilliseconds >= 1_100,
            $"수동 중지 상태 응답 실패 {result.FailureKind}");
        RequireCode(warning, "MQ-STREAM-003");
        Require(warning.IsVisible && !warning.AutomaticRecoveryAllowed,
            "수동 중지 상태에서 자동 복구가 허용되었습니다.");
    }

    private static async Task DiagnosticConnectionTimeoutAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].SetFault(NetworkFault.Timeout);
        (ConnectionDiagnosticSnapshot diagnostic, AgentStatusResult result) =
            await ProbeDiagnosticAsync(
                fleet.Agents[0],
                TimeSpan.FromMilliseconds(100));
        Require(
            result.FailureKind ==
                AgentStatusFailureKind.ConnectionTimeout,
            result.FailureKind.ToString());
        Require(
            diagnostic.Code == "MQ-AGENT-002",
            diagnostic.Code);
    }

    private static async Task DiagnosticBodyTimeoutAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].SetFault(
            NetworkFault.ResponseBodyTimeout);
        (ConnectionDiagnosticSnapshot diagnostic, AgentStatusResult result) =
            await ProbeDiagnosticAsync(
                fleet.Agents[0],
                TimeSpan.FromMilliseconds(200));
        Require(
            result.FailureKind ==
                AgentStatusFailureKind.ResponseBodyTimeout,
            result.FailureKind.ToString());
        Require(
            diagnostic.Code == "MQ-AGENT-001",
            diagnostic.Code);
        AgentOperationInfo operation =
            await AgentApi.GetOperationAsync(
                fleet.Agents[0].Host,
                fleet.Agents[0].Port,
                "body-timeout",
                TimeSpan.FromMilliseconds(200));
        Require(
            operation.State == "TIMEOUT",
            $"operation body timeout={operation.State}");
    }

    private static async Task DiagnosticConnectionRefusedAsync()
    {
        var device = new Device
        {
            Name = "Refused",
            AgentHost = "127.0.0.1",
            AgentStatusPort = 18080,
            AgentDeviceId =
                Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(
                            "refused:classification")))[..16],
            Status = "Connected"
        };
        var exception = new HttpRequestException(
            "connection refused",
            new SocketException(
                (int)SocketError.ConnectionRefused));
        AgentStatusResult result = FailureResult(
            AgentApi.ClassifyHttpRequestFailure(
                exception,
                AgentStatusRequestStage.Connecting));
        ConnectionDiagnosticSnapshot diagnostic =
            ConnectionDiagnosticPolicy.Evaluate(
                new DeviceDiagnosticInput
                {
                    Device = device,
                    Result = result,
                    ManagerNetworkAvailable = true
                });
        Require(
            result.FailureKind ==
                AgentStatusFailureKind.ConnectionRefused,
            result.FailureKind.ToString());
        Require(
            diagnostic.Code == "MQ-AGENT-001",
            diagnostic.Code);
        await Task.CompletedTask;
    }

    private static async Task DiagnosticConnectionClosedAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].SetFault(
            NetworkFault.CloseDuringResponse);
        (ConnectionDiagnosticSnapshot diagnostic, AgentStatusResult result) =
            await ProbeDiagnosticAsync(fleet.Agents[0]);
        Require(
            result.FailureKind is
                AgentStatusFailureKind.InvalidJson or
                AgentStatusFailureKind.ConnectionInterrupted,
            result.FailureKind.ToString());
        Require(
            diagnostic.Code == "MQ-AGENT-001" ||
            diagnostic.Code == "MQ-AGENT-003",
            diagnostic.Code);
    }

    private static async Task DiagnosticIntermittentAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.Fault.DropEveryNthRequest = 2;
        agent.SetFault(NetworkFault.IntermittentDrop);
        long before = agent.RequestCount;
        for (int index = 0; index < 4; index++)
        {
            AgentStatusResult result =
                await AgentApi.GetStatusDetailedAsync(
                    agent.Host,
                    agent.Port,
                    TimeSpan.FromSeconds(1));
            Require(
                result.IsSuccess ||
                result.FailureKind ==
                    AgentStatusFailureKind.ConnectionInterrupted,
                result.FailureKind.ToString());
        }
        Require(
            agent.RequestCount > before + 4,
            $"간헐 실패 재시도가 관찰되지 않았습니다. requests={agent.RequestCount - before}");
    }

    private static async Task DiagnosticNetworkFaultAsync(
        NetworkFault fault,
        AgentStatusFailureKind expectedFailure,
        string expectedCode)
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].SetFault(fault);
        (ConnectionDiagnosticSnapshot diagnostic, AgentStatusResult result) =
            await ProbeDiagnosticAsync(fleet.Agents[0]);
        Require(
            result.FailureKind == expectedFailure,
            result.FailureKind.ToString());
        Require(
            diagnostic.Code == expectedCode,
            diagnostic.Code);
    }

    private static async Task DiagnosticLateResponseAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.SetFault(NetworkFault.LateResponse);
        Task<AgentStatusResult> old =
            AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                TimeSpan.FromMilliseconds(100));
        await Task.Delay(10);
        agent.SetFault(NetworkFault.None);
        AgentStatusResult current =
            await AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port);
        Require(current.IsSuccess, "최신 요청 응답 실패");
        AgentStatusResult stale = await old;
        Require(!stale.IsSuccess, "늦은 응답이 성공으로 적용되었습니다.");
    }

    private static async Task DiagnosticSleepAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].State.Interactive = false;
        fleet.Agents[0].State.DeviceIdle = true;
        ConnectionDiagnosticSnapshot diagnostic =
            (await ProbeDiagnosticAsync(fleet.Agents[0])).Diagnostic;
        RequireCode(diagnostic, "MQ-POWER-001");
        Require(!diagnostic.AutomaticRecoveryAllowed,
            "절전 상태에서 자동 wake가 허용되었습니다.");
        AgentCommandReply wake =
            await AgentApi.WakeScreenDetailedAsync(
                fleet.Agents[0].Host,
                fleet.Agents[0].Port,
                expectedDeviceId:
                    fleet.Agents[0].State.DeviceId);
        Require(wake.IsAcceptedSuccess, "명시적 wake가 실패했습니다.");
        Require(
            fleet.Agents[0].State.Interactive &&
            !fleet.Agents[0].State.DeviceIdle,
            "시뮬레이터 wake 상태 전환이 없습니다.");
    }

    private static async Task DiagnosticPowerSampleInvalidAsync()
    {
        await using AgentSimulatorFleet fleet =
            await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.State.Interactive = false;
        agent.State.DeviceIdle = true;
        agent.State.PowerSampleValid = false;

        (ConnectionDiagnosticSnapshot diagnostic, _) =
            await ProbeDiagnosticAsync(agent);
        RequireCode(diagnostic, "MQ-POWER-003");
        Require(
            diagnostic.Severity ==
                ConnectionDiagnosticSeverity.Information,
            "전원 상태 UNKNOWN가 별도 Information 진단이 아닙니다.");
        Require(
            !diagnostic.AutomaticRecoveryAllowed,
            "전원 상태 UNKNOWN에서 자동 복구가 허용되었습니다.");

        agent.State.StreamState = "STOPPED";
        agent.State.UserManuallyStopped = true;
        agent.State.AutoCapturePause.Paused = true;
        agent.State.AutoCapturePause.Indefinite = true;
        agent.State.AutoCapturePause.Reason =
            "MANUAL_STOP";
        agent.State.AutoCapturePause.PauseUntilMs =
            long.MaxValue;
        ConnectionDiagnosticSnapshot manualStop =
            (await ProbeDiagnosticAsync(agent)).Diagnostic;
        RequireCode(manualStop, "MQ-STREAM-003");
        Require(
            !manualStop.AutomaticRecoveryAllowed,
            "UNKNOWN 전원 상태가 수동 STOP 진단을 덮었습니다.");

        agent.State.StreamState = "ERROR";
        agent.State.UserManuallyStopped = false;
        agent.State.AutoCapturePause.Paused = false;
        agent.State.AutoCapturePause.Indefinite = false;
        agent.State.AutoCapturePause.Reason =
            string.Empty;
        agent.State.AutoCapturePause.PauseUntilMs = 0;
        agent.State.LastCaptureError =
            "encoder_failed";
        ConnectionDiagnosticSnapshot captureError =
            (await ProbeDiagnosticAsync(agent)).Diagnostic;
        RequireCode(captureError, "MQ-STREAM-001");
        Require(
            captureError.AutomaticRecoveryAllowed,
            "UNKNOWN 전원 상태가 capture ERROR 진단을 덮었습니다.");
    }

    private static async Task DiagnosticSleepThenTimeoutAsync()
    {
        await using AgentSimulatorFleet fleet =
            await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        Device device = CreateDiagnosticDevice(agent);
        agent.State.Interactive = false;
        agent.State.DeviceIdle = true;
        agent.State.PowerSampleValid = true;
        agent.State.PowerSampleAgeMs = 0;

        var observed =
            await ProbeDiagnosticAsync(
                agent,
                device: device);
        device.ApplyConnectionDiagnostic(
            observed.Diagnostic);
        RequireCode(
            observed.Diagnostic,
            "MQ-POWER-001");

        agent.SetFault(
            NetworkFault.Timeout);
        var delayed =
            await ProbeDiagnosticAsync(
                agent,
                TimeSpan.FromMilliseconds(100),
                device: device);
        RequireCode(
            delayed.Diagnostic,
            "MQ-POWER-001");
        Require(
            delayed.Result.FailureKind ==
                AgentStatusFailureKind.ConnectionTimeout,
            "최근 절전 응답 이후 시간초과 분류가 바뀌었습니다.");
    }

    private static async Task DiagnosticIdleCaptureAsync()
    {
        await using AgentSimulatorFleet fleet =
            await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.State.StreamState = "IDLE";
        agent.State.CaptureServiceAlive = false;
        agent.State.RtspClientCount = 0;
        agent.State.PowerSampleValid = true;

        (ConnectionDiagnosticSnapshot diagnostic, _) =
            await ProbeDiagnosticAsync(agent);
        Require(
            !diagnostic.IsVisible,
            "시청자 없는 IDLE이 영상 장애로 표시됐습니다.");
    }

    private static async Task DiagnosticStreamStateAsync(
        string state,
        string expectedCode)
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].State.StreamState = state;
        ConnectionDiagnosticSnapshot diagnostic =
            (await ProbeDiagnosticAsync(fleet.Agents[0])).Diagnostic;
        RequireCode(diagnostic, expectedCode);
    }

    private static async Task DiagnosticManualStopAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].State.StreamState = "STOPPED";
        fleet.Agents[0].State.UserManuallyStopped = true;
        fleet.Agents[0].State.AutoCapturePause.Paused = true;
        fleet.Agents[0].State.AutoCapturePause.Indefinite = true;
        fleet.Agents[0].State.AutoCapturePause.Reason =
            "MANUAL_STOP";
        fleet.Agents[0].State.AutoCapturePause.PauseUntilMs =
            long.MaxValue;
        ConnectionDiagnosticSnapshot diagnostic =
            (await ProbeDiagnosticAsync(fleet.Agents[0])).Diagnostic;
        RequireCode(diagnostic, "MQ-STREAM-003");
        Require(!diagnostic.AutomaticRecoveryAllowed,
            "수동 중지가 자동 오류로 처리되었습니다.");
    }

    private static async Task DiagnosticFrozenFrameAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        agent.State.StreamState = "RUNNING";
        agent.State.EncodedFrameCount = 10;
        agent.State.FrameAgeMs = 9_000;
        agent.Fault.FreezeEncodedFrames = true;
        ConnectionDiagnosticSnapshot diagnostic =
            (await ProbeDiagnosticAsync(agent)).Diagnostic;
        RequireCode(diagnostic, "MQ-STREAM-001");
        agent.State.CaptureServiceAlive = false;
        AgentCommandReply restart =
            await AgentApi.RestartCaptureDetailedAsync(
                agent.Host,
                agent.Port,
                expectedDeviceId: agent.State.DeviceId);
        Require(
            restart.IsAcceptedSuccess &&
            agent.State.CaptureServiceAlive,
            "시뮬레이터 capture 복구 상태 전환이 없습니다.");
    }

    private static async Task DiagnosticPlayerStallAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        (ConnectionDiagnosticSnapshot diagnostic, _) =
            await ProbeDiagnosticAsync(
                fleet.Agents[0],
                playerStalled: true);
        RequireCode(diagnostic, "MQ-PLAYER-001");
    }

    private static async Task DiagnosticIdentityCollisionAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        Device device = CreateDiagnosticDevice(fleet.Agents[0]);
        device.IdentityConflictMessage = "duplicate";
        ConnectionDiagnosticSnapshot diagnostic =
            (await ProbeDiagnosticAsync(
                fleet.Agents[0],
                device: device)).Diagnostic;
        RequireCode(diagnostic, "MQ-ID-001");
        Require(!diagnostic.CanRequestReconnect,
            "ID 충돌에서 원격 명령이 허용되었습니다.");
    }

    private static async Task DiagnosticIdentityPendingAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].State.DeviceIdAvailable = false;
        fleet.Agents[0].State.DeviceIdState = "PENDING";
        ConnectionDiagnosticSnapshot diagnostic =
            (await ProbeDiagnosticAsync(fleet.Agents[0])).Diagnostic;
        RequireCode(diagnostic, "MQ-ID-002");
    }

    private static async Task DiagnosticRecoveryClearAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        Device device = CreateDiagnosticDevice(agent);
        agent.SetFault(NetworkFault.HttpError);
        var failure = await ProbeDiagnosticAsync(
            agent,
            device: device);
        device.ApplyConnectionDiagnostic(failure.Diagnostic);
        Require(failure.Diagnostic.IsVisible, "오류가 표시되지 않았습니다.");
        agent.SetFault(NetworkFault.None);
        var recovered = await ProbeDiagnosticAsync(
            agent,
            device: device);
        Require(!recovered.Diagnostic.IsVisible,
            $"정상 복구 후 오류가 남았습니다: {recovered.Diagnostic.Code}");
    }

    private static Task DiagnosticFleetFailureAsync(
        int deviceCount,
        int failureCount)
    {
        Device[] devices = Enumerable.Range(0, deviceCount)
            .Select(index => CreateSyntheticDevice(index))
            .ToArray();
        for (int index = 0; index < failureCount; index++)
        {
            ApplyRepeatedFailure(
                devices[index],
                AgentStatusFailureKind.ConnectionRefused);
        }

        FleetDiagnosticSnapshot fleet =
            ConnectionDiagnosticPolicy.EvaluateFleet(
                managerNetworkAvailable: true,
                devices);
        Require(
            fleet.Code == "MQ-NET-002" == (failureCount >= 3),
            $"failureCount={failureCount}, code={fleet.Code}");
        return Task.CompletedTask;
    }

    private static Task DiagnosticFullFleetRecoveryAsync()
    {
        Device[] devices = Enumerable.Range(0, 16)
            .Select(CreateSyntheticDevice)
            .ToArray();
        foreach (Device device in devices)
        {
            ApplyRepeatedFailure(
                device,
                AgentStatusFailureKind.ConnectionRefused);
        }
        Require(
            ConnectionDiagnosticPolicy.EvaluateFleet(true, devices)
                .Code == "MQ-NET-002",
            "전체 공통 장애가 감지되지 않았습니다.");

        foreach (Device device in devices)
        {
            device.ApplyConnectionDiagnostic(
                ConnectionDiagnosticSnapshot.Normal());
        }
        Require(
            !ConnectionDiagnosticPolicy.EvaluateFleet(true, devices)
                .IsVisible,
            "복구 후 공통 안내가 제거되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task DiagnosticFleetScaleAsync(int count)
    {
        Device[] devices = Enumerable.Range(0, count)
            .Select(CreateSyntheticDevice)
            .ToArray();
        FleetDiagnosticSnapshot fleet =
            ConnectionDiagnosticPolicy.EvaluateFleet(true, devices);
        Require(!fleet.IsVisible, "정상 20대에서 공통 오류");
        return Task.CompletedTask;
    }

    private static async Task DiagnosticManualReconnectGuardAsync()
    {
        var guard = new DeviceRecoveryGuard();
        bool[] acquired = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ =>
                Task.Run(() => guard.Add("127.0.0.1"))));
        Require(
            acquired.Count(value => value) == 1 &&
            guard.Count == 1,
            "제품 복구 guard가 동시 진입을 차단하지 않았습니다.");
        guard.Remove("127.0.0.1");
        Require(guard.Add("127.0.0.1"), "복구 종료 후 재진입 실패");
    }

    private static async Task DiagnosticCancellationAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        fleet.Agents[0].SetFault(NetworkFault.Timeout);
        using var cancellation = new CancellationTokenSource(50);
        AgentStatusResult result =
            await AgentApi.GetStatusDetailedAsync(
                fleet.Agents[0].Host,
                fleet.Agents[0].Port,
                TimeSpan.FromSeconds(3),
                cancellationToken: cancellation.Token);
        Require(
            result.FailureKind ==
                AgentStatusFailureKind.RequestCancelled,
            result.FailureKind.ToString());
    }

    private static Task DiagnosticLegacyAgentAsync()
    {
        Device device = CreateSyntheticDevice(0);
        var status = new QuestAgentInfo
        {
            DeviceId = device.AgentDeviceId,
            DeviceIdAvailable = false,
            ApiVersion = 6,
            StreamState = "RUNNING",
            Interactive = false,
            DeviceIdle = false,
            RtspUrl = "rtsp://127.0.0.1:8554/live/1"
        };
        status.ReportedFields.UnionWith(
            ["apiVersion", "deviceId", "streamState", "rtspUrl"]);
        ConnectionDiagnosticSnapshot diagnostic =
            ConnectionDiagnosticPolicy.Evaluate(
                new DeviceDiagnosticInput
                {
                    Device = device,
                    Result = SuccessResult(status),
                    ManagerNetworkAvailable = true
                });
        Require(!diagnostic.IsVisible,
            $"구형 Agent 선택 필드 누락: {diagnostic.Code}");
        Require(
            ConnectionDiagnosticPolicy.BuildDetailText(
                    device,
                    maskDeviceId: true)
                .Contains("interactive: Unknown",
                    StringComparison.Ordinal),
            "누락 필드가 Unknown으로 표시되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task DiagnosticClosedNetworkAsync()
    {
        Device device = CreateSyntheticDevice(0);
        var status = new QuestAgentInfo
        {
            DeviceId = device.AgentDeviceId,
            DeviceIdAvailable = true,
            ApiVersion = 7,
            StreamState = "RUNNING",
            Interactive = true,
            DeviceIdle = false,
            CaptureServiceAlive = true,
            EncodedFrameCount = 1,
            FrameAgeMs = 0
        };
        status.ReportedFields.UnionWith(
            [
                "deviceId",
                "deviceIdAvailable",
                "streamState",
                "interactive",
                "deviceIdle",
                "captureServiceAlive",
                "frameAgeMs"
            ]);
        ConnectionDiagnosticSnapshot diagnostic =
            ConnectionDiagnosticPolicy.Evaluate(
                new DeviceDiagnosticInput
                {
                    Device = device,
                    Result = SuccessResult(status),
                    ManagerNetworkAvailable = true
                });
        Require(!diagnostic.IsVisible,
            "외부 인터넷 없음과 내부망 장애를 혼동했습니다.");
        return Task.CompletedTask;
    }

    private static async Task DiagnosticRecoveryDeduplicationAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(1);
        SimulatedAgent agent = fleet.Agents[0];
        var guard = new DeviceRecoveryGuard();
        int commands = 0;
        await Task.WhenAll(
            Enumerable.Range(0, 8).Select(async _ =>
            {
                if (!guard.Add(agent.Host))
                    return;
                try
                {
                    Interlocked.Increment(ref commands);
                    await Task.Delay(100);
                    AgentCommandReply reply =
                        await AgentApi.RestartCaptureDetailedAsync(
                            agent.Host,
                            agent.Port,
                            expectedDeviceId:
                                agent.State.DeviceId);
                    Require(reply.IsAcceptedSuccess, "복구 명령 실패");
                }
                finally
                {
                    guard.Remove(agent.Host);
                }
            }));
        Require(commands == 1, $"복구 명령 수={commands}, expected=1");
    }

    private static Task DiagnosticManagerNetworkDownAsync()
    {
        Device[] devices = Enumerable.Range(0, 4)
            .Select(CreateSyntheticDevice)
            .ToArray();
        foreach (Device device in devices)
        {
            device.ApplyConnectionDiagnostic(
                ConnectionDiagnosticPolicy.Evaluate(
                    new DeviceDiagnosticInput
                    {
                        Device = device,
                        Result = FailureResult(
                            AgentStatusFailureKind.NetworkUnavailable),
                        ManagerNetworkAvailable = false
                    }));
        }
        FleetDiagnosticSnapshot fleet =
            ConnectionDiagnosticPolicy.EvaluateFleet(
                managerNetworkAvailable: false,
                devices);
        Require(
            devices.All(device =>
                device.ConnectionDiagnostic.Code ==
                    "MQ-NET-001") &&
            fleet.Code == "MQ-NET-001",
            "관리자 네트워크 연결 해제가 구분되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static async Task<(
        ConnectionDiagnosticSnapshot Diagnostic,
        AgentStatusResult Result)> ProbeDiagnosticAsync(
        SimulatedAgent agent,
        TimeSpan? timeout = null,
        bool managerNetworkAvailable = true,
        bool playerStalled = false,
        Device? device = null)
    {
        Device target = device ?? CreateDiagnosticDevice(agent);
        AgentStatusResult result =
            await AgentApi.GetStatusDetailedAsync(
                agent.Host,
                agent.Port,
                timeout ?? TimeSpan.FromSeconds(2),
                target.AgentDeviceId);
        ConnectionDiagnosticSnapshot previous =
            target.ConnectionDiagnostic.Snapshot;
        ConnectionDiagnosticSnapshot diagnostic =
            ConnectionDiagnosticPolicy.Evaluate(
                new DeviceDiagnosticInput
                {
                    Device = target,
                    Result = result,
                    ManagerNetworkAvailable =
                        managerNetworkAvailable,
                    PlayerStalled = playerStalled,
                    PreviousFailureCount =
                        previous.ConsecutiveFailures,
                    PreviousLastSuccessfulConnectionUtc =
                        previous.LastSuccessfulConnectionUtc,
                    PreviousLastStatusResponseUtc =
                        previous.LastStatusResponseUtc,
                    RecoveryInProgress =
                        target.DiagnosticIsRecovering
                });
        target.LastAgentStatus = result.Status;
        target.ApplyConnectionDiagnostic(diagnostic);
        return (diagnostic, result);
    }

    private static Device CreateDiagnosticDevice(
        SimulatedAgent agent) =>
        new()
        {
            Name = agent.State.DeviceName,
            Serial = agent.State.Serial,
            Ip = $"{agent.Host}:{agent.Port}",
            AgentHost = agent.Host,
            AgentStatusPort = agent.Port,
            AgentDeviceId = agent.State.DeviceId,
            Status = "Connected",
            StreamState = agent.State.StreamState
        };

    private static Device CreateSyntheticDevice(int index) =>
        new()
        {
            Name = $"Quest-Synthetic-{index + 1:D2}",
            Ip = $"127.0.0.{index + 1}:18080",
            AgentHost = $"127.0.0.{index + 1}",
            AgentStatusPort = 18080,
            AgentDeviceId =
                Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(
                            $"synthetic:{index}")))[..16],
            Status = "Connected"
        };

    private static AgentStatusResult SuccessResult(
        QuestAgentInfo status) =>
        new()
        {
            Status = status,
            FailureKind = AgentStatusFailureKind.None,
            Stage = AgentStatusRequestStage.Completed,
            ElapsedMilliseconds = 1,
            StartedAtUtc = DateTimeOffset.UtcNow.AddMilliseconds(-1),
            CompletedAtUtc = DateTimeOffset.UtcNow
        };

    private static AgentStatusResult FailureResult(
        AgentStatusFailureKind failure) =>
        new()
        {
            FailureKind = failure,
            Stage = AgentStatusRequestStage.Connecting,
            ElapsedMilliseconds = 2,
            StartedAtUtc = DateTimeOffset.UtcNow.AddMilliseconds(-2),
            CompletedAtUtc = DateTimeOffset.UtcNow
        };

    private static void ApplyRepeatedFailure(
        Device device,
        AgentStatusFailureKind failure)
    {
        for (int index = 0; index < 3; index++)
        {
            device.ApplyConnectionDiagnostic(
                ConnectionDiagnosticPolicy.Evaluate(
                    new DeviceDiagnosticInput
                    {
                        Device = device,
                        Result = FailureResult(failure),
                        ManagerNetworkAvailable = true,
                        PreviousFailureCount =
                            device.ConnectionDiagnostic.Snapshot
                                .ConsecutiveFailures
                    }));
        }
    }

    private static void RequireCode(
        ConnectionDiagnosticSnapshot diagnostic,
        string expected)
    {
        Require(
            diagnostic.Code == expected,
            $"code={diagnostic.Code}, expected={expected}");
    }

    private static QuestEndpoint SyntheticEndpoint(
        int index,
        string? name = null) =>
        new()
        {
            Name = name ?? $"synthetic-{index + 1:D2}",
            Host = "127.0.0.1",
            Port = 19000 + index,
            DeviceId = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(
                        $"fleet:{index}")))[..16]
        };

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed >= timeout)
            {
                throw new TimeoutException(
                    "조건을 만족할 때까지 대기하지 못했습니다.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class DeterministicFleetExecutor :
        IQuestFleetOperationExecutor
    {
        private readonly Func<
            QuestEndpoint,
            string,
            CancellationToken,
            Task> _stage;
        private int _activeOperations;
        private int _maximumActiveOperations;
        private int _wakeStartedCount;

        public DeterministicFleetExecutor(
            Func<
                QuestEndpoint,
                string,
                CancellationToken,
                Task> stage)
        {
            _stage = stage;
        }

        public int WakeStartedCount =>
            Volatile.Read(ref _wakeStartedCount);

        public int MaximumActiveOperations =>
            Volatile.Read(ref _maximumActiveOperations);

        public async Task<AgentOperationInfo>
            WakeScreenAndWaitAsync(
                QuestEndpoint device,
                CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _wakeStartedCount);
            await RunStageAsync(
                device,
                "wake",
                cancellationToken);
            return Completed("wake");
        }

        public Task<bool> WakeScreenAsync(
            QuestEndpoint device,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public async Task<AgentOperationInfo>
            LaunchAppAndWaitAsync(
                QuestEndpoint device,
                string packageName,
                string activityName,
                object? extras,
                bool forceRestart,
                CancellationToken cancellationToken)
        {
            await RunStageAsync(
                device,
                "launch",
                cancellationToken);
            return Completed("launch");
        }

        public async Task<AgentOperationInfo>
            StartCaptureUiAndWaitAsync(
                QuestEndpoint device,
                CancellationToken cancellationToken)
        {
            await RunStageAsync(
                device,
                "capture",
                cancellationToken);
            return Completed("capture");
        }

        public async Task<bool> StopAllAsync(
            QuestEndpoint device,
            bool goHome,
            CancellationToken cancellationToken)
        {
            await RunStageAsync(
                device,
                "stopAll",
                cancellationToken);
            return true;
        }

        private async Task RunStageAsync(
            QuestEndpoint device,
            string stage,
            CancellationToken cancellationToken)
        {
            int active =
                Interlocked.Increment(
                    ref _activeOperations);
            int maximum;
            do
            {
                maximum =
                    Volatile.Read(
                        ref _maximumActiveOperations);
                if (active <= maximum)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(
                       ref _maximumActiveOperations,
                       active,
                       maximum) != maximum);

            try
            {
                await _stage(
                    device,
                    stage,
                    cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(
                    ref _activeOperations);
            }
        }

        private static AgentOperationInfo Completed(
            string type) =>
            new()
            {
                Exists = true,
                Accepted = true,
                Completed = true,
                Type = type,
                State = "COMPLETED"
            };
    }

    private static async Task<AgentSimulatorFleet> StartFleetAsync(
        int count,
        bool useSameIp = true,
        string? manifest = null)
    {
        int basePort = FindConsecutivePortRange(count);
        return await AgentSimulatorFleet.StartAsync(
            new SimulatorOptions
            {
                Count = count,
                BasePort = basePort,
                SameIp = useSameIp,
                Seed = 303,
                ManifestPath = manifest ?? string.Empty
            });
    }

    private static AgentIdentitySnapshot Snapshot(
        SimulatedAgent agent,
        string key) =>
        new()
        {
            Key = key,
            DeviceId = agent.State.DeviceId,
            Serial = agent.State.Serial,
            Host = agent.Host
        };

    private static async Task Scenario(
        string name,
        Func<Task> run)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await run();
            stopwatch.Stop();
            Console.WriteLine($"PASS {name}");
            _report.Scenarios.Add(
                new ScenarioResult
                {
                    Name = name,
                    Status = "PASS",
                    ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds
                });
        }
        catch (Exception ex)
        {
            _failures++;
            stopwatch.Stop();
            Console.Error.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
            _report.Scenarios.Add(
                new ScenarioResult
                {
                    Name = name,
                    Status = "FAIL",
                    Detail = $"{ex.GetType().Name}: {ex.Message}",
                    ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds
                });
        }
    }

    private static int FindConsecutivePortRange(int count)
    {
        const int begin = 22000;
        for (int basePort = begin; basePort < 50000; basePort += 128)
        {
            bool available = true;
            for (int offset = 0; offset < count; offset++)
            {
                try
                {
                    using var listener =
                        new TcpListener(IPAddress.Loopback, basePort + offset);
                    listener.Start();
                }
                catch (SocketException)
                {
                    available = false;
                    break;
                }
            }
            if (available)
                return basePort;
        }
        throw new IOException("테스트 포트 범위를 확보하지 못했습니다.");
    }

    private static void Require(
        bool condition,
        string? message,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))]
        string? expression = null)
    {
        if (!condition)
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(message)
                    ? $"검증 조건 불일치 ({expression})"
                    : message);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo?[] starts =
        [
            new DirectoryInfo(Directory.GetCurrentDirectory()),
            new DirectoryInfo(AppContext.BaseDirectory)
        ];
        foreach (DirectoryInfo? start in starts)
        {
            DirectoryInfo? directory = start;
            while (directory != null)
            {
                if (File.Exists(
                        Path.Combine(
                            directory.FullName,
                            "MultiQuest-Management.sln")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }
        }
        return Directory.GetCurrentDirectory();
    }

    private static string ReadGitSha(string repository)
    {
        if (!Directory.Exists(repository))
            return string.Empty;
        var start = new ProcessStartInfo("git")
        {
            Arguments = $"-C \"{repository}\" rev-parse HEAD",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        try
        {
            using Process? process = Process.Start(start);
            if (process == null)
                return string.Empty;
            string sha = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(2_000);
            return sha;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static EnvironmentSnapshot ReadEnvironment()
    {
        return new EnvironmentSnapshot
        {
            DotNetSdk = Environment.Version.ToString(),
            JavaHome = Environment.GetEnvironmentVariable("JAVA_HOME") ?? string.Empty,
            AndroidHome =
                Environment.GetEnvironmentVariable("ANDROID_HOME") ??
                Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") ??
                string.Empty,
            FfmpegAvailable =
                MediaToolResolver.TryResolve(
                    "ffmpeg",
                    out _,
                    FindRepositoryRoot())
        };
    }

    private static string? ResolveCommand(string command)
    {
        string executable = OperatingSystem.IsWindows()
            ? command + ".exe"
            : command;
        foreach (string directory in
                 (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                 .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string path = Path.Combine(directory.Trim('"'), executable);
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    private static Process StartProcess(
        string executable,
        IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ??
                Directory.GetCurrentDirectory()
        };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);
        Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException(
                $"프로세스를 시작하지 못했습니다: {executable}");
        return process;
    }

    private static async Task StopOwnedProcessAsync(Process? process)
    {
        if (process == null)
            return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static void RecordProcessMetrics(
        Process manager,
        Process simulator)
    {
        _report.Metrics.ManagerCpuPercent = SampleCpuPercent(manager);
        _report.Metrics.ManagerWorkingSetMb =
            manager.WorkingSet64 / (1024d * 1024d);
        _report.Metrics.SimulatorCpuPercent =
            SampleCpuPercent(simulator);
        _report.Metrics.SimulatorWorkingSetMb =
            simulator.WorkingSet64 / (1024d * 1024d);
    }

    private static string[] SnapshotFiles(string directory) =>
        Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            : Array.Empty<string>();

    private static async Task<Dictionary<string, string>>
        SnapshotChecksumsAsync(IEnumerable<string> paths)
    {
        var checksums = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths.Distinct(
                     StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
                continue;
            checksums[path] = Convert.ToHexString(
                SHA256.HashData(await File.ReadAllBytesAsync(path)));
        }
        return checksums;
    }

    private static bool SnapshotEqual(
        IReadOnlyDictionary<string, string> expected,
        IReadOnlyDictionary<string, string> actual)
    {
        return expected.Count == actual.Count &&
            expected.All(pair =>
                actual.TryGetValue(pair.Key, out string? hash) &&
                string.Equals(
                    hash,
                    pair.Value,
                    StringComparison.Ordinal));
    }

    private static double SampleCpuPercent(Process process)
    {
        process.Refresh();
        double seconds = Math.Max(
            0.001,
            (DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalSeconds);
        return process.TotalProcessorTime.TotalSeconds /
            (Environment.ProcessorCount * seconds) * 100;
    }

    private static string? Option(string[] args, string name)
    {
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
                return args[index + 1];
        }
        return null;
    }

    private static int IntOption(string[] args, string name, int fallback) =>
        int.TryParse(Option(args, name), out int value) ? value : fallback;
}
