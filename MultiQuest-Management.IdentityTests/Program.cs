using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Collections.Concurrent;
using MultiQuest_Management;
using MultiQuest.EmulatorTools;

internal static class Program
{
    private static int _realTcpListenerCreations;

    private static readonly List<(string Name, Func<Task> Run)> Tests =
    [
        ("MQ04C 단원 ACK 검증", LessonEvidence),
        ("MQ05A 최근 절전 근거와 단절 구분", RecentIdleEvidence),
        ("MQ04B 접수·전달·활성 구분", FleetResultEvidence),
        ("MQ04B 미전송 재시도 제한", FleetRetryEligibility),
        ("MQ04B 지연 응답 격리", FleetForeignResult),
        ("MQ04 앱 명령 미확인과 후보 전환", AppDispatchOutcomes),
        ("MQ04 실행 결과 상관관계", AppOperationCorrelation),
        ("MQ03F 백그라운드 START 사용자 조작 안내", BackgroundStartRequiresUserAction),
        ("MQ03F RTSP client0 복귀 정책", MissingRtspClientRecoveryPolicy),
        ("MQ06C 삭제 뒤 지연 검색과 같은 IP 격리", RemovedReceiverRejectsDelayedSearch),
        ("MQ06C 동일 ID의 서로 다른 포트 충돌 보존", DiscoveryRetainsConflictingPorts),
        ("MQ06C RTP 설정 전용 패킷 차단", CapturePayload),
        ("MQ06C 원본 및 포워딩 RTSP 세션 대조", CaptureSessionUrl),
        ("MQ06C 후속 세대 및 타 기기 프레임 차단", CaptureFrameIdentity),
        ("MQ06C 수신 정지 중 자동 검색·충돌·STOP 보호", PausedReceiverRequiresValidatedSearch),
        ("MQ06C 이전 타일 이벤트와 최신 영상 보호", LatePlayerEventsAndRecentVideo),
        ("MQ06C 짧은 복귀와 endpoint 전환 재시작 예산", RestartWindowSurvivesBriefRecovery),
        ("MQ06C 삭제한 기기 epoch 약한 참조", RemovedDeviceEpochLifetime),
        ("기존 정상 DeviceId 유효성", ExistingDeviceIdIsValid),
        ("null 공백 unknown ID 거절", InvalidDeviceIdsAreRejected),
        ("unknown 공통 ID 등록 방지", LegacyUnknownIdIsRejected),
        ("신뢰 불가 Serial 배제", UntrustedSerialIsRejected),
        ("동일 기기 IP 변경", SameIdFollowsIpChange),
        ("서로 다른 DeviceId IP 교환", DifferentIdsExchangeIps),
        ("같은 IP 다른 유효 ID 미병합", SameIpDoesNotMergeDifferentIds),
        ("임시 ID 대기에서 유효 ID 승격", TemporaryIdentityPromotesToValidId),
        ("동일 DeviceId 충돌 감지", DuplicateDeviceIdIsCollision),
        ("이전 IP 응답 늦은 도착", LateResponseDoesNotMergeByIp),
        ("첫 등록과 연속 변경 이력", FirstAndSequentialNameChanges),
        ("반복 동일 값 무이력", RepeatedNameHasNoHistory),
        ("빈 기본값이 마지막 정상 ID 미삭제", InvalidNamePreservesLastGood),
        ("자동 복원 변경 이력", AutoRestoreCreatesHistory),
        ("명시적 초기화 보존", ExplicitClearPreventsRestore),
        ("과거 ID 수동 복원 이력", ManualHistoryRestoreCreatesHistory),
        ("Agent revision 오래된 응답 차단", StaleRevisionDoesNotOverwrite),
        ("revision 없는 구버전 덮어쓰기 차단", UnrevisionedLegacyDoesNotOverwrite),
        ("legacy cache 마이그레이션", LegacyCacheMigrates),
        ("손상 JSON 백업 복구", CorruptMainFileRestoresBackup),
        ("동시 저장 및 16대 교환", ConcurrentSavesAndSixteenDevices),
        ("내보내기 가져오기 이력 유지", ExportImportPreservesHistory),
        ("잘못된 파일과 중복 ID 충돌", InvalidImportIsSafe),
        ("프로그램 재시작 후 이력 유지", RestartPreservesRegistry),
        ("게이트웨이 없는 내부망 주소 후보", GatewaylessAdapterIsIncluded),
        ("가상 및 비활성 어댑터 배제", VirtualAndDownAdaptersAreExcluded),
        ("중복 어댑터 주소 탐색 병합", DuplicateAdapterCandidatesAreMerged),
        ("검색 실패 백오프와 네트워크 초기화", DiscoveryBackoffAndReset),
        ("등록 발견 중복 요청 병합", RegisteredDiscoveryMergesDuplicateTargets),
        ("Agent 응답 본문 정지 시 검색 종료", DiscoveryTimesOutOnStalledBody),
        ("16대 등록 발견 동시성 제한", SixteenRegisteredAgentsStayBounded)
        ,
        ("동일 IP DeviceViewModel 참조 독립성", SameIpDeviceViewModelsRemainDistinct),
        ("영상 준비 복합 증거 정책", VideoReadinessEvidencePolicy),
        ("부분 검색 결과에서 정상 타일 유지", PartialSearchPreservesMissingTiles),
        ("잘못된 RTSP 주소 기존 송출 보호", InvalidRtspEndpointIsRejected),
        ("등록 폴링만 관리자 연결 증거", RegisteredDiscoveryMarksManagerEvidence),
        ("IP 재사용 RTSP 복구 대상 격리", RtspRecoveryTargetIsSessionBound),
        ("지연 RTSP 시작 STOP epoch 차단", StaggeredRtspStartStopFence),
        ("전체 STOP 전 16대 recovery fence", FleetStopFencesAllDevicesBeforeSendGate),
        ("STOP 전 지연 RUNNING 결과 차단", PreStopDelayedRunningResultIsRejected),
        ("STOP 전 URL 변경 지연 결과 차단", StaleUrlChangeResultIsRejected),
        ("지연 시작이 새 recovery epoch 발급 금지", StaggeredStartDoesNotMintEpoch),
        ("오래된 discovery sequence 적용 차단", StaleDiscoverySequenceIsRejected),
        ("전원 관측 validity 정책", PowerObservationValidityPolicy),
        ("배터리 추세 안내 정책", BatteryObservationPolicy),
        ("오래된 복구 뒤 최신 URL만 실행", OldRecoveryThenLatestUrlWins),
        ("지연 Force STOP으로 대기 복구 무효화", DelayedForceStopInvalidatesPending),
        ("700ms Force STOP 중 활성 복구 무효화", StopDuringForceDelayInvalidatesActiveRecovery),
        ("쿨다운 중 down marker 보존", RecoveryDownMarkerSurvivesCooldown),
        ("배터리 상태 성공 신선도 우선순위", BatteryFreshnessAndPriority),
        ("invalid 배터리 sample 원자 보존", InvalidBatterySampleIsAtomic),
        ("최신 실패 sequence가 이전 성공 차단", FailedStatusSequenceBlocksOlderSuccess),
        ("복구 A B C 중 C만 대기 실행", RecoveryPendingIsLatestWins)
        ,
        ("RTSP 관측 다중 신호와 hysteresis", RtspQualityObservationHysteresis),
        ("RTSP 관측 validity age reason", RtspQualityObservationFreshness),
        ("RTSP 생산 타이머 feed 정책", RtspQualityProductionFeedPolicyMapping),
        ("캡처 명령 intent session revision 연결", CaptureIntentContractAttachesCurrentRevision),
        ("기존 캡처 명령 intent revision 덮어쓰기 방지", CaptureIntentContractPreservesAttachedRevision),
        ("캡처 명령 context 최초 상태 고정", CaptureIntentCommandContextPreservesInitialRevision),
        ("오래된 상태 캡처 명령 context 미생성", CaptureIntentCommandContextRequiresFreshStatus),
        ("수동 재개 계약 지원 여부 판정", CaptureIntentContractRequiresGuardForManualResume),
        ("구버전 상태 캡처 intent 필드 생략", CaptureIntentContractAllowsLegacyStatus),
        ("다른 명령 capture intent 필드 미주입", CaptureIntentContractIgnoresOtherCommands),
        ("잘못된 capture intent revision 거절", CaptureIntentContractRejectsInvalidRevision),
        ("손상 캡처 명령 본문 안전 유지", CaptureIntentContractPreservesInvalidBody)
        ,
        ("상시 수신 품질 저하 및 복구 제한 방지", ContinuousReceiveSurvivesDegradation),
        ("상시 수신 STOP 및 상태 증거 보호", ContinuousReceivePreservesGuards),
        ("신규 영상과 정지 화면 재전송 구분", SourceFrameEvidence),
        ("격리 시험 기기와 포트 중복 차단", IsolationTargets),
        ("수신 격리 중 앱 실행 차단과 명시적 STOP 허용", IsolationCommands),
        ("LAN 품질 transient 관측 유지", LanQualityTransientDoesNotSuspend),
        ("LAN 지속 저하 수신 제한", LanQualitySustainedSuspendsReceive),
        ("PC 전체 품질 저하 일괄 제한 방지", LanQualityPcWidePressureDoesNotSuspend),
        ("LAN 제한 최소 시간 후 probe", LanQualityLimitedProbeIsDeferred),
        ("품질 관측 만료 시 최신 Agent 상태로 probe", LanQualityExpiredObservationUsesFreshAgentStatus),
        ("오래된 Agent 상태 probe 유예", LanQualityStaleStatusDefersProbe),
        ("probe 시작 실패 제한 상태 복귀", LanQualityProbeStartFailureReturnsToLimited),
        ("probe 대상 변경 및 STOP 차단", LanQualityProbeRejectsChangedTargetAndStop),
        ("LAN probe 영상 확인 후 정상 복귀", LanQualityProbeResumesOnVideo),
        ("LAN probe 실패 백오프", LanQualityProbeFailureBacksOff),
        ("LAN 제한 수동 STOP 해제", LanQualityManualStopCancelsControl),
        ("RUNNING 경합 수동 STOP 증거 우선", LanQualityManualStopEvidenceWinsDuringRunning),
        ("LAN 기기별 제어 상태 격리", LanQualityTrackerIsDeviceBound),
        ("등록 재확인 후보 최소화", RegisteredRetrySelectionIsMinimal),
        ("등록 재확인 지연 연결 복구", RegisteredRetryRecoversSlowConnection),
        ("등록 재확인 IP 재사용 격리", RegisteredRetryRejectsIpReuse),
        ("전체 timeout 후 정상 재확인 결과 보존", RegisteredRetryPreservesCompletedResults),
        ("전체 timeout 후 복수 결과 보존", RegisteredRetryPreservesMultipleResults),
        ("성공 후 사용자 취소 결과 차단", RegisteredRetryUserCancellationWinsAfterSuccess),
        ("전체 timeout과 사용자 취소 경합", RegisteredRetryUserCancellationWinsRace),
        ("deadline 이후 늦은 결과 차단", RegisteredRetryRejectsLateResult),
        ("모의 mDNS 실패와 취소 격리", MockMdnsFailureAndCancellation),
        ("등록 재확인 취소와 시간 제한", RegisteredRetryCancellationAndDeadline),
        ("등록 수동 재확인 관리자 헤더 미전송", ManualRegisteredRetryHasNoManagerEvidence),
        ("수동 검색 16대 응답 지연", ManualDiscoveryWithSlowTargets),
        ("기본 시험 검색 네트워크 격리", DefaultDiscoveryNetworkIsolation)
        ,
        ("HF31M 수업 세션 wake 예산과 tombstone", ClassroomSession31MWakeBudget)
    ];

    private static readonly List<(string Name, Func<Task> Run)>
        NetworkIntegrationTests =
    [
        ("실통신 등록 발견 중복 요청 병합", RealRegisteredDiscoveryMergesDuplicateTargets),
        ("실통신 관리자 헤더 구분", RealManagerEvidenceHeaderPolicy),
        ("실통신 수동 검색 지연", RealManualDiscoveryWithSlowTargets),
        ("실통신 Agent 본문 정지", RealDiscoveryTimesOutOnStalledBody),
        ("실통신 16대 동시성 제한", RealSixteenRegisteredAgentsStayBounded)
    ];

    private static async Task<int> Main(string[] args)
    {
        if (args.Contains("--mdns-integration", StringComparer.OrdinalIgnoreCase))
        {
            return await RunTestsAsync(
                new[]
                {
                    (
                        "실통신 mDNS resolver",
                        (Func<Task>)RealMdnsIntegrationProbeAsync
                    )
                });
        }

        IReadOnlyList<(string Name, Func<Task> Run)> selected =
            args.Contains(
                "--network-integration",
                StringComparer.OrdinalIgnoreCase)
                ? NetworkIntegrationTests
                : Tests;
        if (ReferenceEquals(selected, Tests))
        {
            MockDiscoveryBackend.ResetMetrics();
            Interlocked.Exchange(
                ref _realTcpListenerCreations,
                0);
        }
        return await RunTestsAsync(selected);
    }

    private static Task ClassroomSession31MWakeBudget()
    {
        foreach (int size in new[] { 1, 10, 20, 30 })
        {
            string[] keys = Enumerable.Range(1, size)
                .Select(index => "slot-" + index)
                .ToArray();
            var session = new ClassroomSession31M(keys, 0);
            Require(
                session.TargetCount == size &&
                    session.ReadyCount == 0 &&
                    session.Phase ==
                        ClassroomSessionPhase31M.Preparing,
                $"HF31M targets {size}");
            foreach (string key in keys)
            {
                session.Observe(
                    key,
                    0,
                    validIdentity: true,
                    endpointAvailable: true,
                    commandGuardSupported: true,
                    ready: false,
                    manualStop: false,
                    offline: false,
                    hot: false);
                Require(
                    session.TryReserveWake(
                        key,
                        0,
                        canWake: true,
                        out ClassroomSessionWakeToken31M first),
                    $"HF31M first wake {size}/{key}");
                Require(
                    !session.TryReserveWake(
                        key,
                        0,
                        canWake: true,
                        out _),
                    $"HF31M duplicate wake {size}/{key}");
                Require(
                    session.RecordWakeResponse(
                        first,
                        accepted: true,
                        "accepted"),
                    $"HF31M accepted wake {size}/{key}");
                Require(
                    !session.TryReserveWake(
                        key,
                        9_999,
                        canWake: true,
                        out _),
                    $"HF31M retry too soon {size}/{key}");
                Require(
                    session.TryReserveWake(
                        key,
                        10_000,
                        canWake: true,
                        out ClassroomSessionWakeToken31M second),
                    $"HF31M retry {size}/{key}");
                Require(
                    session.RecordWakeResponse(
                        second,
                        accepted: false,
                        "timeout"),
                    $"HF31M retry response {size}/{key}");
                Require(
                    !session.TryReserveWake(
                        key,
                        20_000,
                        canWake: true,
                        out _),
                    $"HF31M third wake {size}/{key}");
                session.Observe(
                    key,
                    20_001,
                    validIdentity: true,
                    endpointAvailable: true,
                    commandGuardSupported: true,
                    ready: true,
                    manualStop: false,
                    offline: false,
                    hot: false);
            }
            session.Renew(30_000);
            Require(
                session.ReadyCount == size &&
                    session.Phase == ClassroomSessionPhase31M.Active,
                $"HF31M ready phase {size}");
            session.Observe(
                keys[0],
                30_001,
                validIdentity: true,
                endpointAvailable: true,
                commandGuardSupported: true,
                ready: false,
                manualStop: true,
                offline: false,
                hot: false);
            Require(
                !session.TryReserveWake(
                    keys[0],
                    30_001,
                    canWake: true,
                    out _),
                $"HF31M manual stop {size}");
            session.End("teacher_end", 30_002);
            Require(
                !session.RecordWakeResponse(
                    new(
                        session.SessionId,
                        session.Sequence - 1,
                        keys[0],
                        1,
                        0),
                    accepted: true,
                    "late"),
                $"HF31M tombstone {size}");
        }
        return Task.CompletedTask;
    }

    private static async Task<int> RunTestsAsync(
        IReadOnlyList<(string Name, Func<Task> Run)> tests)
    {
        int failures = 0;
        foreach ((string name, Func<Task> run) in tests)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine(
                    $"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine(
            $"RESULT total={tests.Count} " +
            $"passed={tests.Count - failures} failed={failures}");
        return failures == 0 ? 0 : 1;
    }

    private static Task LessonEvidence()
    {
        AgentOperationInfo operation =
            FleetOperation();
        operation.Type =
            "appCommand";
        operation.Reason =
            "select";
        operation.State =
            "FAILED";
        operation.Failed = true;
        operation.Retryable = true;
        operation.Message =
            "COMMAND_ACK_rejected";

        string requestId =
            "lesson-request";
        void Ack(
            string status,
            bool retry = false,
            string request =
                "lesson-request",
            string command =
                "select",
            string package =
                "lesson")
        {
            operation.Details =
                JsonSerializer.SerializeToElement(
                    new
                    {
                        packageName =
                            package,
                        command,
                        requestId =
                            request,
                        ackStatus =
                            status,
                        receiptVersion =
                            "1",
                        manualLessonRetry =
                            retry
                    });
        }

        FleetLaunchState Read() =>
            FleetLaunchPolicy.ReadLesson(
                operation,
                operation.OperationId,
                "lesson",
                requestId,
                "select");

        Ack(
            "rejected",
            true);
        Require(
            Read() ==
                FleetLaunchState.Unsent,
            "명시적 rejected 수동 재전송 누락");

        operation.Retryable = false;
        Require(
            Read() ==
                FleetLaunchState.Rejected,
            "이미 사용한 거절 retry");

        operation.Retryable = true;
        Ack("error", true);
        Require(
            Read() ==
                FleetLaunchState.Unconfirmed,
            "error 상태 재전송 허용");

        operation.Failed = false;
        operation.Completed = true;
        operation.State =
            "COMPLETED";
        Ack("stored");
        Require(
            Read() ==
                FleetLaunchState.Dispatched,
            "stored가 적용으로 승격됨");

        Ack(
            "applied",
            request:
                "foreign");
        Require(
            Read() ==
                FleetLaunchState.Unconfirmed,
            "다른 request 적용 응답");

        Ack("applied");
        Require(
            Read() ==
                FleetLaunchState.Active,
            "같은 요청 applied 승격 실패");

        operation.Details =
            default;
        Require(
            Read() ==
                FleetLaunchState.Unconfirmed,
            "details 없는 구버전 완료를 적용으로 오판");
        return Task.CompletedTask;
    }

    private static Task RecentIdleEvidence()
    {
        const string deviceId =
            "7D44C00FADA338DB";
        var status =
            new QuestAgentInfo
            {
                DeviceId = deviceId,
                Interactive = false,
                DeviceIdle = true,
                PowerSampleValid = true,
                PowerSampleAgeMs = 1_000
            };

        bool Read(
            int elapsedSeconds,
            bool historical = false) =>
            AgentHealthObservationPolicy
                .HasRecentIdleEvidence(
                    status,
                    deviceId,
                    TimeSpan.FromSeconds(
                        elapsedSeconds),
                    historical);

        Require(
            !Read(0),
            "reportedFields 없는 전원 표본 허용");
        status.ReportedFields.UnionWith(
            [
                "interactive",
                "deviceIdle",
                "powerSampleAgeMs",
                "powerSampleValid"
            ]);
        Require(
            Read(29) &&
            !Read(30) &&
            Read(59, true) &&
            !Read(60, true),
            "30초 현재/60초 직전 경계");
        Require(
            !Read(-1),
            "음수 Manager 경과 허용");

        status.DeviceId =
            "DD98F3F231EFC686";
        Require(
            !Read(1),
            "다른 DeviceId 전원 표본 허용");
        status.DeviceId = deviceId;
        status.Interactive = true;
        status.DeviceIdle = false;
        Require(
            !Read(1),
            "awake 표본을 절전으로 표시");
        status.Interactive = false;
        status.PowerSampleValid = false;
        Require(
            !Read(1),
            "invalid 표본을 절전으로 표시");

        status.PowerSampleValid =
            true;
        var device =
            new Device
            {
                AgentDeviceId =
                    deviceId,
                AgentHost =
                    "127.0.0.1",
                AgentStatusPort =
                    19001,
                Status =
                    "Connected"
            };
        device.ObservePowerPoll(
            status);
        Require(
            device.HasIdleHint &&
            device.ConnectionStatusText ==
                "연결됨 · 절전 추정",
            "연결 성공 절전 추정 표시 누락");
        device.ObservePowerPoll(
            null);
        device.Status =
            "Failed";
        Require(
            device.ConnectionStatusText ==
                "연결 끊김 · 직전 절전 추정" &&
            device.PowerGuidance
                .Contains(
                    "마지막 응답은 절전 추정입니다.",
                    StringComparison.Ordinal),
            "단절 직전 절전 안내 누락");
        status.Interactive =
            true;
        status.DeviceIdle =
            false;
        device.Status =
            "Connected";
        device.ObservePowerPoll(
            status);
        Require(
            !device.HasIdleHint &&
            device.ConnectionStatusText ==
                null,
            "최신 awake 응답이 이전 절전 추정을 유지");
        device.ObservePowerPoll(
            null);
        device.Status =
            "Failed";
        Require(
            device.ConnectionStatusText ==
                "연결 끊김 · 전원 확인",
            "최신 awake 뒤 단절에서 이전 절전 추정 누수");
        device.AgentHost =
            "127.0.0.2";
        Require(
            device.ConnectionStatusText ==
                "연결 끊김 · 전원 확인",
            "IP 변경 뒤 이전 기기 전원 추정 누수");
        return Task.CompletedTask;
    }

    private static AgentOperationInfo FleetOperation() =>
        new()
        {
            OperationId =
                Guid.NewGuid().ToString("D"),
            Type = "launch",
            Target = "lesson",
            Accepted = true,
            Exists = true,
            State = "FAILED",
            Failed = true,
            Retryable = true,
            Message = "launch_not_sent"
        };

    private static Task FleetResultEvidence()
    {
        AgentOperationInfo operation =
            FleetOperation();

        FleetLaunchState Read(
            bool supported) =>
            FleetLaunchPolicy.Read(
                operation,
                operation.OperationId,
                "lesson",
                supported);

        operation.Failed = false;
        operation.State =
            "DISPATCHED";
        Require(
            Read(true) ==
                FleetLaunchState.Pending,
            "접수는 활성 응답이 아닙니다.");

        operation.Completed = true;
        operation.State =
            "COMPLETED";
        operation.Message =
            "APP_STATE_active";
        Require(
            Read(true) ==
                FleetLaunchState.Active,
            "활성 응답 누락");
        Require(
            Read(false) ==
                FleetLaunchState.Dispatched,
            "구버전 완료 오판");

        operation.Details =
            JsonSerializer.SerializeToElement(
                new
                {
                    verification =
                        "DISPATCH_ONLY"
                });
        Require(
            Read(true) ==
                FleetLaunchState.Dispatched,
            "전달과 활성 구분");
        return Task.CompletedTask;
    }

    private static Task FleetRetryEligibility()
    {
        AgentOperationInfo operation =
            FleetOperation();

        FleetLaunchState Read() =>
            FleetLaunchPolicy.Read(
                operation,
                operation.OperationId,
                "lesson",
                true);

        TimeSpan recent =
            TimeSpan.FromSeconds(59);
        Require(
            FleetLaunchPolicy.CanRetry(
                Read(),
                true,
                false,
                recent),
            "미전송 재시도 누락");
        Require(
            !FleetLaunchPolicy.CanRetry(
                Read(),
                true,
                true,
                recent),
            "중복 클릭");
        Require(
            !FleetLaunchPolicy.CanRetry(
                Read(),
                false,
                false,
                recent),
            "새 명령 이후 재시도");
        Require(
            !FleetLaunchPolicy.CanRetry(
                Read(),
                true,
                false,
                TimeSpan.FromMinutes(1)),
            "만료");

        foreach (
            FleetLaunchState state in
                Enum.GetValues<
                    FleetLaunchState>())
        {
            Require(
                FleetLaunchPolicy.CanRetry(
                    state,
                    true,
                    false,
                    recent) ==
                    (state ==
                        FleetLaunchState
                            .Unsent),
                state.ToString());
        }

        operation.Retryable = false;
        Require(
            Read() !=
                FleetLaunchState.Unsent,
            "재시도 불가");
        operation.Retryable = true;
        foreach (
            string code in
                new[]
                {
                    "app_active_ack_timeout",
                    "activity_launch_dispatch_failed",
                    ""
                })
        {
            operation.Message = code;
            Require(
                Read() ==
                    FleetLaunchState
                        .Unconfirmed,
                "불명확한 실패 재시도 금지");
        }

        var lookupFailure =
            new AgentOperationInfo
            {
                Exists = true,
                OperationId =
                    operation.OperationId,
                State = "TIMEOUT",
                Failed = true,
                Retryable = true,
                Message =
                    "Operation status request timed out"
            };
        Require(
            FleetLaunchPolicy.Read(
                lookupFailure,
                operation.OperationId,
                "lesson",
                true) ==
                FleetLaunchState.Pending,
            "일시 조회 실패를 기기 변경으로 판정했습니다.");
        lookupFailure.Retryable = false;
        Require(
            FleetLaunchPolicy.Read(
                lookupFailure,
                operation.OperationId,
                "lesson",
                true) ==
                FleetLaunchState.Unconfirmed,
            "복구 불가 조회 실패 판정");

        string failedId =
            operation.OperationId;
        var retryReply =
            new AgentCommandReply
            {
                Ok = true,
                Accepted = true,
                OperationId =
                    Guid.NewGuid()
                        .ToString("D"),
                PackageName = null
            };
        Require(
            FleetLaunchPolicy
                .IsCompatibleRetryReply(
                    retryReply,
                    failedId,
                    "lesson"),
            "생략된 packageName을 retry 성공에서 거절했습니다.");
        retryReply.PackageName =
            "other";
        Require(
            !FleetLaunchPolicy
                .IsCompatibleRetryReply(
                    retryReply,
                    failedId,
                    "lesson"),
            "다른 package retry 응답 허용");

        return Task.CompletedTask;
    }

    private static Task FleetForeignResult()
    {
        AgentOperationInfo operation =
            FleetOperation();
        string id =
            operation.OperationId;
        Require(
            FleetLaunchPolicy.Read(
                operation,
                id,
                "other",
                true) ==
                FleetLaunchState.Superseded,
            "패키지");
        Require(
            FleetLaunchPolicy.Read(
                operation,
                Guid.NewGuid()
                    .ToString(),
                "lesson",
                true) ==
                FleetLaunchState.Superseded,
            "다른 작업");

        operation.Type = "stop";
        Require(
            FleetLaunchPolicy.Read(
                operation,
                id,
                "lesson",
                true) ==
                FleetLaunchState.Superseded,
            "종료");

        operation.Type = "launch";
        operation.Cancelled = true;
        Require(
            FleetLaunchPolicy.Read(
                operation,
                id,
                "lesson",
                true) ==
                FleetLaunchState.Superseded,
            "취소");

        operation.Exists = false;
        Require(
            FleetLaunchPolicy.Read(
                operation,
                id,
                "lesson",
                true) ==
                FleetLaunchState.Pending,
            "조회 오류");
        return Task.CompletedTask;
    }

    private static Task AppDispatchOutcomes()
    {
        foreach (string state in new[] { "DELIVERY_UNCERTAIN", "timeout", "TOTAL_TIMEOUT",
                     "network_error", "INVALID_RESPONSE", "CLIENT_EXCEPTION", "SUPERSEDED" })
            Require(AppDispatchPolicy.IsUnconfirmed(state), state);

        Require(!AppDispatchPolicy.IsUnconfirmed("package_not_installed"), "거절 판정");
        Require(AppDispatchPolicy.IsMissingPackage("package_not_installed"), "패키지 누락");
        foreach (string code in new[] { "404", "not_found", "device_identity_mismatch", "timeout" })
            Require(!AppDispatchPolicy.IsMissingPackage(code), code);

        var reply = new AgentCommandReply { Ok = true, Accepted = true, OperationId = "op" };
        Require(!AppDispatchPolicy.HasCompletedReceipt(reply), "접수만으로 완료 판정");
        reply.Completed = true;
        reply.StatusCode = HttpStatusCode.NoContent;
        Require(!AppDispatchPolicy.HasCompletedReceipt(reply), "빈 응답");
        reply.StatusCode = HttpStatusCode.OK;
        Require(AppDispatchPolicy.HasCompletedReceipt(reply), "완료 응답");
        return Task.CompletedTask;
    }

    private static Task AppOperationCorrelation()
    {
        var op = new AgentOperationInfo
        {
            Exists = true, Failed = true, State = "FAILED", Type = "launch",
            OperationId = "op1", Target = "lesson"
        };
        Require(AppDispatchPolicy.IsLaunchFailure(op, "op1", "lesson"), "현재 실행 실패");
        Require(!AppDispatchPolicy.IsLaunchFailure(op, "op2", "lesson"), "이전 작업");
        Require(!AppDispatchPolicy.IsLaunchFailure(op, "op1", "other"), "다른 대상");
        op.Type = "captureStart";
        Require(!AppDispatchPolicy.IsLaunchFailure(op, "op1", "lesson"), "다른 명령");
        op.Type = "launch";
        op.Exists = false;
        Require(!AppDispatchPolicy.IsLaunchFailure(op, "op1", "lesson"), "조회 실패");
        return Task.CompletedTask;
    }

    private static Task BackgroundStartRequiresUserAction()
    {
        var device = new Device
        {
            AgentDeviceId = "BACKGROUNDSTART1",
            AgentHost = "192.168.50.20",
            AgentStatusPort = 18080,
            StreamState = "ERROR"
        };
        var status = new QuestAgentInfo
        {
            DeviceId = device.AgentDeviceId,
            StreamState = "ERROR",
            CaptureServiceAlive = true,
            LastCaptureError =
                "background_activity_start_blocked",
            Interactive = true,
            DeviceIdle = false,
            PowerSampleValid = true,
            PowerSampleAgeMs = 0
        };
        ConnectionDiagnosticSnapshot diagnostic =
            ConnectionDiagnosticPolicy.Evaluate(
                new DeviceDiagnosticInput
                {
                    Device = device,
                    Result = new AgentStatusResult
                    {
                        Status = status,
                        FailureKind =
                            AgentStatusFailureKind.None,
                        ElapsedMilliseconds = 10
                    }
                });

        Require(
            diagnostic.Code == "MQ-STREAM-002",
            "Android 사용자 조작 필요 상태가 일반 자동 복구로 분류됐습니다.");
        Require(
            !diagnostic.AutomaticRecoveryAllowed &&
            !diagnostic.CanRequestReconnect,
            "백그라운드 차단 상태에서 자동 또는 Manager 재시도가 허용됐습니다.");
        Require(
            diagnostic.RecommendedAction.Contains(
                "Agent",
                StringComparison.Ordinal),
            "사용자 직접 Agent 오픈 안내가 없습니다.");
        return Task.CompletedTask;
    }

    private static Task RemovedReceiverRejectsDelayedSearch()
    {
        var a = new Device { Ip = "127.0.0.1", AgentDeviceId = "1111111111111111" };
        var b = new Device { Ip = a.Ip, AgentDeviceId = "2222222222222222" };
        var guard = new RtspReceiveGuard();
        guard.Block(b.AgentDeviceId, 12, removed: true);
        Require(guard.CanDiscover(a.AgentDeviceId, 12, false, false) &&
            !guard.IsBlocked(a.AgentDeviceId), "다른 DeviceId의 수신이 차단되었습니다.");
        Require(!guard.CanDiscover(b.AgentDeviceId, 12, true, false) &&
            !guard.CanDiscover(b.AgentDeviceId, 13, false, false) &&
            !guard.AcceptIdentity(b.AgentDeviceId, b.AgentDeviceId, 11, true),
            "삭제 전 요청 또는 자동 검색으로 삭제가 취소되었습니다.");
        Require(guard.CanDiscover(b.AgentDeviceId, 14, true, false) &&
            guard.AcceptIdentity(b.AgentDeviceId, b.AgentDeviceId, 14, true) &&
            !guard.IsBlocked(b.AgentDeviceId), "새 수동 검색으로 복귀하지 못했습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureSessionUrl()
    {
        const string source = "rtsp://10.0.2.16:8554/live/5";
        var forwarded = new Uri("rtsp://127.0.0.1:20001/live/5");
        Require(CaptureProbe.IsSession(new Uri(source), source, 5, 20001, false) &&
            CaptureProbe.IsSession(forwarded, source, 5, 20001, true) &&
            !CaptureProbe.IsSession(forwarded, source, 6, 20001, true) &&
            !CaptureProbe.IsSession(forwarded, source, 5, 20002, true) &&
            !CaptureProbe.IsSession(forwarded, source, 5, 20001, false),
            "원본 또는 포워딩 주소의 세션 격리 실패");
        return Task.CompletedTask;
    }

    private static Task CapturePayload()
    {
        byte[] packet = new byte[18];
        packet[0] = 128;
        packet[1] = 224;
        foreach (byte nal in new byte[] { 6, 7, 8, 9, 24, 28 })
        {
            packet[12] = nal;
            Require(!CaptureProbe.IsVideo(packet), "비영상 또는 불완전한 조각이 영상으로 판정됐습니다.");
        }
        packet[13] = 0x85;
        Require(CaptureProbe.IsVideo(packet), "FU-A IDR 시작이 거부됐습니다.");
        packet[13] = 0x87;
        Require(!CaptureProbe.IsVideo(packet), "분할 SPS가 통과했습니다.");
        packet[12] = 0x65;
        Require(CaptureProbe.IsVideo(packet) && !CaptureProbe.IsVideo(packet.AsSpan(0, 13)),
            "단일 IDR 크기 검증에 실패했습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureFrameIdentity()
    {
        const string id = "A000000000000001";
        QuestAgentInfo Sample(long? generation, long frames, string device = id) => new()
        {
            DeviceId = device, StreamGeneration = generation, EncodedFrameCount = frames,
            StreamState = "RUNNING", RtspUrl = "rtsp://127.0.0.1:8554/live/5"
        };
        var first = Sample(5, 1);
        Require(CaptureProbe.IsFrameAdvance(id, 5, first, Sample(5, 2)) &&
            !CaptureProbe.IsFrameAdvance(id, 5, first, Sample(6, 2)) &&
            !CaptureProbe.IsFrameAdvance(id, 5, first, Sample(null, 2)) &&
            !CaptureProbe.IsFrameAdvance(id, 5, first, Sample(5, 2, "B000000000000002")) &&
            !CaptureProbe.IsFrameAdvance(id, 5, first, Sample(5, 1)),
            "generation, DeviceId 또는 영상 프레임 증가 판정이 잘못됐습니다.");
        return Task.CompletedTask;
    }

    private static async Task DiscoveryRetainsConflictingPorts()
    {
        const string id = "A000000000000001";
        var targets = new[] { 19001, 19002 }.Select(port => new RegisteredAgentTarget
        {
            Host = "127.0.0.1",
            Port = port,
            DeviceId = id
        }).ToArray();
        var backend = new MockDiscoveryBackend((request, _) =>
            Task.FromResult(AgentResponse(id, request.RequestUri!.Port)));
        var found = await AgentMdnsDiscovery.DiscoverWithProgressAsync(
            0, 2500, null, null, CancellationToken.None, environment: backend.Environment(targets));
        Require(found.Count == 2 && found.All(agent => agent.DeviceId == id) &&
            found.Select(agent => agent.StatusPort).Order().SequenceEqual(new[] { 19001, 19002 }),
            "동일 IP에서 다른 포트의 응답이 병합되어 ID 충돌이 사라졌습니다.");
    }

    private static Task PausedReceiverRequiresValidatedSearch()
    {
        const string id = "ABCD12345678ABCD";
        var guard = new RtspReceiveGuard();
        guard.Block(id, 2, removed: false);
        Require(guard.CanDiscover(id, 3, false, false) &&
            !guard.AcceptIdentity(id, id, 3, false), "상태 갱신이 수신 정지를 해제했습니다.");
        Require(!guard.CanDiscover(id, 4, true, true) &&
            !guard.AcceptIdentity(id, "1111111111111111", 5, true) &&
            guard.IsBlocked(id), "충돌 또는 다른 기기 응답이 수신 정지를 해제했습니다.");
        Require(guard.AcceptIdentity(id, id.ToLowerInvariant(), 6, true) &&
            !AgentRtspRecoveryPolicy.IsStartAllowed("RUNNING", true, "127.0.0.1",
                "rtsp://127.0.0.1:8554/live/1", true, manualStop: true),
            "수신 재개와 사용자 STOP이 구분되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LatePlayerEventsAndRecentVideo()
    {
        var player = new object();
        Require(!AgentRtspRecoveryPolicy.IsCurrentPlayer(null, player, 1, 1) &&
            !AgentRtspRecoveryPolicy.IsCurrentPlayer(new object(), player, 1, 1) &&
            !AgentRtspRecoveryPolicy.IsCurrentPlayer(player, player, 2, 1) &&
            AgentRtspRecoveryPolicy.IsCurrentPlayer(player, player, 2, 2),
            "이전 타일 또는 이전 세대 이벤트가 허용되었습니다.");
        Require(AgentRtspRecoveryPolicy.HasRecentVideo(true, 2999) &&
            !AgentRtspRecoveryPolicy.HasRecentVideo(false, 1) &&
            !AgentRtspRecoveryPolicy.HasRecentVideo(true, 3000),
            "현재 영상 증거와 client0 복구 경계가 겹칩니다.");
        return Task.CompletedTask;
    }

    private static Task RestartWindowSurvivesBriefRecovery()
    {
        var window = new RtspRestartWindow();
        Require(window.TryReserve(0) && window.TryReserve(8_000) && window.TryReserve(16_000) &&
            !window.TryReserve(59_999) && window.TryReserve(60_000) &&
            !window.TryReserve(60_001) && window.TryReserve(68_000),
            "시간창 밖의 실행만 예산에서 제외해야 합니다.");
        return Task.CompletedTask;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference InvalidateRemovedDevice(RtspRecoveryEpochTracker tracker)
    {
        var device = new Device();
        long previous = tracker.Capture(device);
        tracker.Invalidate(device);
        Require(!tracker.IsCurrent(device, previous), "삭제 전 요청이 유효합니다.");
        return new WeakReference(device);
    }

    private static Task RemovedDeviceEpochLifetime()
    {
        var tracker = new RtspRecoveryEpochTracker();
        var removed = InvalidateRemovedDevice(tracker);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Require(!removed.IsAlive, "복구 epoch가 삭제된 기기를 계속 참조합니다.");
        GC.KeepAlive(tracker);
        return Task.CompletedTask;
    }

    private static Task MissingRtspClientRecoveryPolicy()
    {
        Require(
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    0,
                    statusCurrent: true,
                    manualStop: false,
                    receivingSuppressed: false,
                    playerAgeMilliseconds: 3_000,
                    videoEvidenceAgeMilliseconds: 3_000),
            "3초 이상 client0 상태가 복구 대상으로 인정되지 않았습니다.");

        bool[] blocked =
        [
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "STOPPED",
                    0,
                    true,
                    false,
                    false,
                    10_000,
                    10_000),
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    1,
                    true,
                    false,
                    false,
                    10_000,
                    10_000),
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    0,
                    false,
                    false,
                    false,
                    10_000,
                    10_000),
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    0,
                    true,
                    true,
                    false,
                    10_000,
                    10_000),
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    0,
                    true,
                    false,
                    true,
                    10_000,
                    10_000),
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    0,
                    true,
                    false,
                    false,
                    2_999,
                    10_000),
            AgentRtspRecoveryPolicy
                .ShouldReconnectMissingClient(
                    "RUNNING",
                    0,
                    true,
                    false,
                    false,
                    10_000,
                    2_999)
        ];
        Require(
            blocked.All(value => !value),
            "STOP, client1, stale/limited 또는 3초 미만 상태가 복구 대상으로 오인됐습니다.");
        Require(
            AgentRtspRecoveryPolicy
                .DidRtspEndpointBecomeReachable(
                    hadPreviousObservation: true,
                    previousReachable: false,
                    currentReachable: true),
            "장기 outage 뒤 RTSP 포트 복원이 감지되지 않았습니다.");
        Require(
            !AgentRtspRecoveryPolicy
                .DidRtspEndpointBecomeReachable(
                    hadPreviousObservation: false,
                    previousReachable: true,
                    currentReachable: false) &&
            !AgentRtspRecoveryPolicy
                .DidRtspEndpointBecomeReachable(
                    hadPreviousObservation: true,
                    previousReachable: true,
                    currentReachable: true),
            "포트가 계속 도달 가능하거나 아직 불가한 경우 복구 이벤트가 반복됐습니다.");

        var tracker =
            new RtspMirroringControlTracker();
        tracker.Evaluate(
            new RtspMirroringControlInput(
                "A",
                RtspQualityObservationState.DEGRADED,
                true,
                true,
                false,
                true,
                false,
                false,
                DateTimeOffset.UtcNow));
        Require(
            tracker.IsControlActive("A") &&
            tracker.IsReceivingSuppressed("A"),
            "장기 RTSP 품질 제한 상태가 수신 중지 대상으로 유지되지 않았습니다.");
        Require(
            tracker.TryStartReachabilityRecoveryProbe(
                "A",
                DateTimeOffset.UtcNow,
                "RtspEndpointReachable"),
            "RTSP 포트 복원 시 Limited 상태가 RecoveryProbe로 승격되지 않았습니다.");
        Require(
            tracker.TryGetState(
                "A",
                out RtspMirroringControlState
                    recoveryProbeState) &&
            tracker.IsControlActive("A") &&
            !tracker.IsReceivingSuppressed("A") &&
            recoveryProbeState.Phase ==
                RtspMirroringControlPhase
                    .RecoveryProbe,
            "RecoveryProbe가 수신 가능 상태임에도 제한 상태로 남아 있습니다.");
        Require(
            tracker.TryGetState(
                "A",
                out RtspMirroringControlState state) &&
            state.Phase ==
                RtspMirroringControlPhase
                    .RecoveryProbe,
            "복귀 정책 상태가 RecoveryProbe로 기록되지 않았습니다.");
        Require(
            !tracker.TryStartReachabilityRecoveryProbe(
                "A",
                DateTimeOffset.UtcNow,
                "duplicate"),
            "같은 RecoveryProbe가 중복 생성됐습니다.");
        return Task.CompletedTask;
    }

    private static Task ExistingDeviceIdIsValid()
    {
        Require(
            AgentIdentity.IsValidDeviceId("ABCDEF0123456789"),
            "16자리 기존 해시 ID는 유효해야 합니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractAttachesCurrentRevision()
    {
        using JsonDocument pause = JsonDocument.Parse(
            """{"captureIntentSessionId":"session-7","captureIntentRevision":12,"paused":true}""");
        string json =
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                """{"allowManualStopResume":true}""",
                pause.RootElement);
        using JsonDocument result =
            JsonDocument.Parse(json);

        Require(
            result.RootElement.GetProperty(
                "expectedCaptureIntentSessionId")
                .GetString() == "session-7",
            "캡처 명령에 현재 session ID가 연결되지 않았습니다.");
        Require(
            result.RootElement.GetProperty(
                "expectedCaptureIntentRevision")
                .GetInt64() == 12,
            "캡처 명령에 현재 revision이 연결되지 않았습니다.");
        Require(
            result.RootElement.GetProperty(
                "allowManualStopResume")
                .GetBoolean(),
            "기존 명시적 재개 의도가 변경됐습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractAllowsLegacyStatus()
    {
        using JsonDocument pause = JsonDocument.Parse(
            """{"paused":true,"indefinite":true}""");
        const string body =
            """{"allowManualStopResume":true}""";
        string json =
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                body,
                pause.RootElement);

        Require(
            json == body,
            "구버전 상태 필드에 임의 capture intent 값이 생성됐습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentCommandContextPreservesInitialRevision()
    {
        using JsonDocument initial = JsonDocument.Parse(
            """{"captureIntentSessionId":"session-7","captureIntentRevision":12,"paused":false}""");
        CaptureIntentCommandContext context =
            CaptureIntentCommandContext.Create(
                initial.RootElement,
                statusEvidenceCurrent: true);
        string json =
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                """{"allowManualStopResume":true}""",
                context);
        using JsonDocument body =
            JsonDocument.Parse(json);

        Require(
            body.RootElement.GetProperty(
                "expectedCaptureIntentRevision")
                .GetInt64() == 12,
            "최초 사용자 명령의 capture intent context가 변경됐습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentCommandContextRequiresFreshStatus()
    {
        using JsonDocument initial = JsonDocument.Parse(
            """{"captureIntentSessionId":"session-7","captureIntentRevision":12,"paused":true}""");
        CaptureIntentCommandContext context =
            CaptureIntentCommandContext.Create(
                initial.RootElement,
                statusEvidenceCurrent: false);
        const string body =
            """{"allowManualStopResume":true}""";
        Require(
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                body,
                context) == body,
            "신뢰할 수 없는 오래된 상태로 수동 STOP 재개 권한이 생성됐습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractRequiresGuardForManualResume()
    {
        Require(
            CaptureIntentContract.RequiresExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                """{"allowManualStopResume":true}"""),
            "수동 STOP 재개 명령이 capture intent guard 대상으로 판정되지 않았습니다.");
        Require(
            !CaptureIntentContract.RequiresExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                "{}") &&
            !CaptureIntentContract.RequiresExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/stop",
                """{"allowManualStopResume":true}""") &&
            !CaptureIntentContract.RequiresExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                """{"allowManualStopResume":"true"}"""),
            "비수동 명령 또는 잘못된 타입이 capture intent guard로 오인됐습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractPreservesAttachedRevision()
    {
        using JsonDocument pause = JsonDocument.Parse(
            """{"captureIntentSessionId":"session-7","captureIntentRevision":13,"paused":true}""");
        const string body =
            """{"allowManualStopResume":true,"expectedCaptureIntentSessionId":"session-7","expectedCaptureIntentRevision":12}""";
        string json =
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                body,
                pause.RootElement);
        using JsonDocument result =
            JsonDocument.Parse(json);

        Require(
            result.RootElement.GetProperty(
                "expectedCaptureIntentRevision")
                .GetInt64() == 12,
            "상태 재조회 시 최초 캡처 revision이 최신 STOP revision으로 덮어써졌습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractIgnoresOtherCommands()
    {
        using JsonDocument pause = JsonDocument.Parse(
            """{"captureIntentSessionId":"session-7","captureIntentRevision":12}""");
        const string body =
            """{"packageName":"com.example"}""";
        string json =
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/stop",
                body,
                pause.RootElement);

        Require(
            json == body,
            "capture 외부 명령에 intent contract가 주입됐습니다.");
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractRejectsInvalidRevision()
    {
        string[] invalid =
        [
            """{"captureIntentSessionId":"session-1","captureIntentRevision":"1"}""",
            """{"captureIntentSessionId":"session-1","captureIntentRevision":null}""",
            """{"captureIntentSessionId":"session-1","captureIntentRevision":-1}""",
            """{"captureIntentSessionId":"session-1","captureIntentRevision":9223372036854775808}""",
            """{"captureIntentSessionId":"session-1","captureIntentRevision":true}"""
        ];
        foreach (string json in invalid)
        {
            using JsonDocument document =
                JsonDocument.Parse(json);
            Require(
                !CaptureIntentContract.TryRead(
                    document.RootElement,
                    out _),
                $"잘못된 revision이 승인됐습니다: {json}");
        }
        return Task.CompletedTask;
    }

    private static Task CaptureIntentContractPreservesInvalidBody()
    {
        const string body = """{"expectedCaptureIntentRevision":""";
        using JsonDocument pause = JsonDocument.Parse(
            """{"captureIntentSessionId":"session-7","captureIntentRevision":12}""");
        string result =
            CaptureIntentContract.AttachExpectedIntent(
                "/command/target/AAAAAAAAAAAAAAAA/restartCapture",
                body,
                pause.RootElement);

        Require(
            result == body,
            "손상된 명령 본문이 캡처 intent 연결 중 예외로 실패했습니다.");
        return Task.CompletedTask;
    }

    private static Task SourceFrameEvidence()
    {
        const string id = "A000000000000001";
        var device = new Device { AgentDeviceId = id };
        QuestAgentInfo Frame(long count, long generation = 1, string deviceId = id) => new()
        {
            DeviceId = deviceId, StreamState = "RUNNING", StreamGeneration = generation,
            EncodedFrameCount = count, FrameAgeMs = 10, StaticFrameReplayAgeMs = 0,
            Interactive = false, DeviceIdle = true
        };
        device.ObservePowerPoll(Frame(3));
        Require(
            !device.HasSourceWarningEvidence,
            "첫 RUNNING 표본에서 원본 정체 경고가 표시됐습니다.");
        device.ObservePowerPoll(Frame(3));
        Require(!device.HasFreshSource, "정지 프레임 재전송 오판");
        Require(
            device.HasSourceWarningEvidence,
            "동일 세대 두 번째 표본의 실제 정체를 감지하지 못했습니다.");
        device.ObservePowerPoll(Frame(4));
        Require(device.HasFreshSource, "절전 정보만으로 실제 신규 프레임을 거부");
        Require(
            !device.HasSourceWarningEvidence,
            "신규 프레임 증가 후 원본 정체 경고가 유지됐습니다.");
        var stale = Frame(4);
        stale.FrameAgeMs = 9000;
        device.ObservePowerPoll(stale);
        Require(!device.HasFreshSource, "오래된 원본 프레임 오판");
        Require(
            device.HasSourceWarningEvidence,
            "오래된 원본 프레임을 영상 정상으로 유지했습니다.");
        device.ObservePowerPoll(Frame(9, 2));
        Require(!device.HasFreshSource, "이전 세대와 비교");
        device.ObservePowerPoll(Frame(10, 2, "B000000000000002"));
        Require(!device.HasFreshSource, "다른 기기 프레임 혼입");
        device.ObservePowerPoll(Frame(11, 2));
        device.ObservePowerPoll(Frame(12, 2));
        var changes = new HashSet<string>(StringComparer.Ordinal);
        device.PropertyChanged += (_, args) =>
            changes.Add(args.PropertyName ?? string.Empty);
        device.AgentHost = "127.0.0.2";
        Require(
            !device.HasFreshSource &&
            !device.HasSourceWarningEvidence,
            "Host 변경 후 이전 기기 영상 근거가 남았습니다.");
        Require(
            changes.Contains(nameof(device.ShowSourceWarning)) &&
            changes.Contains(nameof(device.ConnectionStatusText)) &&
            changes.Contains(nameof(device.StatusIndicatorColor)),
            "Host 변경 후 영상 상태 표시 알림이 누락됐습니다.");
        changes.Clear();
        device.AgentStatusPort = 19002;
        Require(
            changes.Contains(nameof(device.ShowSourceWarning)),
            "Port 변경 후 영상 상태 표시 알림이 누락됐습니다.");
        changes.Clear();
        device.AgentDeviceId = "C000000000000003";
        Require(
            changes.Contains(nameof(device.ShowSourceWarning)) &&
            !device.HasSourceWarningEvidence &&
            !device.HasFreshSource,
            "DeviceId 변경 후 이전 기기 영상 경고가 남았습니다.");
        device.ObservePowerPoll(null);
        Require(!device.HasFreshSource, "통신 단절 후 이전 화면 오판");
        return Task.CompletedTask;
    }

    private static Task IsolationCommands()
    {
        Require(IntegrationTestRuntime.IsScenarioInterference("/command/launch") &&
            IntegrationTestRuntime.IsScenarioInterference("/command/appCommand") &&
            IntegrationTestRuntime.IsScenarioInterference("/command/retryFailedLaunch") &&
            !IntegrationTestRuntime.IsScenarioInterference("/command/stopAllStoryWing") &&
            !IntegrationTestRuntime.IsScenarioInterference("/command/stop"),
            "수신 격리와 명시적 중지 구분 실패");
        return Task.CompletedTask;
    }

    private static Task IsolationTargets()
    {
        RegisteredAgentTarget Target(
            string id,
            int port,
            int rtsp,
            string host = "127.0.0.1",
            string source = "android-emulator") => new()
        {
            DeviceId = id,
            Host = host,
            RtspHost = host,
            Port = port,
            RtspPort = rtsp,
            Source = source
        };
        const string a = "A000000000000001", b = "B000000000000002";
        var first = Target(a, 19001, 20001);
        Require(IntegrationTestRuntime.IsIsolatedPair([first, Target(b, 19002, 20002)]) &&
            IntegrationTestRuntime.IsIsolatedPair(
                [
                    Target(
                        a,
                        19001,
                        20001,
                        source: "local-rtsp"),
                    Target(
                        b,
                        19002,
                        20002,
                        source: "local-rtsp")
                ]) &&
            !IntegrationTestRuntime.IsIsolatedPair([first, Target(a.ToLowerInvariant(), 19002, 20002)]) &&
            !IntegrationTestRuntime.IsIsolatedPair([first, Target(b, 20001, 20002)]) &&
            !IntegrationTestRuntime.IsIsolatedPair([first, Target(b, 19002, 20002, "192.0.2.1")]),
            "중복 ID, 포트 또는 외부 대상 허용");
        return Task.CompletedTask;
    }

    private static Task ContinuousReceiveSurvivesDegradation()
    {
        var continuous = RtspMirroringControlTracker.CreateContinuous();
        var adaptive = new RtspMirroringControlTracker();
        DateTimeOffset start = DateTimeOffset.UtcNow;
        var input = LanQualityInput(now: start);
        Require(adaptive.Evaluate(input).Action == RtspMirroringControlAction.SuspendReceive,
            "기존 적응형 정책의 비교 조건이 변경됐습니다.");

        foreach (int seconds in new[] { 0, 1, 29, 30, 60, 300, 3600 })
        {
            foreach (string key in new[] { "A", "B" })
            {
                var result = continuous.Evaluate(input with
                {
                    DeviceKey = key,
                    NowUtc = start.AddSeconds(seconds),
                    VideoOutputReady = key == "A"
                });
                Require(result.Action == RtspMirroringControlAction.None &&
                        result.State.Phase == RtspMirroringControlPhase.Normal &&
                        !continuous.IsControlActive(key) &&
                        !continuous.IsReceivingSuppressed(key) &&
                        !continuous.TryGetState(key, out _) &&
                        !continuous.TryStartReachabilityRecoveryProbe(key, start, "test"),
                    "품질 저하가 상시 수신을 막거나 제한 상태를 남겼습니다.");
            }
        }

        return Task.CompletedTask;
    }

    private static Task ContinuousReceivePreservesGuards()
    {
        var continuous = RtspMirroringControlTracker.CreateContinuous();
        foreach (var input in new[]
        {
            LanQualityInput(manualStop: true),
            LanQualityInput(identityReady: false),
            LanQualityInput(agentRunning: false),
            LanQualityInput(statusCurrent: false),
            LanQualityInput(pcWidePressure: true),
            LanQualityInput(valid: false)
        })
        {
            var expected = RtspMirroringControlPolicy.Evaluate(
                RtspMirroringControlState.Normal, input);
            Require(continuous.Evaluate(input) == expected,
                "상시 수신이 중지 또는 상태 검증 결정을 변경했습니다.");
        }

        return Task.CompletedTask;
    }

    private static Task LanQualityTransientDoesNotSuspend()
    {
        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                RtspMirroringControlState.Normal,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.OBSERVING,
                    valid: true));
        Require(
            decision.Action ==
                RtspMirroringControlAction.None,
            "일시 관측 상태에서 RTSP 수신이 제한됐습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualitySustainedSuspendsReceive()
    {
        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                RtspMirroringControlState.Normal,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true));
        Require(
            decision.Action ==
                RtspMirroringControlAction.SuspendReceive &&
            decision.State.Phase ==
                RtspMirroringControlPhase.Limited,
            "지속 저하 기기의 RTSP 수신 제한이 시작되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityPcWidePressureDoesNotSuspend()
    {
        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                RtspMirroringControlState.Normal,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true,
                    pcWidePressure: true));
        Require(
            decision.Action ==
                RtspMirroringControlAction.None,
            "PC 전체 저하 상황에서 기기별 수신이 일괄 제한됐습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityLimitedProbeIsDeferred()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var state = new RtspMirroringControlState(
            RtspMirroringControlPhase.Limited,
            now,
            1,
            "SustainedQualityDegradation");

        RtspMirroringControlDecision early =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true,
                    now: now.AddSeconds(29)));
        RtspMirroringControlDecision ready =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true,
                    now: now.AddSeconds(31)));

        Require(
            early.Action ==
                RtspMirroringControlAction.KeepLimited,
            "최소 제한 시간이 지났기 전에 probe가 시작됐습니다.");
        Require(
            ready.Action ==
                RtspMirroringControlAction.StartProbe,
            "최소 제한 후 제한적 probe가 시작되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityProbeResumesOnVideo()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var state = new RtspMirroringControlState(
            RtspMirroringControlPhase.RecoveryProbe,
            now,
            1,
            "RecoveryProbe");

        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.RECOVERING,
                    valid: true,
                    now: now.AddSeconds(5),
                    videoOutputReady: true));
        Require(
            decision.Action ==
                RtspMirroringControlAction.ResumeNormal,
            "실제 영상 출력 확인 후 정상 복귀하지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityExpiredObservationUsesFreshAgentStatus()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var state = new RtspMirroringControlState(
            RtspMirroringControlPhase.Limited,
            now,
            1,
            "SustainedQualityDegradation");

        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.UNKNOWN,
                    valid: false,
                    now: now.AddSeconds(31)));
        Require(
            decision.Action ==
                RtspMirroringControlAction.StartProbe &&
            decision.State.Phase ==
                RtspMirroringControlPhase.RecoveryProbe,
            "RTSP 수신 중지로 만료된 품질 관측이 최신 Agent 상태의 probe를 막았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityStaleStatusDefersProbe()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var state = new RtspMirroringControlState(
            RtspMirroringControlPhase.Limited,
            now,
            1,
            "SustainedQualityDegradation");

        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    valid: true,
                    now: now.AddSeconds(31),
                    statusCurrent: false));
        Require(
            decision.Action ==
                RtspMirroringControlAction.KeepLimited &&
            decision.State.Phase ==
                RtspMirroringControlPhase.Limited,
            "오래된 Agent 상태에서 자동 probe가 시작됐습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityProbeStartFailureReturnsToLimited()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var tracker =
            new RtspMirroringControlTracker();
        tracker.Evaluate(
            LanQualityInput(
                now: now));
        RtspMirroringControlState limited =
            new(
                RtspMirroringControlPhase.Limited,
                now,
                1,
                "SustainedQualityDegradation");
        tracker.Evaluate(
            LanQualityInput(
                now: now.AddSeconds(31)));

        bool deferred =
            tracker.DeferRecoveryProbe(
                "A",
                now.AddSeconds(32),
                "PlayerStartFailed",
                probeFailed: true);
        bool hasState =
            tracker.TryGetState(
                "A",
                out RtspMirroringControlState state);
        Require(
            deferred &&
            hasState &&
            state.Phase ==
                RtspMirroringControlPhase.Limited &&
            state.LimitedCount == 2,
            "probe 시작 실패가 RecoveryProbe 상태로 남거나 백오프가 진행되지 않았습니다.");
        Require(
            !limited.Equals(state),
            "probe 유예 상태의 재확인 시간이 갱신되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityProbeRejectsChangedTargetAndStop()
    {
        var target =
            new AgentRtspRecoveryTarget(
                "AAAAAAAAAAAAAAAA",
                "192.168.10.5",
                18080,
                "rtsp://192.168.10.5:8554/live/1",
                3,
                7);
        var expected =
            new AgentRtspStaggeredStartTarget(
                9,
                4,
                DateTimeOffset.Parse(
                    "2026-12-23T01:00:00Z"),
                target);
        bool current =
            AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    9,
                    4,
                    expected.RegisteredAtUtc,
                    target,
                    "RUNNING",
                    true,
                    "192.168.10.5");
        bool stale =
            AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    9,
                    4,
                    expected.RegisteredAtUtc,
                    target,
                    "RUNNING",
                    true,
                    "192.168.10.5",
                    statusCurrent: false);
        bool stopped =
            AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    9,
                    4,
                    expected.RegisteredAtUtc,
                    target,
                    "RUNNING",
                    true,
                    "192.168.10.5",
                    manualStop: true);
        bool changed =
            AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    9,
                    4,
                    expected.RegisteredAtUtc,
                    target with
                    {
                        NetworkRevision = 8
                    },
                    "RUNNING",
                    true,
                    "192.168.10.5");

        Require(
            current && !stale && !stopped && !changed,
            "probe 대상·상태 freshness·STOP 우선순위가 보장되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityProbeFailureBacksOff()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var state = new RtspMirroringControlState(
            RtspMirroringControlPhase.RecoveryProbe,
            now,
            1,
            "RecoveryProbe");

        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true,
                    now: now.AddSeconds(21)));
        Require(
            decision.Action ==
                RtspMirroringControlAction.SuspendReceive &&
            decision.State.LimitedCount == 2 &&
            decision.NextProbeAfter ==
                TimeSpan.FromSeconds(60),
            "probe 실패 후 백오프가 적용되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityManualStopCancelsControl()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-12-23T01:00:00Z");
        var state = new RtspMirroringControlState(
            RtspMirroringControlPhase.Limited,
            now,
            2,
            "SustainedQualityDegradation");

        RtspMirroringControlDecision decision =
            RtspMirroringControlPolicy.Evaluate(
                state,
                LanQualityInput(
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true,
                    manualStop: true));
        Require(
            decision.Action ==
                RtspMirroringControlAction.Cancel &&
            decision.State.Phase ==
                RtspMirroringControlPhase.Normal,
            "수동 STOP 상태와 자동 품질 제한이 충돌했습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityTrackerIsDeviceBound()
    {
        var tracker =
            new RtspMirroringControlTracker();
        RtspMirroringControlDecision a =
            tracker.Evaluate(
                LanQualityInput(
                    deviceKey: "A",
                    observation:
                        RtspQualityObservationState.DEGRADED,
                    valid: true));
        tracker.Evaluate(
            LanQualityInput(
                deviceKey: "B",
                observation:
                    RtspQualityObservationState.HEALTHY,
                valid: true));

        Require(
            tracker.IsReceivingSuppressed("A"),
            "제한 기기 상태가 추적되지 않았습니다.");
        Require(
            !tracker.IsReceivingSuppressed("B"),
            "다른 기기의 제한 상태가 전파됐습니다.");
        Require(
            a.Action ==
                RtspMirroringControlAction.SuspendReceive,
            "기기 A 제한 전환 결과가 잘못됐습니다.");
        return Task.CompletedTask;
    }

    private static Task LanQualityManualStopEvidenceWinsDuringRunning()
    {
        using JsonDocument pause = JsonDocument.Parse(
            """{"paused":true,"indefinite":true,"reason":"MANUAL_STOP","captureIntentSessionId":"session-7","captureIntentRevision":12}""");
        var status = new QuestAgentInfo
        {
            StreamState = "RUNNING",
            AutoCapturePause = pause.RootElement.Clone()
        };

        Require(
            ConnectionDiagnosticPolicy.IsManualStop(status),
            "STOP 반영 전 RUNNING 응답에서 수동 STOP pause 증거가 무시됐습니다.");
        using JsonDocument incompletePause =
            JsonDocument.Parse(
                """{"paused":true,"indefinite":true,"reason":"MANUAL_STOP"}""");
        var incompleteStatus = new QuestAgentInfo
        {
            StreamState = "RUNNING",
            AutoCapturePause =
                incompletePause.RootElement.Clone()
        };
        Require(
            !ConnectionDiagnosticPolicy.IsManualStop(
                incompleteStatus),
            "revision 없는 RUNNING 응답이 수동 STOP으로 승인됐습니다.");
        return Task.CompletedTask;
    }

    private static RtspMirroringControlInput LanQualityInput(
        string deviceKey = "A",
        RtspQualityObservationState observation =
            RtspQualityObservationState.DEGRADED,
        bool valid = true,
        bool manualStop = false,
        bool agentRunning = true,
        bool identityReady = true,
        bool videoOutputReady = false,
        bool pcWidePressure = false,
        DateTimeOffset? now = null,
        bool statusCurrent = true)
    {
        return new RtspMirroringControlInput(
            deviceKey,
            observation,
            valid,
            agentRunning,
            manualStop,
            identityReady,
            videoOutputReady,
            pcWidePressure,
            now ?? DateTimeOffset.UtcNow,
            statusCurrent);
    }

    private static Task PartialSearchPreservesMissingTiles()
    {
        string[] existing =
            Enumerable.Range(1, 16)
                .Select(index => $"192.168.10.{index}")
                .ToArray();
        IReadOnlyList<string> stopped =
            AgentDiscoveryRetentionPolicy.SelectTilesToStop(
                existing,
                ["192.168.10.1"]);
        Require(
            stopped.Count == 0,
            "부분 검색 결과만으로 기존 정상 타일이 종료 대상으로 선택됐습니다.");
        Require(
            AgentDiscoveryRetentionPolicy
                .SelectTilesToStop(existing, [])
                .Count == 0,
            "검색 결과 0대만으로 기존 정상 타일이 종료 대상으로 선택됐습니다.");
        return Task.CompletedTask;
    }

    private static Task InvalidRtspEndpointIsRejected()
    {
        Require(
            !AgentRtspEndpointPolicy.TryParse(
                "rtsp://0.0.0.0:8554/live/1",
                out _,
                out _),
            "미할당 RTSP 주소가 유효 엔드포인트로 처리됐습니다.");
        Require(
            !AgentRtspEndpointPolicy.TryParse(
                "rtsp://192.168.10.5:0/live/1",
                out _,
                out _),
            "명시된 RTSP 포트 0이 기본 포트로 대체됐습니다.");
        Require(
            AgentRtspEndpointPolicy.TryParse(
                "rtsp://192.168.10.5:8554/live/1",
                out string host,
                out int port) &&
            host == "192.168.10.5" &&
            port == 8554,
            "유효한 내부망 RTSP 주소가 거절됐습니다.");
        return Task.CompletedTask;
    }

    private static Task RegisteredDiscoveryMarksManagerEvidence()
    {
        Require(
            AgentDiscoveryRequestPolicy
                .ShouldMarkManagerConnection("Registered"),
            "등록 기기 상태 폴링이 관리자 연결 증거에서 제외됐습니다.");
        Require(
            !AgentDiscoveryRequestPolicy
                .ShouldMarkManagerConnection("mDNS") &&
            !AgentDiscoveryRequestPolicy
                .ShouldMarkManagerConnection("DirectScan:18080") &&
            !AgentDiscoveryRequestPolicy
                .ShouldMarkManagerConnection("TestManifest"),
            "단순 탐색이 관리자 연결 증거로 기록될 수 있습니다.");
        return Task.CompletedTask;
    }

    private static Task RtspRecoveryTargetIsSessionBound()
    {
        Require(
            !AgentRtspRecoveryPolicy.IsTargetCurrent(
                expectedDeviceId: "AAAAAAAAAAAAAAAA",
                expectedHost: "192.168.10.5",
                expectedPort: 18080,
                expectedRtspUrl:
                    "rtsp://192.168.10.5:8554/live/1",
                expectedPlayerGeneration: 3,
                expectedNetworkRevision: 7,
                currentDeviceId: "BBBBBBBBBBBBBBBB",
                currentHost: "192.168.10.5",
                currentPort: 18080,
                currentRtspUrl:
                    "rtsp://192.168.10.5:8554/live/1",
                currentPlayerGeneration: 3,
                currentNetworkRevision: 7),
            "동일 IP 재사용 기기가 이전 복구 대상으로 인정됐습니다.");
        Require(
            !AgentRtspRecoveryPolicy.IsTargetCurrent(
                expectedDeviceId: "AAAAAAAAAAAAAAAA",
                expectedHost: "192.168.10.5",
                expectedPort: 18080,
                expectedRtspUrl:
                    "rtsp://192.168.10.5:8554/live/1",
                expectedPlayerGeneration: 3,
                expectedNetworkRevision: 7,
                currentDeviceId: "AAAAAAAAAAAAAAAA",
                currentHost: "192.168.10.9",
                currentPort: 18080,
                currentRtspUrl:
                    "rtsp://192.168.10.9:8554/live/2",
                currentPlayerGeneration: 4,
                currentNetworkRevision: 8),
            "네트워크/송출 세션 변경 뒤 이전 콜백이 유효로 인정됐습니다.");
        Require(
            !AgentRtspRecoveryPolicy.IsTargetCurrent(
                expectedDeviceId: "AAAAAAAAAAAAAAAA",
                expectedHost: "192.168.10.5",
                expectedPort: 18080,
                expectedRtspUrl:
                    "rtsp://192.168.10.5:8554/live/1",
                expectedPlayerGeneration: 3,
                expectedNetworkRevision: 7,
                currentDeviceId: "AAAAAAAAAAAAAAAA",
                currentHost: "192.168.10.5",
                currentPort: 18080,
                currentRtspUrl:
                    "rtsp://192.168.10.5:8554/live/1",
                currentPlayerGeneration: 3,
                currentNetworkRevision: 8),
            "동일 주소의 새 네트워크 세션에 이전 복구가 유효로 " +
            "인정됐습니다.");
        return Task.CompletedTask;
    }

    private static async Task StaggeredRtspStartStopFence()
    {
        var device = new Device
        {
            AgentDeviceId =
                "STAGGEREDFENCE01",
            AgentHost = "192.168.50.8",
            AgentStatusPort = 18080,
            RtspUrl =
                "rtsp://192.168.50.8:8554/live/1",
            StreamState = "RUNNING"
        };
        const long statusSequence = 9;
        var recoveryTarget =
            new AgentRtspRecoveryTarget(
                device.AgentDeviceId,
                device.AgentHost,
                device.AgentStatusPort,
                device.RtspUrl,
                4,
                12);
        var epochs =
            new RtspRecoveryEpochTracker();
        using var cancellation =
            new CancellationTokenSource();
        long recoveryEpoch =
            epochs.Capture(device);
        Require(
            epochs.TryRegisterStaggeredStart(
                device,
                cancellation,
                recoveryEpoch),
            "지연 RTSP 시작이 epoch에 등록되지 않았습니다.");
        var expected =
            new AgentRtspStaggeredStartTarget(
                statusSequence,
                recoveryEpoch,
                device.RegisteredAtUtc,
                recoveryTarget);
        Require(
            AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    statusSequence,
                    epochs.Capture(device),
                    device.RegisteredAtUtc,
                    recoveryTarget,
                    device.StreamState,
                    managementNetworkAvailable: true,
                    managementIpv4: device.AgentHost),
            "현재 지연 RTSP 시작 조건이 유효하지 않다고 판정됐습니다.");
        var parkedStatus =
            new QuestAgentInfo
            {
                StreamState = "RUNNING",
                RtspClientCount = 0,
                EncodedFrameCount = 1,
                StreamGeneration = 2,
                CaptureServiceAlive = true,
                CaptureCleanupInProgress = false,
                Interactive = true,
                DeviceIdle = false,
                PowerSampleValid = true,
                PowerSampleAgeMs = 1_000,
                MirrorDisplayState = 2,
                ManagementNetworkAvailable = true,
                RtspUrl = device.RtspUrl
            };
        Require(
            Device.CanJoinParkedStream(parkedStatus),
            "기존 프레임과 0명 RTSP 상태가 parked join 후보로 인정되지 않았습니다.");
        parkedStatus.RtspClientCount = 1;
        Require(
            !Device.CanJoinParkedStream(parkedStatus),
            "활성 구독자를 parked join 후보로 인정했습니다.");
        parkedStatus.RtspClientCount = 0;
        parkedStatus.MirrorDisplayState = 1;
        Require(
            !Device.CanJoinParkedStream(parkedStatus),
            "화면 OFF 상태를 parked join 후보로 인정했습니다.");
        var parkedGate = new AutoMirrorGate();
        Require(!parkedGate.ReserveParked(0), "전원 미확인 재연결");
        parkedGate.Observe(0,true,false,0,false,1);
        parkedGate.Observe(1000,false,true,0,false,2);
        parkedGate.Observe(3000,false,true,0,false,2);
        Require(!parkedGate.ReserveParked(3000), "중복 전원 표본");
        parkedGate.Observe(3100,false,true,0,false,3);
        Require(!parkedGate.MayRetry(3100) && parkedGate.ReserveParked(3100),
            "수신자 없음 확인 후 PC 연결 대기");
        long parkedEpoch437 = parkedGate.Epoch();
        parkedGate.Observe(3200,true,false,0,false,4);
        Require(!parkedGate.Current(parkedEpoch437,3200), "절전 전 요청 재사용");
        parkedGate.Observe(4000,false,true,0,false,5);
        parkedGate.Observe(6100,false,true,0,false,6);
        Require(!parkedGate.ReserveParked(6100), "복귀 시 기존 재시도 제한 손실");
        for (int t437=11000;t437<=31000;t437+=5000)
            parkedGate.Observe(t437,false,true,0,false,t437);
        Require(!parkedGate.ReserveParked(33099) && parkedGate.ReserveParked(33100) &&
            parkedGate.Exhausted(), "parked join 30초·2회 예산");
        Require(!parkedGate.ReserveParked(63100), "전원 만료 후 재시도");
        // Exercise the actual discovery DTO with Android-shaped JSON before typed recovery tests.
        var discoveryJsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var profileCase in new (string Json, bool Expected)[]
        {
            ("\"lesson\"", true), ("true", true), ("false", false),
            ("\"unsupported\"", false), ("\"setup_fallback\"", false),
            ("\"future\"", false), ("null", false), ("{}", false), ("[]", false)
        })
        {
            string discoveryJson = "{\"deviceId\":\"AAAAAAAAAAAAAAAA\",\"encoderCadence\":{\"classroom\":" +
                profileCase.Json + ",\"width\":960,\"height\":540,\"bitrate\":1500000,\"targetFps\":10," +
                "\"outputFps\":null,\"outputBuffers\":1,\"syncFrames\":1},\"liveSyncSupported\":true}";
            var parsedDiscovery = JsonSerializer.Deserialize<QuestAgentInfo>(discoveryJson, discoveryJsonOptions);
            Require(parsedDiscovery?.DeviceId == "AAAAAAAAAAAAAAAA" && parsedDiscovery.LiveSyncSupported &&
                parsedDiscovery.EncoderCadence is { Width: 960, Bitrate: 1500000, OutputFps: null, SyncFrames: 1 } parsedMeter &&
                parsedMeter.Classroom == profileCase.Expected, "classroom wire contract: " + profileCase.Json);
        }
        foreach (string meter in new[] { "[]", "123", "{\"syncFrames\":{}}", "{\"classroom\":\"future\"}" })
        {
            var invalid = JsonSerializer.Deserialize<QuestAgentInfo>(
                "{\"deviceId\":\"AAAAAAAAAAAAAAAA\",\"encoderCadence\":" + meter + "}", discoveryJsonOptions);
            Require(invalid?.DeviceId == "AAAAAAAAAAAAAAAA" && invalid.EncoderMetadataInvalid, "optional meter quarantine");
        }
        try
        {
            JsonSerializer.Deserialize<QuestAgentInfo>("{\"deviceId\":42}", discoveryJsonOptions);
            throw new InvalidDataException("numeric device ID coerced");
        }
        catch (JsonException) { }
        var candidate436 = RtspOperationProfile.Balanced;
        int votes436 = 0;
        bool Auto436(double cpu, double rate, int n, int valid) =>
            MainWindow.AcceptProfile436(MainWindow.DecideProfile(cpu,rate,n), RtspOperationProfile.Balanced,
                valid,n,cpu,ref candidate436,ref votes436);
        Require(!Auto436(10,0,4,0) && !Auto436(10,0,4,3), "profile missing network evidence");
        Require(!Auto436(20,0,4,4) && !Auto436(20,0,4,4) && Auto436(20,0,4,4), "three stable windows");
        Require(!Auto436(20,0.4,4,4) && Auto436(20,0.4,4,4), "sustained congestion");
        Require(!Auto436(56,0,16,0) && Auto436(56,0,16,0), "16 streams CPU pressure");
        Require(!Auto436(99,0,0,0) && !Auto436(double.NaN,0,4,4), "empty and unknown");
        var meter436 = new OutputProgress436();
        Require(!meter436.Advance(0,100,4,true), "436 baseline");
        Require(!meter436.Advance(1000,200,4,true) && meter436.Receiving(1000) && !meter436.Displaying(1000), "436 stale picture");
        Require(meter436.Advance(2000,300,5,true) && meter436.Revision==1,"436 first advance");
        Require(meter436.Advance(3000,400,6,true) && meter436.Revision==2,"436 second advance");
        Require(!meter436.Advance(7100,900,6,true) && !meter436.Displaying(7100), "436 demux only");
        Require(!meter436.Advance(7200,20,0,true) && meter436.Revision==0 && !meter436.Supported,"436 counter reset");
        Require(!meter436.Advance(7300,40,0,true) && meter436.Receiving(7300),"436 unknown display");
        Require(!meter436.Advance(7500,80,1,false) && !meter436.Displaying(7500),"436 no vout");
        var liveBaseline = new QuestAgentInfo
        {
            DeviceId = "AAAAAAAAAAAAAAAA",
            RtspUrl = "rtsp://192.168.50.8:8554/live/1",
            StreamGeneration = 7,
            StreamState = "RUNNING",
            CaptureServiceAlive = true,
            CaptureCleanupInProgress = false,
            Interactive = true,
            DeviceIdle = false,
            PowerSampleValid = true,
            PowerSampleAgeMs = 0,
            MirrorDisplayState = 2,
            LastScreenEvent = string.Empty,
            RtspClientCount = 1,
            EncodedFrameCount = 100,
            FrameAgeMs = 10,
            EncoderCadence = new LiveEncoderSample
            {
                Generation = 7,
                OutputBuffers = 100,
                SyncFrames = 10
            }
        };
        var liveNext = new QuestAgentInfo
        {
            DeviceId = liveBaseline.DeviceId,
            RtspUrl = liveBaseline.RtspUrl,
            StreamGeneration = 7,
            StreamState = "RUNNING",
            CaptureServiceAlive = true,
            CaptureCleanupInProgress = false,
            Interactive = true,
            DeviceIdle = false,
            PowerSampleValid = true,
            PowerSampleAgeMs = 0,
            MirrorDisplayState = 2,
            LastScreenEvent = string.Empty,
            RtspClientCount = 1,
            EncodedFrameCount = 101,
            FrameAgeMs = 131,
            EncoderCadence = new LiveEncoderSample
            {
                Generation = 7,
                OutputBuffers = 101,
                SyncFrames = 11
            }
        };
        Require(
            MainWindow.LiveSessionMatches(liveNext, liveBaseline) &&
            MainWindow.FreshOutput(liveNext, liveBaseline),
            "131ms 신규 sync frame/output가 유효 출력으로 판정되지 않았습니다.");
        var wire = liveNext.EncoderCadence!;
        wire.WakeGuard = 435;
        wire.PushBusyMs = 0;
        wire.WriteTimeouts = liveBaseline.EncoderCadence!.WriteTimeouts = 0;
        wire.LiveWriteAgeMs = -1;
        Require(!MainWindow.FreshOutput(liveNext, liveBaseline), "preview cannot prove a live write");
        wire.LiveWriteAgeMs = 80;
        Require(MainWindow.FreshOutput(liveNext, liveBaseline), "fresh live write failed");
        wire.PushBusyMs = 1600;
        Require(!MainWindow.FreshOutput(liveNext, liveBaseline), "blocked socket credited");
        wire.PushBusyMs = 0;
        wire.WriteTimeouts = 1;
        Require(!MainWindow.FreshOutput(liveNext, liveBaseline), "deadline crossed");
        wire.WakeGuard = null;
        liveNext.StreamGeneration = 8;
        liveNext.EncoderCadence!.Generation = 8;
        Require(!MainWindow.FreshOutput(liveNext, liveBaseline), "cross generation output");
        liveNext.StreamGeneration = 7;
        liveNext.EncoderCadence.Generation = 7;
        liveNext.EncoderCadence!.SyncFrames = 10;
        Require(
            !MainWindow.FreshOutput(liveNext, liveBaseline),
            "sync 없는 cache frame을 신규 출력으로 판정했습니다.");
        liveNext.EncoderCadence.SyncFrames = 11;
        liveNext.RtspClientCount = 0;
        Require(
            !MainWindow.FreshOutput(liveNext, liveBaseline),
            "수신자 0 상태의 frame을 신규 출력으로 판정했습니다.");
        liveNext.RtspClientCount = 1;
        liveNext.StreamGeneration = 8;
        Require(
            !MainWindow.LiveSessionMatches(liveNext, liveBaseline),
            "세대 교체를 같은 live session으로 판정했습니다.");
        liveNext.StreamGeneration = 7;
        liveNext.MirrorDisplayState = 1;
        Require(
            !MainWindow.LiveSessionMatches(liveNext, liveBaseline),
            "화면 OFF 상태를 같은 live session으로 판정했습니다.");
        Require(
            !AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    statusSequence,
                    epochs.Capture(device),
                    device.RegisteredAtUtc,
                    recoveryTarget,
                    device.StreamState,
                    managementNetworkAvailable: true,
                    managementIpv4: device.AgentHost,
                    statusCurrent: false),
            "기존 플레이어의 만료된 상태를 지연 시작 가능으로 판정했습니다.");
        Require(
            AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    statusSequence,
                    epochs.Capture(device),
                    device.RegisteredAtUtc,
                    recoveryTarget,
                    device.StreamState,
                    managementNetworkAvailable: true,
                    managementIpv4: device.AgentHost,
                    statusCurrent: false,
                    initialStart: true),
            "최초 RTSP 수신을 상태 유효성 경합으로 차단했습니다.");
        Require(
            !AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    statusSequence,
                    epochs.Capture(device),
                    device.RegisteredAtUtc,
                    recoveryTarget,
                    device.StreamState,
                    managementNetworkAvailable: true,
                    managementIpv4: device.AgentHost,
                    statusCurrent: false,
                    manualStop: true,
                    initialStart: true),
            "직접 중지 상태의 최초 수신을 허용했습니다.");

        using var releaseDelay =
            new SemaphoreSlim(0, 1);
        var delayed =
            new TaskCompletionSource<bool>(
                TaskCreationOptions
                    .RunContinuationsAsynchronously);
        int startCommands = 0;
        Task pending = Task.Run(async () =>
        {
            delayed.TrySetResult(true);
            try
            {
                await releaseDelay.WaitAsync(
                    cancellation.Token);
                if (epochs.IsStaggeredStartCurrent(
                        device,
                        cancellation,
                        recoveryEpoch))
                {
                    Interlocked.Increment(
                        ref startCommands);
                }
            }
            catch (OperationCanceledException)
                when (cancellation
                    .IsCancellationRequested)
            {
            }
        });

        await delayed.Task.WaitAsync(
            TimeSpan.FromSeconds(2));
        long nextEpoch =
            epochs.Invalidate(device);
        releaseDelay.Release();
        await pending.WaitAsync(
            TimeSpan.FromSeconds(2));
        bool executedAfterStop =
            epochs.TryRunStaggeredStart(
                device,
                cancellation,
                recoveryEpoch,
                () => true,
                () =>
                    Interlocked.Increment(
                        ref startCommands));

        Require(
            nextEpoch != recoveryEpoch &&
            cancellation.IsCancellationRequested &&
            !executedAfterStop &&
            startCommands == 0 &&
            !epochs.IsStaggeredStartCurrent(
                device,
                cancellation,
                recoveryEpoch),
            "STOP 이전 epoch의 지연 RTSP 시작이 취소되지 않았습니다.");
        Require(
            !AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    expected,
                    statusSequence,
                    epochs.Capture(device),
                    device.RegisteredAtUtc,
                    recoveryTarget,
                    device.StreamState,
                    managementNetworkAvailable: true,
                    managementIpv4: device.AgentHost),
            "STOP 뒤 이전 recovery epoch가 시작 가능하다고 판정됐습니다.");
    }

    private static async Task FleetStopFencesAllDevicesBeforeSendGate()
    {
        const int deviceCount = 16;
        const int maximumConcurrency = 8;
        const long discoveryGeneration = 31;
        Device[] devices =
            Enumerable.Range(1, deviceCount)
                .Select(index =>
                    new Device
                    {
                        AgentDeviceId =
                            $"F{index:X15}",
                        AgentHost =
                            $"192.168.70.{index}",
                        AgentStatusPort = 18080,
                        RtspUrl =
                            $"rtsp://192.168.70.{index}:8554/live/1",
                        StreamState = "RUNNING"
                    })
                .ToArray();
        var epochs =
            new RtspRecoveryEpochTracker();
        long[] preStopEpochs =
            devices
                .Select(epochs.Capture)
                .ToArray();
        var pendingStatusResults =
            Enumerable
                .Range(
                    maximumConcurrency,
                    deviceCount - maximumConcurrency)
                .Select(index =>
                    (
                        Device: devices[index],
                        ExpectedEpoch:
                            preStopEpochs[index],
                        StatusSequence:
                            10_000L + index))
                .ToArray();
        var forceSlot =
            new RtspRecoveryPendingSlot<
                AgentRtspRecoveryTarget>();
        var firstWaveStarted =
            new TaskCompletionSource<bool>(
                TaskCreationOptions
                    .RunContinuationsAsynchronously);
        var releaseSends =
            new TaskCompletionSource<bool>(
                TaskCreationOptions
                    .RunContinuationsAsynchronously);
        var staleStaggerCancellations =
            new List<CancellationTokenSource>();
        var freshManualRecoveries =
            new List<(
                Device Device,
                CancellationTokenSource Cancellation,
                long Epoch)>();
        int sendStarts = 0;
        int prematureSend = 0;
        int forceRegistrations = 0;
        int staggeredRegistrations = 0;

        Task batch = AgentFleetStopPolicy
            .RunFencedAsync(
                devices,
                targets =>
                {
                    foreach (Device target in targets)
                    {
                        epochs.Invalidate(target);
                    }
                },
                async device =>
                {
                    if (devices
                        .Select(
                            (target, index) =>
                                epochs.Capture(target) ==
                                    preStopEpochs[index] + 1)
                        .Any(isFenced => !isFenced))
                    {
                        Interlocked.Exchange(
                            ref prematureSend,
                            1);
                    }

                    if (Interlocked.Increment(
                            ref sendStarts) ==
                        maximumConcurrency)
                    {
                        firstWaveStarted.TrySetResult(
                            true);
                    }

                    await releaseSends.Task;
                },
                maximumConcurrency);

        try
        {
            await firstWaveStarted.Task.WaitAsync(
                TimeSpan.FromSeconds(2));
            Require(
                sendStarts == maximumConcurrency &&
                prematureSend == 0,
                "두 번째 STOP 전송 wave 전에 16대 recovery epoch가 선제 차단되지 않았습니다.");

            foreach ((
                Device device,
                long expectedEpoch,
                long statusSequence)
                in pendingStatusResults)
            {
                bool accepted =
                    AgentRtspRecoveryPolicy
                        .IsRequestContextCurrent(
                            expectedEpoch,
                            epochs.Capture(device),
                            discoveryGeneration,
                            discoveryGeneration,
                            isCancellationRequested:
                                false) &&
                    epochs.TryAcceptStatusSequence(
                        device,
                        expectedEpoch,
                        statusSequence);
                if (!accepted)
                    continue;

                var forceTarget =
                    new AgentRtspRecoveryTarget(
                        device.AgentDeviceId,
                        device.AgentHost,
                        device.AgentStatusPort,
                        device.RtspUrl,
                        PlayerGeneration: 4,
                        NetworkRevision: 9);
                if (forceSlot.TrySubmitOrReplace(
                        device.AgentDeviceId,
                        forceTarget,
                        out _))
                {
                    forceRegistrations++;
                }

                var staggerCancellation =
                    new CancellationTokenSource();
                staleStaggerCancellations.Add(
                    staggerCancellation);
                if (epochs.TryRegisterStaggeredStart(
                        device,
                        staggerCancellation,
                        expectedEpoch))
                {
                    staggeredRegistrations++;
                }
            }

            Require(
                forceRegistrations == 0 &&
                staggeredRegistrations == 0 &&
                pendingStatusResults.All(
                    pending =>
                        !forceSlot.IsActive(
                            pending.Device
                                .AgentDeviceId)),
                "전체 STOP 전송 대기 중 이전 상태 결과가 Force/stagger 복구를 등록했습니다.");

            foreach (var pending in pendingStatusResults)
            {
                Device device = pending.Device;
                var manualCancellation =
                    new CancellationTokenSource();
                bool registered =
                    epochs.TryRegisterManualRecovery(
                        device,
                        manualCancellation,
                        out long manualEpoch);
                if (registered)
                {
                    freshManualRecoveries.Add(
                        (
                            device,
                            manualCancellation,
                            manualEpoch));
                }
                else
                {
                    manualCancellation.Dispose();
                }

                Require(
                    registered &&
                    manualEpoch ==
                        epochs.Capture(device),
                    "STOP 선제 fence 뒤 새 수동 복구 epoch가 등록되지 않았습니다.");
            }

            releaseSends.TrySetResult(true);
            await batch.WaitAsync(
                TimeSpan.FromSeconds(2));
            Require(
                sendStarts == deviceCount,
                "16대 전체 STOP 전송이 8-slot gate를 통과하지 못했습니다.");

            foreach ((
                Device device,
                CancellationTokenSource cancellation,
                long recoveryEpoch)
                in freshManualRecoveries)
            {
                Require(
                    !cancellation
                        .IsCancellationRequested &&
                    epochs.IsCurrent(
                        device,
                        recoveryEpoch) &&
                    epochs.IsManualRecoveryCurrent(
                        device,
                        cancellation.Token,
                        recoveryEpoch),
                    "STOP 선제 fence 뒤 등록된 새 수동 복구가 개별 전송에서 다시 무효화됐습니다.");
            }
        }
        finally
        {
            releaseSends.TrySetResult(true);
            await batch.WaitAsync(
                TimeSpan.FromSeconds(2));

            foreach ((
                Device device,
                CancellationTokenSource cancellation,
                long _)
                in freshManualRecoveries)
            {
                epochs.ReleaseManualRecovery(
                    device,
                    cancellation);
                cancellation.Dispose();
            }

            foreach (CancellationTokenSource cancellation
                     in staleStaggerCancellations)
            {
                cancellation.Dispose();
            }
        }
    }

    private static Task StaleDiscoverySequenceIsRejected()
    {
        long acceptedSequence = 2;
        string appliedHost =
            "192.168.60.2";

        if (AgentStatusSequencePolicy.TryAdvance(
                ref acceptedSequence,
                candidateSequence: 1))
        {
            appliedHost =
                "192.168.60.1";
        }

        Require(
            acceptedSequence == 2 &&
            appliedHost ==
                "192.168.60.2",
            "오래된 discovery sequence가 상태 적용을 변경했습니다.");
        return Task.CompletedTask;
    }

    private static Task PreStopDelayedRunningResultIsRejected()
    {
        var device = new Device
        {
            AgentDeviceId =
                "PRESTOPRUNNING001",
            AgentHost = "192.168.61.5",
            AgentStatusPort = 18080,
            RtspUrl =
                "rtsp://192.168.61.5:8554/live/1",
            StreamState = "STOPPED"
        };
        var epochs =
            new RtspRecoveryEpochTracker();
        long requestEpoch =
            epochs.Capture(device);
        const long discoveryGeneration = 7;
        const long delayedSequence = 12;
        int staggeredStarts = 0;

        epochs.Invalidate(device);
        if (AgentRtspRecoveryPolicy
                .IsRequestContextCurrent(
                    requestEpoch,
                    epochs.Capture(device),
                    discoveryGeneration,
                    discoveryGeneration,
                    isCancellationRequested: false) &&
            epochs.TryAcceptStatusSequence(
                device,
                requestEpoch,
                delayedSequence))
        {
            device.StreamState = "RUNNING";
            staggeredStarts++;
        }

        Require(
            string.Equals(
                device.StreamState,
                "STOPPED",
                StringComparison.Ordinal) &&
            staggeredStarts == 0,
            "STOP 전 RUNNING 응답이 STOP 상태를 덮어쓰고 지연 시작을 등록했습니다.");

        long freshManualEpoch =
            epochs.Capture(device);
        Require(
            AgentRtspRecoveryPolicy
                .IsRequestContextCurrent(
                    freshManualEpoch,
                    epochs.Capture(device),
                    discoveryGeneration + 1,
                    discoveryGeneration + 1,
                    isCancellationRequested: false) &&
            epochs.TryAcceptStatusSequence(
                device,
                freshManualEpoch,
                delayedSequence + 1),
            "STOP 뒤 새로 발급한 수동 요청이 적용되지 않았습니다.");
        device.StreamState = "RUNNING";
        Require(
            !epochs.TryAcceptStatusSequence(
                device,
                freshManualEpoch,
                delayedSequence),
            "최신 수동 결과 뒤 이전 sequence가 다시 적용됐습니다.");
        return Task.CompletedTask;
    }

    private static Task StaleUrlChangeResultIsRejected()
    {
        var device = new Device
        {
            AgentDeviceId =
                "STALEURLCHANGE01",
            AgentHost = "192.168.62.8",
            AgentStatusPort = 18080,
            RtspUrl =
                "rtsp://192.168.62.8:8554/live/old",
            StreamState = "STOPPED"
        };
        const string delayedUrl =
            "rtsp://192.168.62.8:8554/live/new";
        var epochs =
            new RtspRecoveryEpochTracker();
        long requestEpoch =
            epochs.Capture(device);
        const long discoveryGeneration = 20;
        int forceRecreateCommands = 0;

        epochs.Invalidate(device);
        if (AgentRtspRecoveryPolicy
                .IsRequestContextCurrent(
                    requestEpoch,
                    epochs.Capture(device),
                    discoveryGeneration,
                    discoveryGeneration,
                    isCancellationRequested: false) &&
            epochs.TryAcceptStatusSequence(
                device,
                requestEpoch,
                candidateSequence: 4))
        {
            device.RtspUrl = delayedUrl;
            forceRecreateCommands++;
        }

        Require(
            string.Equals(
                device.RtspUrl,
                "rtsp://192.168.62.8:8554/live/old",
                StringComparison.Ordinal) &&
            forceRecreateCommands == 0,
            "STOP 전 지연 URL 변경 결과가 Device URL을 바꾸거나 ForceRecreate를 요청했습니다.");
        return Task.CompletedTask;
    }

    private static Task StaggeredStartDoesNotMintEpoch()
    {
        var device = new Device
        {
            AgentDeviceId =
                "NOMINTSTAGGER001",
            AgentHost = "192.168.63.3",
            AgentStatusPort = 18080,
            RtspUrl =
                "rtsp://192.168.63.3:8554/live/1",
            StreamState = "RUNNING"
        };
        var epochs =
            new RtspRecoveryEpochTracker();
        long issuedEpoch =
            epochs.Capture(device);
        using var originalCancellation =
            new CancellationTokenSource();
        Require(
            epochs.TryRegisterStaggeredStart(
                device,
                originalCancellation,
                issuedEpoch),
            "요청 시점 epoch의 지연 시작 등록에 실패했습니다.");

        epochs.Invalidate(device);
        long stopEpoch =
            epochs.Capture(device);
        using var staleCancellation =
            new CancellationTokenSource();
        Require(
            !epochs.TryRegisterStaggeredStart(
                device,
                staleCancellation,
                issuedEpoch) &&
            epochs.Capture(device) == stopEpoch,
            "오래된 지연 시작이 현재 epoch로 재등록되거나 epoch를 새로 발급했습니다.");

        using var freshCancellation =
            new CancellationTokenSource();
        Require(
            epochs.TryRegisterStaggeredStart(
                device,
                freshCancellation,
                stopEpoch),
            "STOP 뒤 새 epoch에서 명시적으로 발급한 지연 시작이 거절됐습니다.");
        return Task.CompletedTask;
    }

    private static Task PowerObservationValidityPolicy()
    {
        var legacy = new QuestAgentInfo
        {
            Interactive = false,
            DeviceIdle = true
        };
        legacy.ReportedFields.UnionWith(
            ["interactive", "deviceIdle"]);
        Require(
            AgentHealthObservationPolicy
                .EvaluatePower(legacy) ==
                    AgentPowerObservation.IdleEstimate,
            "구버전 power 필드 호환 판정이 바뀌었습니다.");

        var unknown = new QuestAgentInfo
        {
            Interactive = false,
            DeviceIdle = true,
            PowerSampleValid = false,
            PowerSampleAgeMs = 0
        };
        unknown.ReportedFields.UnionWith(
            ["interactive", "deviceIdle", "powerSampleValid", "powerSampleAgeMs"]);
        Require(
            AgentHealthObservationPolicy
                .EvaluatePower(unknown) ==
                    AgentPowerObservation.Unknown,
            "invalid power sample이 절전으로 확정됐습니다.");

        unknown.PowerSampleValid = true;
        unknown.PowerSampleAgeMs = 31_000;
        Require(
            AgentHealthObservationPolicy
                .EvaluatePower(unknown) ==
                    AgentPowerObservation.Stale,
            "오래된 power sample이 현재 상태로 인정됐습니다.");

        unknown.PowerSampleAgeMs = 1_000;
        Require(
            AgentHealthObservationPolicy
                .EvaluatePower(unknown) ==
                    AgentPowerObservation.IdleEstimate,
            "유효한 최근 power sample의 절전 추정이 누락됐습니다.");
        return Task.CompletedTask;
    }

    private static Task BatteryObservationPolicy()
    {
        var status = new QuestAgentInfo
        {
            Battery = 54,
            BatterySampleValid = true,
            BatterySampleAgeMs = 1_000,
            BatteryTrend =
                JsonSerializer.Deserialize<JsonElement>(
                    """
                    {
                      "state":"UNCHARGING",
                      "sampleCount":12,
                      "durationMs":900000,
                      "levelChange":-10,
                      "estimatedTimeToBoundaryMs":5400000
                    }
                    """)
        };
        status.ReportedFields.Add("battery");
        Require(
            AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    out string warning) &&
            warning.Contains(
                "54%",
                StringComparison.Ordinal),
            "충분한 배터리 추세의 경고가 생성되지 않았습니다.");

        status.BatteryTrend =
            JsonSerializer.Deserialize<JsonElement>(
                """
                {
                  "state":"UNCHARGING",
                  "sampleCount":2,
                  "durationMs":60000,
                  "levelChange":-1,
                  "estimatedTimeToBoundaryMs":1800000
                }
                """);
        Require(
            !AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    out _),
            "표본 부족 배터리 추세가 경고로 인정됐습니다.");

        status.BatteryTrend =
            JsonSerializer.Deserialize<JsonElement>(
                """
                {
                  "state":"UNCHARGING",
                  "sampleCount":12,
                  "durationMs":900000,
                  "levelChange":-10,
                  "estimatedTimeToBoundaryMs":5400000
                }
                """);
        status.BatterySampleAgeMs = 31_000;
        Require(
            !AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    out _),
            "오래된 battery sample이 경고로 인정됐습니다.");
        return Task.CompletedTask;
    }

    private static Task OldRecoveryThenLatestUrlWins()
    {
        const string operationKey =
            "AAAAAAAAAAAAAAAA";
        var slot =
            new RtspRecoveryPendingSlot<
                AgentRtspRecoveryTarget>();
        var oldTarget =
            new AgentRtspRecoveryTarget(
                operationKey,
                "192.168.10.5",
                18080,
                "rtsp://192.168.10.5:8554/live/old",
                3,
                7);
        var latestTarget =
            new AgentRtspRecoveryTarget(
                operationKey,
                "192.168.10.5",
                18080,
                "rtsp://192.168.10.5:8554/live/latest",
                3,
                8);

        Require(
            slot.TrySubmitOrReplace(
                operationKey,
                oldTarget,
                out AgentRtspRecoveryTarget? superseded) &&
            superseded == null,
            "첫 복구 요청이 실행 슬롯을 획득하지 못했습니다.");
        Require(
            !slot.TrySubmitOrReplace(
                operationKey,
                latestTarget,
                out superseded) &&
            superseded == null,
            "진행 중 복구 뒤 최신 요청이 대기되지 않았습니다.");
        Require(
            !AgentRtspRecoveryPolicy.IsTargetCurrent(
                oldTarget,
                latestTarget),
            "이전 URL/네트워크 revision이 현재 대상으로 인정됐습니다.");
        Require(
            AgentRtspRecoveryPolicy.IsTargetCurrent(
                latestTarget,
                latestTarget),
            "최신 URL/네트워크 revision 대상이 거절됐습니다.");
        Require(
            slot.Complete(
                operationKey,
                out AgentRtspRecoveryTarget? next) &&
            ReferenceEquals(next, latestTarget),
            "이전 복구 완료 뒤 최신 URL 요청이 배출되지 않았습니다.");
        Require(
            slot.PendingCount == 0 &&
            slot.Complete(
                operationKey,
                out next) &&
            next == null &&
            !slot.IsActive(operationKey),
            "최신 URL 요청이 한 번 이상 배출되거나 슬롯이 해제되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static async Task DelayedForceStopInvalidatesPending()
    {
        const string operationKey =
            "BBBBBBBBBBBBBBBB";
        var slot =
            new RtspRecoveryPendingSlot<
                AgentRtspRecoveryTarget>();
        var forceTarget =
            new AgentRtspRecoveryTarget(
                operationKey,
                "192.168.20.8",
                18080,
                "rtsp://192.168.20.8:8554/live/1",
                5,
                11);
        var pendingTarget = forceTarget with
        {
            NetworkRevision = 12
        };

        Require(
            slot.TrySubmitOrReplace(
                operationKey,
                forceTarget,
                out _),
            "ForceRecreate가 실행 슬롯을 시작하지 못했습니다.");
        Require(
            !slot.TrySubmitOrReplace(
                operationKey,
                pendingTarget,
                out _),
            "지연 ForceRecreate 뒤 요청이 대기되지 않았습니다.");
        Require(
            !AgentRtspRecoveryPolicy.IsStartAllowed(
                "STOPPED",
                managementNetworkAvailable: true,
                managementIpv4: "192.168.20.8",
                rtspUrl: forceTarget.RtspUrl,
                requireRunning: true),
            "STOP 이후 지연 Force 재시작이 허용됐습니다.");
        Require(
            ReferenceEquals(
                slot.Invalidate(operationKey),
                pendingTarget),
            "STOP이 대기 중 복구 요청을 제거하지 않았습니다.");
        Require(
            !slot.IsActive(operationKey) &&
            !slot.Complete(
                operationKey,
                out AgentRtspRecoveryTarget? next) &&
            next == null,
            "STOP 후 활성 또는 대기 Force가 다시 배출됐습니다.");

        var device = new Device
        {
            AgentDeviceId = operationKey,
            AgentHost = "192.168.20.8",
            AgentStatusPort = 18080
        };
        var epochs = new RtspRecoveryEpochTracker();
        using var recoveryCancellation =
            new CancellationTokenSource();
        Require(
            epochs.TryRegisterManualRecovery(
                device,
                recoveryCancellation,
                out long recoveryEpoch),
            "대기 중 수동 복구가 기기별 등록에 실패했습니다.");

        using var recoveryGate = new SemaphoreSlim(0, 1);
        var waiting =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        int restartCommands = 0;
        bool recoveryCancelled = false;
        Task queuedRecovery = Task.Run(async () =>
        {
            waiting.TrySetResult(true);
            try
            {
                await recoveryGate.WaitAsync(
                    recoveryCancellation.Token);
                epochs.ThrowIfManualRecoveryInvalid(
                    device,
                    recoveryCancellation.Token,
                    recoveryEpoch);
                Interlocked.Increment(ref restartCommands);
            }
            catch (OperationCanceledException)
                when (recoveryCancellation
                    .IsCancellationRequested)
            {
                recoveryCancelled = true;
            }
        });

        await waiting.Task.WaitAsync(
            TimeSpan.FromSeconds(2));
        epochs.Invalidate(device);
        await queuedRecovery.WaitAsync(
            TimeSpan.FromSeconds(2));
        Require(
            recoveryCancellation.IsCancellationRequested &&
            recoveryCancelled &&
            restartCommands == 0,
            "대기 중 수동 복구가 STOP 뒤 RestartCapture를 실행했습니다.");
    }

    private static async Task StopDuringForceDelayInvalidatesActiveRecovery()
    {
        const string operationKey =
            "STOPDURING7000000";
        var device = new Device
        {
            AgentDeviceId = operationKey,
            AgentHost = "192.168.40.5",
            AgentStatusPort = 18080,
            RtspUrl =
                "rtsp://192.168.40.5:8554/live/1",
            StreamState = "RUNNING"
        };
        var epochs = new RtspRecoveryEpochTracker();
        var slot =
            new RtspRecoveryPendingSlot<AgentRtspRecoveryTarget>();
        var force =
            new AgentRtspRecoveryTarget(
                operationKey,
                device.AgentHost,
                device.AgentStatusPort,
                device.RtspUrl,
                4,
                9);
        long forceEpoch =
            epochs.Capture(device);

        Require(
            slot.TrySubmitOrReplace(
                operationKey,
                force,
                out _),
            "ForceRecreate 활성 단계가 등록되지 않았습니다.");
        Require(
            epochs.IsCurrent(device, forceEpoch),
            "ForceRecreate 시작 epoch가 현재가 아닙니다.");

        using var recoveryCancellation =
            new CancellationTokenSource();
        Require(
            epochs.TryRegisterManualRecovery(
                device,
                recoveryCancellation,
                out long manualRecoveryEpoch) &&
            manualRecoveryEpoch == forceEpoch,
            "수동 복구가 현재 기기 epoch에 등록되지 않았습니다.");
        var statusReceived =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var continueAfterStatus =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        int restartCommands = 0;
        bool recoveryCancelled = false;
        Task manualRecovery = Task.Run(async () =>
        {
            statusReceived.TrySetResult(true);
            await continueAfterStatus.Task;
            try
            {
                epochs.ThrowIfManualRecoveryInvalid(
                    device,
                    recoveryCancellation.Token,
                    manualRecoveryEpoch);
                Interlocked.Increment(ref restartCommands);
            }
            catch (OperationCanceledException)
                when (recoveryCancellation
                    .IsCancellationRequested)
            {
                recoveryCancelled = true;
            }
        });

        await statusReceived.Task.WaitAsync(
            TimeSpan.FromSeconds(2));
        epochs.Invalidate(device);
        continueAfterStatus.TrySetResult(true);
        await manualRecovery.WaitAsync(
            TimeSpan.FromSeconds(2));
        IReadOnlyList<AgentRtspRecoveryTarget> invalidated =
            slot.InvalidateWhere(
                target =>
                    ReferenceEquals(
                        target,
                        force));
        bool mayStartAfterDelay =
            AgentRtspRecoveryPolicy.IsEpochCurrent(
                forceEpoch,
                epochs.Capture(device)) &&
            slot.IsActive(operationKey);

        Require(
            invalidated.Count == 1 &&
            ReferenceEquals(invalidated[0], force) &&
            !slot.IsActive(operationKey),
            "STOP이 700ms 대기 중 Force 활성 슬롯을 무효화하지 않았습니다.");
        Require(
            !mayStartAfterDelay,
            "STOP 뒤 오래된 Force가 700ms 경과 시 재시작될 수 있습니다.");
        Require(
            recoveryCancellation.IsCancellationRequested &&
            recoveryCancelled &&
            restartCommands == 0,
            "상태 조회 뒤 STOP가 명령 직전 복구를 차단하지 못했습니다.");
    }

    private static Task RecoveryDownMarkerSurvivesCooldown()
    {
        Require(
            !AgentRtspRecoveryPolicy
                .ShouldConsumeDownMarker(
                    cooldownPassed: false,
                    restartCompleted: false),
            "쿨다운 전 down marker가 소진됐습니다.");
        Require(
            !AgentRtspRecoveryPolicy
                .ShouldConsumeDownMarker(
                    cooldownPassed: true,
                    restartCompleted: false),
            "지연된 복구의 down marker가 소진됐습니다.");
        Require(
            AgentRtspRecoveryPolicy
                .ShouldConsumeDownMarker(
                    cooldownPassed: true,
                    restartCompleted: true),
            "완료된 복구 뒤 down marker가 유지됐습니다.");
        return Task.CompletedTask;
    }

    private static Task BatteryFreshnessAndPriority()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-01-02T00:00:00+00:00");
        var status = new QuestAgentInfo
        {
            Battery = 18,
            BatterySampleValid = true,
            BatterySampleAgeMs = 1_000,
            BatteryTrend =
                JsonSerializer.Deserialize<JsonElement>(
                    """
                    {
                      "state":"UNCHARGING",
                      "sampleCount":20,
                      "durationMs":1200000,
                      "estimatedTimeToBoundaryMs":4800000
                    }
                    """)
        };
        status.ReportedFields.Add("battery");
        Require(
            AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    statusSuccessful: true,
                    statusReceivedAtUtc: now,
                    now,
                    out string warning) &&
            warning.Contains(
                "18%",
                StringComparison.Ordinal),
            "성공한 최신 배터리 상태가 경고로 표시되지 않았습니다.");
        Require(
            !AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    statusSuccessful: false,
                    statusReceivedAtUtc: now,
                    now,
                    out _),
            "실패한 상태 조회의 이전 배터리 경고가 유지됐습니다.");
        Require(
            !AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    statusSuccessful: true,
                    statusReceivedAtUtc:
                        now.Subtract(TimeSpan.FromSeconds(31)),
                    now,
                    out _),
            "30초가 지난 성공 상태가 최신 배터리 경고로 인정됐습니다.");
        status.BatterySampleAgeMs = 11_000;
        Require(
            !AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    status,
                    statusSuccessful: true,
                    statusReceivedAtUtc:
                        now.Subtract(TimeSpan.FromSeconds(20)),
                    now,
                    out _),
            "응답 시점 sample age와 경과를 합친 총 수명이 30초를 넘는데 " +
            "최신 배터리 경고로 인정됐습니다.");
        status.BatterySampleAgeMs = 1_000;

        var device = new Device
        {
            Status = "Connected",
            LastAgentStatus = status
        };
        device.ApplyConnectionDiagnostic(
            new ConnectionDiagnosticSnapshot
            {
                StatusSource = "Agent",
                LastStatusResponseUtc =
                    DateTimeOffset.UtcNow,
                IsVisible = false
            });
        Require(
            device.HasBatteryWarning &&
            device.ConnectionStatusText.Contains(
                "18%",
                StringComparison.Ordinal),
            "Connected 타일에서 최신 배터리 경고가 노출되지 않았습니다.");

        device.ApplyConnectionDiagnostic(
            new ConnectionDiagnosticSnapshot
            {
                Code = "MQ-AGENT-003",
                Title = "기기 관리 앱 확인 필요",
                StatusSource = "HttpStatusError",
                IsVisible = true,
                LastStatusResponseUtc =
                    now.Subtract(TimeSpan.FromSeconds(2))
            });
        Require(
            !device.HasBatteryWarning &&
            device.ConnectionStatusText ==
                "기기 관리 앱 확인 필요",
            "진단/연결 상태보다 오래된 배터리 경고가 우선했습니다.");

        device.ApplyConnectionDiagnostic(
            new ConnectionDiagnosticSnapshot
            {
                StatusSource = "Agent",
                LastStatusResponseUtc =
                    DateTimeOffset.UtcNow
            });
        device.Status = "Unstable";
        Require(
            !device.HasBatteryWarning &&
            device.ConnectionStatusText == "응답 지연",
            "연결성 상태보다 배터리 경고가 우선했습니다.");
        device.Status = "Connected";
        device.IdentityPendingMessage =
            "고유 ID 확인 대기";
        Require(
            !device.HasBatteryWarning &&
            device.ConnectionStatusText ==
                "고유 ID 확인 대기",
            "기기 identity 상태보다 배터리 경고가 우선했습니다.");
        return Task.CompletedTask;
    }

    private static Task InvalidBatterySampleIsAtomic()
    {
        var device = new Device
        {
            BatteryLevel = 82,
            IsCharging = true,
            ChargingStatus = "Charging"
        };
        var invalid = new QuestAgentInfo
        {
            Battery = -1,
            BatterySampleValid = false,
            IsCharging = false,
            ChargingStatus = "Unknown"
        };
        invalid.ReportedFields.UnionWith(
            [
                "battery",
                "isCharging",
                "chargingStatus",
                "batterySampleValid"
            ]);

        device.ApplyBatteryStatus(invalid);

        Require(
            device.BatteryLevel == 82 &&
            device.IsCharging &&
            device.ChargingStatus ==
                "Charging",
            "invalid 배터리 sample이 마지막 정상 충전 상태를 " +
            "덮어썼습니다.");

        var invalidValidity = new QuestAgentInfo
        {
            Battery = 91,
            BatterySampleValid = false,
            IsCharging = false,
            ChargingStatus = "Discharging"
        };
        invalidValidity.ReportedFields.UnionWith(
            [
                "battery",
                "isCharging",
                "chargingStatus",
                "batterySampleValid"
            ]);

        device.ApplyBatteryStatus(invalidValidity);

        Require(
            device.BatteryLevel == 82 &&
            device.IsCharging &&
            device.ChargingStatus ==
                "Charging",
            "validity=false 배터리 sample의 부분 필드가 직접 적용됐습니다.");
        return Task.CompletedTask;
    }

    private static Task FailedStatusSequenceBlocksOlderSuccess()
    {
        long sequence = 0;
        Require(
            AgentStatusSequencePolicy.TryAdvance(
                ref sequence,
                candidateSequence: 2),
            "최신 실패 sequence가 적용되지 않았습니다.");
        Require(
            !AgentStatusSequencePolicy.TryAdvance(
                ref sequence,
                candidateSequence: 1) &&
            sequence == 2,
            "최신 실패 뒤 이전 성공 응답이 적용됐습니다.");
        return Task.CompletedTask;
    }

    private static Task RecoveryPendingIsLatestWins()
    {
        const string operationKey =
            "CCCCCCCCCCCCCCCC";
        var slot =
            new RtspRecoveryPendingSlot<
                AgentRtspRecoveryTarget>();
        var first =
            new AgentRtspRecoveryTarget(
                operationKey,
                "192.168.30.9",
                18080,
                "rtsp://192.168.30.9:8554/live/a",
                1,
                1);
        var second = first with
        {
            RtspUrl =
                "rtsp://192.168.30.9:8554/live/b",
            NetworkRevision = 2
        };
        var third = first with
        {
            RtspUrl =
                "rtsp://192.168.30.9:8554/live/c",
            NetworkRevision = 3
        };

        Require(
            slot.TrySubmitOrReplace(
                operationKey,
                first,
                out _),
            "A 요청이 실행 슬롯을 시작하지 못했습니다.");
        Require(
            !slot.TrySubmitOrReplace(
                operationKey,
                second,
                out AgentRtspRecoveryTarget? superseded) &&
            superseded == null,
            "B 요청이 최초 대기 슬롯에 저장되지 않았습니다.");
        Require(
            !slot.TrySubmitOrReplace(
                operationKey,
                third,
                out superseded) &&
            ReferenceEquals(superseded, second),
            "C 요청이 B 대기 슬롯을 교체하지 않았습니다.");
        Require(
            slot.PendingCount == 1 &&
            slot.Complete(
                operationKey,
                out AgentRtspRecoveryTarget? next) &&
            ReferenceEquals(next, third),
            "A 완료 뒤 B가 아니라 C가 한 번 배출되지 않았습니다.");
        Require(
            slot.Complete(
                operationKey,
                out next) &&
            next == null &&
            !slot.IsActive(operationKey),
            "C 실행 뒤 복구 슬롯이 정확히 한 번 해제되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task RtspQualityObservationHysteresis()
    {
        RtspQualityMetric healthy =
            new() { IsValid = true, Healthy = true };
        RtspQualityMetric degraded =
            new() { IsValid = true, Healthy = false };
        Require(
            RtspQualityObservationPolicy
                .EvaluateCorroboratedEvidence(
                    [healthy, new RtspQualityMetric()]) ==
                null,
            "단일 신호가 영상 품질 판정으로 인정됐습니다.");
        Require(
            RtspQualityObservationPolicy
                .EvaluateCorroboratedEvidence(
                    [healthy, healthy]) == true,
            "서로 일치하는 정상 신호가 결합되지 않았습니다.");
        Require(
            RtspQualityObservationPolicy
                .EvaluateCorroboratedEvidence(
                    [degraded, degraded]) == false,
            "서로 일치하는 저하 신호가 결합되지 않았습니다.");
        Require(
            RtspQualityObservationPolicy.Advance(
                RtspQualityObservationState.OBSERVING,
                true,
                consecutiveHealthy: 2,
                consecutiveDegraded: 0) ==
                RtspQualityObservationState.HEALTHY,
            "정상 hysteresis 기준에서 HEALTHY로 전환되지 않았습니다.");
        Require(
            RtspQualityObservationPolicy.Advance(
                RtspQualityObservationState.HEALTHY,
                false,
                consecutiveHealthy: 0,
                consecutiveDegraded: 1) ==
                RtspQualityObservationState.OBSERVING,
            "단회 저하가 즉시 DEGRADED로 전환됐습니다.");
        Require(
            RtspQualityObservationPolicy.Advance(
                RtspQualityObservationState.OBSERVING,
                false,
                consecutiveHealthy: 0,
                consecutiveDegraded: 3) ==
                RtspQualityObservationState.DEGRADED,
            "연속 저하 hysteresis 기준에서 DEGRADED로 전환되지 않았습니다.");
        Require(
            RtspQualityObservationPolicy.Advance(
                RtspQualityObservationState.DEGRADED,
                true,
                consecutiveHealthy: 1,
                consecutiveDegraded: 0) ==
                RtspQualityObservationState.RECOVERING,
            "저하 뒤 정상 신호가 RECOVERING으로 전환되지 않았습니다.");
        Require(
            RtspQualityObservationPolicy.Advance(
                RtspQualityObservationState.RECOVERING,
                true,
                consecutiveHealthy: 3,
                consecutiveDegraded: 0) ==
                RtspQualityObservationState.HEALTHY,
            "복구 hysteresis 기준에서 HEALTHY로 전환되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task RtspQualityObservationFreshness()
    {
        using var manager = new RtspQualityManager();
        RtspQualityManager.QualityLevel quality =
            manager.RegisterStream("quality-test", 1);
        DateTimeOffset start =
            DateTimeOffset.Parse(
                "2026-01-01T00:00:00+00:00");

        manager.RecordQualityObservation(
            "quality-test",
            new RtspQualityObservationSample
            {
                SampledAtUtc = start,
                AgentResponseElapsedMilliseconds = 20,
                EncodedFrameCount = 100,
                DecodedVideoBlocks = 100,
                DisplayedPictures = 100,
                BufferingEventCount = 0,
                PcTimingMilliseconds = 20
            });
        RtspQualityObservation healthy =
            manager.RecordQualityObservation(
                "quality-test",
                new RtspQualityObservationSample
                {
                    SampledAtUtc =
                        start.AddMilliseconds(500),
                    AgentResponseElapsedMilliseconds = 20,
                    EncodedFrameCount = 115,
                    DecodedVideoBlocks = 115,
                    DisplayedPictures = 115,
                    BufferingEventCount = 0,
                    PcTimingMilliseconds = 20
                });
        Require(
            healthy.State ==
                RtspQualityObservationState.HEALTHY &&
            healthy.IsValid &&
            healthy.ConsecutiveSamples >= 2,
            "다중 정상 신호가 2회 연속 판정되지 않았습니다.");
        Require(
            healthy.AgentResponse.IsValid &&
            healthy.FrameProgress.IsValid &&
            healthy.DecodedDisplayed.IsValid &&
            healthy.Buffering.IsValid &&
            healthy.PcTiming.IsValid,
            "정상 관측의 metric validity가 누락됐습니다.");
        Require(
            manager.GetCurrentQuality("quality-test") ==
                quality,
            "관측 sample이 기존 quality 값을 자동 변경했습니다.");

        RtspQualityObservation stale =
            manager.GetQualityObservation(
                "quality-test",
                start.AddSeconds(20));
        Require(
            stale.State ==
                RtspQualityObservationState.UNKNOWN &&
            !stale.IsValid &&
            stale.AgeMilliseconds >= 19_000 &&
            stale.Reason == "ObservationStale",
            "오래된 관측이 UNKNOWN으로 무효화되지 않았습니다.");
        Require(
            stale.AgentResponse.AgeMilliseconds >= 19_000 &&
            !stale.AgentResponse.IsValid &&
            stale.AgentResponse.Reason == "Stale",
            "metric age/reason가 최신 상태로 유지됐습니다.");
        return Task.CompletedTask;
    }

    private static Task RtspQualityProductionFeedPolicyMapping()
    {
        DateTimeOffset now =
            DateTimeOffset.Parse(
                "2026-01-03T00:00:05+00:00");
        var input =
            new RtspQualityProductionSampleInput
            {
                StatusSource = "Agent",
                StatusUpdatedAtUtc =
                    now.Subtract(
                        TimeSpan.FromMilliseconds(250)),
                AgentResponseElapsedMilliseconds = 35,
                EncodedFrameCount = 120,
                StatisticsUpdatedAtUtc =
                    now.UtcDateTime.Subtract(
                        TimeSpan.FromMilliseconds(400)),
                DecodedVideoBlocks = 118,
                DisplayedPictures = 117,
                BufferingEventCount = 2,
                SampledAtUtc = now
            };

        Require(
            RtspQualityProductionFeedPolicy
                .TryCreateSample(
                    input,
                    out RtspQualityObservationSample?
                        sample) &&
            sample != null &&
            sample.AgentResponseElapsedMilliseconds == 35 &&
            sample.EncodedFrameCount == 120 &&
            sample.DecodedVideoBlocks == 118 &&
            sample.DisplayedPictures == 117 &&
            sample.BufferingEventCount == 2 &&
            sample.PcTimingMilliseconds == 400,
            "생산 quality timer 값과 업데이트 시각이 그대로 feed되지 않았습니다.");
        using var manager = new RtspQualityManager();
        manager.RegisterStream(
            "production-quality",
            1);
        RtspQualityObservation observation =
            manager.RecordQualityObservation(
                "production-quality",
                sample!);
        Require(
            observation.Reason != "StreamNotRegistered" &&
            observation.AgeMilliseconds == 0,
            "생산 quality sample이 등록된 스트림에 기록되지 않았습니다.");
        Require(
            !RtspQualityProductionFeedPolicy
                .TryCreateSample(
                    new RtspQualityProductionSampleInput
                    {
                        StatusSource = "ConnectionTimeout",
                        StatusUpdatedAtUtc = now,
                        StatisticsUpdatedAtUtc =
                            now.UtcDateTime,
                        SampledAtUtc = now
                    },
                    out _),
            "실패 상태 조회가 생산 quality sample로 변환됐습니다.");
        Require(
            !RtspQualityProductionFeedPolicy
                .TryCreateSample(
                    new RtspQualityProductionSampleInput
                    {
                        StatusSource = "Agent",
                        StatusUpdatedAtUtc =
                            now.Subtract(
                                TimeSpan.FromSeconds(16)),
                        StatisticsUpdatedAtUtc =
                            now.UtcDateTime,
                        SampledAtUtc = now
                    },
                    out _),
            "오래된 관리자 상태가 생산 quality sample로 변환됐습니다.");
        Require(
            !RtspQualityProductionFeedPolicy
                .TryCreateSample(
                    new RtspQualityProductionSampleInput
                    {
                        StatusSource = "Agent",
                        StatusUpdatedAtUtc = now,
                        StatisticsUpdatedAtUtc =
                            now.UtcDateTime.Subtract(
                                TimeSpan.FromSeconds(16)),
                        SampledAtUtc = now
                    },
                    out _),
            "오래된 VLC statistics가 생산 quality sample로 변환됐습니다.");
        var receivedStatus =
            new QuestAgentInfo
            {
                ReceivedAtUtc =
                    now.Subtract(
                        TimeSpan.FromSeconds(5))
            };
        Require(
            !RtspQualityProductionFeedPolicy
                .IsStatusEvidenceCurrent(
                    receivedStatus,
                    new ConnectionDiagnosticSnapshot
                    {
                        StatusSource =
                            "ConnectionTimeout",
                        LastStatusResponseUtc =
                            receivedStatus
                                .ReceivedAtUtc,
                        CollectedAtUtc =
                            now
                    },
                    now),
            "최근 응답 실패 이후 이전 상태 응답이 현재 근거로 인정됐습니다.");
        Require(
            RtspQualityProductionFeedPolicy
                .IsStatusEvidenceCurrent(
                    new QuestAgentInfo
                    {
                        ReceivedAtUtc = now
                    },
                    new ConnectionDiagnosticSnapshot
                    {
                        StatusSource =
                            "ConnectionTimeout",
                        LastStatusResponseUtc =
                            now.Subtract(
                                TimeSpan.FromSeconds(10)),
                        CollectedAtUtc =
                            now.Subtract(
                                TimeSpan.FromSeconds(1))
                    },
                    now),
            "복구 명령의 최신 직접 상태 응답이 이전 실패 진단에 덮였습니다.");
        return Task.CompletedTask;
    }

    private static Task SameIpDeviceViewModelsRemainDistinct()
    {
        var first = new Device
        {
            Ip = "127.0.0.1",
            AgentHost = "127.0.0.1",
            AgentStatusPort = 18080
        };
        var second = new Device
        {
            Ip = "127.0.0.1",
            AgentHost = "127.0.0.1",
            AgentStatusPort = 18081
        };
        int firstHash = first.GetHashCode();
        int secondHash = second.GetHashCode();
        first.AgentDeviceId = "7D44C00FADA338DB";
        second.AgentDeviceId = "DD98F3F231EFC686";
        Require(
            !first.Equals(second),
            "동일 loopback 주소의 다른 Device 인스턴스가 병합됐습니다.");
        Require(
            firstHash == first.GetHashCode() &&
            secondHash == second.GetHashCode(),
            "DeviceId 변경이 ViewModel 해시 키를 바꾸면 안 됩니다.");
        return Task.CompletedTask;
    }

    private static Task VideoReadinessEvidencePolicy()
    {
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 0,
                    DecodedVideoBlocks: 0,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 0,
                    TimeChangedCount: 20,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 1,
                    EvidenceSessionGeneration: 1)).IsReady,
            "TimeChanged 단독 신호는 성공이어야 하지 않습니다.");
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 0,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 0,
                    TimeChangedCount: 0,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 1,
                    EvidenceSessionGeneration: 1)).IsReady,
            "Vout 단독 신호는 성공이어야 하지 않습니다.");
        Require(
            VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 2,
                    DisplayedPictures: 2,
                    DemuxReadBytes: 1024,
                    TimeChangedCount: 2,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 2,
                    EvidenceSessionGeneration: 2)).IsReady,
            "native decoded/displayed 통계 증거는 성공이어야 합니다.");
        Require(
            VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 2,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 1024,
                    TimeChangedCount: 0,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 2,
                    EvidenceSessionGeneration: 2)).IsReady,
            "displayed 통계 미지원 시 디코드+Vout 복합 증거는 " +
            "성공이어야 합니다.");
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 0,
                    DecodedVideoBlocks: 2,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 1024,
                    TimeChangedCount: 0,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 2,
                    EvidenceSessionGeneration: 2)).IsReady,
            "출력 장치 없는 decoded 통계는 성공이어야 하지 않습니다.");
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: false,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 2,
                    DisplayedPictures: 2,
                    DemuxReadBytes: 1024,
                    TimeChangedCount: 2,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 2,
                    EvidenceSessionGeneration: 2)).IsReady,
            "정지된 플레이어의 누적 native 통계는 성공이어야 하지 않습니다.");
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: true,
                    VoutCount: 1,
                    DecodedVideoBlocks: 2,
                    DisplayedPictures: 2,
                    DemuxReadBytes: 1024,
                    TimeChangedCount: 2,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 2,
                    EvidenceSessionGeneration: 2)).IsReady,
            "정지(frozen) 상태의 누적 native 통계는 성공이어야 하지 않습니다.");
        Require(
            VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 0,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 0,
                    TimeChangedCount: 1,
                    SnapshotSupported: false,
                    OutputSnapshotCount: 0,
                    CurrentSessionGeneration: 3,
                    EvidenceSessionGeneration: 3)).IsReady,
            "native 통계 미지원 시 Vout+첫 재생 진행 복합 증거는 " +
            "성공이어야 합니다.");
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 0,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 2048,
                    TimeChangedCount: 5,
                    SnapshotSupported: true,
                    OutputSnapshotCount: 5,
                    CurrentSessionGeneration: 4,
                    EvidenceSessionGeneration: 3)).IsReady,
            "이전 세션 증거는 현재 세션 성공이어야 하지 않습니다.");
        Require(
            VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 1,
                    DecodedVideoBlocks: 0,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 0,
                    TimeChangedCount: 0,
                    SnapshotSupported: true,
                    OutputSnapshotCount: 1,
                    CurrentSessionGeneration: 5,
                    EvidenceSessionGeneration: 5)).IsReady,
            "동일 세션의 출력 샘플과 Vout 복합 증거는 " +
            "성공이어야 합니다.");
        Require(
            !VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying: true,
                    IsFrozen: false,
                    VoutCount: 0,
                    DecodedVideoBlocks: 0,
                    DisplayedPictures: 0,
                    DemuxReadBytes: 0,
                    TimeChangedCount: 0,
                    SnapshotSupported: true,
                    OutputSnapshotCount: 1,
                    CurrentSessionGeneration: 6,
                    EvidenceSessionGeneration: 6)).IsReady,
            "출력 샘플 없이 Vout이 없는 스냅샷 결과는 성공이어야 " +
            "하지 않습니다.");

        var staticReplayStatus =
            new QuestAgentInfo
            {
                StreamState = "RUNNING",
                ApiVersion = 7,
                CaptureServiceAlive = true,
                EncodedFrameCount = 1,
                FrameAgeMs = 15_000,
                StaticFrameReplayAgeMs = 500
            };
        staticReplayStatus.ReportedFields.UnionWith(
            [
                "streamState",
                "captureServiceAlive",
                "encodedFrameCount",
                "frameAgeMs",
                "staticFrameReplayAgeMs"
            ]);
        Require(
            !MirroringReadinessPolicy.IsCaptureHealthy(
                staticReplayStatus),
            "RTSP IDR replay만으로 encoder 프레임 정체가 " +
            "정상 캡처로 인정됐습니다.");
        return Task.CompletedTask;
    }

    private static Task InvalidDeviceIdsAreRejected()
    {
        string?[] invalid = [null, string.Empty, " ", "unknown", "1234"];
        foreach (string? value in invalid)
            Require(!AgentIdentity.IsValidDeviceId(value), value);
        return Task.CompletedTask;
    }

    private static Task LegacyUnknownIdIsRejected()
    {
        Require(
            !AgentIdentity.IsValidDeviceId(
                AgentIdentity.LegacyUnknownDeviceId),
            "unknown 기반 공통 ID는 유효하지 않아야 합니다.");
        return Task.CompletedTask;
    }

    private static Task UntrustedSerialIsRejected()
    {
        string?[] invalid =
            [null, string.Empty, "UNKNOWN", "UnknownSerial", "N/A", "192.168.0.20", "x"];
        foreach (string? value in invalid)
            Require(!AgentIdentity.IsTrustedSerial(value), value);
        return Task.CompletedTask;
    }

    private static Task SameIdFollowsIpChange()
    {
        AgentIdentityMatch match = AgentIdentity.FindMatch(
            [Snapshot("A", Id(1), "192.168.0.11")],
            Snapshot("new", Id(1), "192.168.0.55"));
        Require(
            match.Kind == AgentIdentityMatchKind.DeviceId,
            "동일 ID는 새 IP와 연결되어야 합니다.");
        Require(match.Snapshot?.Key == "A", match.Message);
        return Task.CompletedTask;
    }

    private static Task DifferentIdsExchangeIps()
    {
        AgentIdentitySnapshot[] registered =
        [
            Snapshot("A", Id(1), "192.168.0.11"),
            Snapshot("B", Id(2), "192.168.0.12")
        ];

        AgentIdentityMatch nowA = AgentIdentity.FindMatch(
            registered,
            Snapshot("new", Id(1), "192.168.0.12"));
        AgentIdentityMatch nowB = AgentIdentity.FindMatch(
            registered,
            Snapshot("new", Id(2), "192.168.0.11"));

        Require(nowA.Snapshot?.Key == "A", "IP가 바뀌어도 A는 A여야 합니다.");
        Require(nowB.Snapshot?.Key == "B", "IP가 바뀌어도 B는 B여야 합니다.");
        return Task.CompletedTask;
    }

    private static Task SameIpDoesNotMergeDifferentIds()
    {
        AgentIdentityMatch match = AgentIdentity.FindMatch(
            [Snapshot("A", Id(1), "192.168.0.11")],
            Snapshot("new", Id(2), "192.168.0.11"));
        Require(
            match.Kind == AgentIdentityMatchKind.None,
            "유효한 DeviceId가 다르면 IP가 같아도 병합할 수 없습니다.");
        return Task.CompletedTask;
    }

    private static Task DuplicateDeviceIdIsCollision()
    {
        AgentIdentityMatch match = AgentIdentity.FindMatch(
            [
                Snapshot("A", Id(1), "192.168.0.11"),
                Snapshot("B", Id(1), "192.168.0.12")
            ],
            Snapshot("new", Id(1), "192.168.0.13"));
        Require(
            match.Kind == AgentIdentityMatchKind.Collision,
            "동일 ID 중복은 충돌이어야 합니다.");
        return Task.CompletedTask;
    }

    private static Task TemporaryIdentityPromotesToValidId()
    {
        AgentIdentityMatch match = AgentIdentity.FindMatch(
            [
                Snapshot(
                    "waiting",
                    AgentIdentity.LegacyUnknownDeviceId,
                    "192.168.0.11",
                    allowHostPromotion: true)
            ],
            Snapshot(
                "new",
                Id(1),
                "192.168.0.11"));

        Require(
            match.Kind ==
                AgentIdentityMatchKind.TemporaryHost &&
            match.Snapshot?.Key == "waiting",
            "유효 DeviceId가 확인된 Agent가 임시 대기 기기로 승격되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task LateResponseDoesNotMergeByIp()
    {
        AgentIdentityMatch match = AgentIdentity.FindMatch(
            [
                Snapshot("old", Id(1), "192.168.0.11"),
                Snapshot("new", Id(2), "192.168.0.12")
            ],
            Snapshot("late", Id(2), "192.168.0.11"));

        Require(
            match.Snapshot?.Key == "new",
            "늦은 응답은 기존 IP 소유자가 아니라 실제 DeviceId 소유자에 연결되어야 합니다.");
        return Task.CompletedTask;
    }

    private static async Task FirstAndSequentialNameChanges()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "01", 1, false, "SERIAL-0001", "192.168.0.11",
                "FIRST_REGISTRATION", "Agent");
            store.ObserveAgentName(
                Id(1), "05", 2, false, null, null,
                "AGENT_CHANGE", "Agent");
            store.ObserveAgentName(
                Id(1), "A-05", 3, false, null, null,
                "AGENT_CHANGE", "Agent");
            await store.FlushAsync();

            AgentRegistrationRecord record = store.Find(Id(1))!;
            Require(record.LastGoodUserId == "A-05", "마지막 정상 ID 불일치");
            Require(record.History.Count == 3, "변경 이력 3건이 필요합니다.");
        });
    }

    private static async Task RepeatedNameHasNoHistory()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "A-05", 5, false, null, null, "CHANGE", "Agent");
            store.ObserveAgentName(
                Id(1), "A-05", 6, false, null, null, "REPEAT", "Agent");
            Require(
                store.GetHistory(Id(1)).Count == 1,
                "동일 값 반복은 이력을 만들면 안 됩니다.");
            await store.FlushAsync();
        });
    }

    private static async Task InvalidNamePreservesLastGood()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "A-05", 4, false, null, null, "CHANGE", "Agent");
            store.ObserveAgentName(
                Id(1), string.Empty, 5, false, null, null,
                "TRANSIENT_EMPTY", "Agent");
            store.ObserveAgentName(
                Id(1), $"Quest3_{new string(Id(1).TakeLast(4).ToArray())}", 6, false,
                null, null, "DEFAULT", "Agent");

            AgentRegistrationRecord record = store.Find(Id(1))!;
            Require(record.LastGoodUserId == "A-05", "정상 ID가 덮어써졌습니다.");
            Require(record.History.Count == 1, "임시 값이 이력에 기록됐습니다.");
            Require(
                store.TryGetAutoRestoreName(
                    Id(1),
                    false,
                    out string restore) &&
                restore == "A-05",
                "마지막 정상 ID 자동 복원 후보가 없습니다.");
            await store.FlushAsync();
        });
    }

    private static async Task ExplicitClearPreventsRestore()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "A-05", 4, false, null, null, "CHANGE", "Agent");
            store.ObserveAgentName(
                Id(1), string.Empty, 5, true, null, null,
                "CLEAR", "Agent");

            Require(
                !store.TryGetAutoRestoreName(
                    Id(1),
                    true,
                    out _),
                "명시적 초기화는 자동 복원 대상이 아니어야 합니다.");
            AgentRegistrationRecord record = store.Find(Id(1))!;
            Require(record.LastGoodUserId == "A-05", "초기화로 정상 이력이 손실됐습니다.");
            Require(record.NameExplicitlyCleared, "초기화 tombstone이 없습니다.");
            Require(
                record.History.Last().ExplicitClear,
                "명시적 초기화 이력이 없습니다.");
            await store.FlushAsync();
        });
    }

    private static async Task AutoRestoreCreatesHistory()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "A-05", 1, false, null, null, "FIRST", "Agent");
            store.ObserveAgentName(
                Id(1), string.Empty, 2, false, null, null,
                "REINSTALL_DEFAULT", "Agent");
            store.BeginPendingNameChange(
                Id(1),
                "A-05",
                "AUTO_RESTORE_VERIFIED",
                "Auto Restore",
                true);
            store.ObserveAgentName(
                Id(1), "A-05", 3, false, null, null,
                "AUTO_RESTORE_VERIFIED", "Auto Restore");

            AgentRegistrationHistoryEntry history =
                store.GetHistory(Id(1)).First();
            Require(
                history.AutomaticRestore,
                "자동 복원 이력에 auto 플래그가 없습니다.");
            Require(
                history.PreviousUserId == string.Empty,
                "재설치 기본값에서 복원한 이전 상태가 기록되지 않았습니다.");
            Require(
                history.AgentApplied,
                "자동 복원 검증 상태가 기록되지 않았습니다.");
            await store.FlushAsync();
        });
    }

    private static async Task ManualHistoryRestoreCreatesHistory()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "05", 1, false, null, null, "CHANGE", "Agent");
            store.BeginPendingNameChange(
                Id(1), "01", "MANUAL_HISTORY_RESTORE",
                "Administrator", false);
            store.ObserveAgentName(
                Id(1), "01", 2, false, null, null,
                "AGENT", "Agent");

            AgentRegistrationHistoryEntry history =
                store.GetHistory(Id(1)).First();
            Require(history.PreviousUserId == "05", "이전 ID 이력 불일치");
            Require(history.NewUserId == "01", "복원 ID 이력 불일치");
            Require(history.Actor == "Administrator", "복원 주체 불일치");
            await store.FlushAsync();
        });
    }

    private static async Task StaleRevisionDoesNotOverwrite()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "A-05", 8, false, null, null, "NEW", "Agent");
            store.ObserveAgentName(
                Id(1), "05", 7, false, null, null, "LATE", "Agent");

            AgentRegistrationRecord record = store.Find(Id(1))!;
            Require(record.LastGoodUserId == "A-05", "늦은 revision이 덮어썼습니다.");
            Require(record.History.Count == 1, "늦은 응답 이력이 생성됐습니다.");
            await store.FlushAsync();
        });
    }

    private static async Task LegacyCacheMigrates()
    {
        string directory = TempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "agent-name-cache.json"),
                JsonSerializer.Serialize(
                    new Dictionary<string, string>
                    {
                        [$"id:{Id(1)}"] = "A-05",
                        ["host:192.168.0.11"] = "NEVER_AUTO_BIND"
                    }));

            AgentNameRecoveryStore store =
                AgentNameRecoveryStore.Load(directory);
            await store.FlushAsync();

            Require(
                store.Find(Id(1))?.LastGoodUserId == "A-05",
                "id 기반 legacy 항목이 마이그레이션되지 않았습니다.");
            Require(
                AgentIdentity.FindMatch(
                    [Snapshot("old", null, "192.168.0.11")],
                    Snapshot("new", Id(2), "192.168.0.11")).Kind ==
                AgentIdentityMatchKind.None,
                "host legacy 항목이 새 유효 ID와 병합되었습니다.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static async Task UnrevisionedLegacyDoesNotOverwrite()
    {
        await WithStoreAsync(async (store, _) =>
        {
            store.ObserveAgentName(
                Id(1), "A-05", 8, false, null, null, "NEW", "Agent");
            store.ObserveAgentName(
                Id(1), "OLD", 0, false, null, null, "LEGACY", "Agent");

            Require(
                store.Find(Id(1))?.LastGoodUserId == "A-05",
                "revision 없는 구형 응답이 최신 ID를 덮어썼습니다.");
            await store.FlushAsync();
        });
    }

    private static async Task CorruptMainFileRestoresBackup()
    {
        string directory = TempDirectory();
        try
        {
            AgentNameRecoveryStore store =
                AgentNameRecoveryStore.Load(directory);
            store.ObserveAgentName(
                Id(1), "01", 1, false, null, null, "FIRST", "Agent");
            await store.FlushAsync();
            store.ObserveAgentName(
                Id(1), "05", 2, false, null, null, "SECOND", "Agent");
            await store.FlushAsync();
            Require(store.GetBackups().Length > 0, "백업이 생성되지 않았습니다.");

            File.WriteAllText(store.RegistryFilePath, "{corrupt");
            AgentNameRecoveryStore recovered =
                AgentNameRecoveryStore.Load(directory);
            Require(
                recovered.Find(Id(1))?.LastGoodUserId == "01",
                "정상 백업에서 이전 저장 상태를 복구하지 못했습니다.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static async Task ConcurrentSavesAndSixteenDevices()
    {
        await WithStoreAsync(async (store, _) =>
        {
            var updates = Enumerable.Range(1, 16)
                .Select(async index =>
                {
                    store.ObserveAgentName(
                        Id(index),
                        $"Q-{index:D2}",
                        1,
                        false,
                        $"SERIAL-{index:D4}",
                        $"192.168.0.{index + 10}",
                        "CONCURRENT",
                        "Agent");
                    await Task.Yield();
                });
            await Task.WhenAll(updates);
            await store.FlushAsync();

            AgentRegistrationDocument document =
                store.ExportDocument();
            Require(
                document.Registrations.Count == 16,
                "16대 등록 누락");

            for (int index = 1; index <= 16; index++)
            {
                AgentIdentityMatch match =
                    AgentIdentity.FindMatch(
                        document.Registrations.Select((x, i) =>
                            Snapshot(
                                i.ToString(),
                                x.DeviceId,
                                x.LastKnownIp)),
                        Snapshot(
                            "incoming",
                            Id(index),
                            $"10.0.0.{100 + index}"));
                Require(
                    match.Snapshot != null &&
                    match.Kind == AgentIdentityMatchKind.DeviceId,
                    $"기기 {index} IP 재배치 매칭 실패");
            }
        });
    }

    private static async Task ExportImportPreservesHistory()
    {
        string sourceDirectory = TempDirectory();
        string targetDirectory = TempDirectory();
        string exportPath = Path.Combine(
            sourceDirectory,
            "registry.json");
        try
        {
            AgentNameRecoveryStore source =
                AgentNameRecoveryStore.Load(sourceDirectory);
            source.ObserveAgentName(
                Id(1), "01", 1, false, null, null, "FIRST", "Agent");
            source.ObserveAgentName(
                Id(1), "05", 2, false, null, null, "SECOND", "Agent");
            await source.ExportAsync(exportPath);

            AgentNameRecoveryStore target =
                AgentNameRecoveryStore.Load(targetDirectory);
            await target.ImportAsync(exportPath);

            Require(
                target.GetHistory(Id(1)).Count == 2,
                "내보내기/가져오기 후 이력이 유지되지 않았습니다.");
        }
        finally
        {
            Directory.Delete(sourceDirectory, true);
            Directory.Delete(targetDirectory, true);
        }
    }

    private static async Task InvalidImportIsSafe()
    {
        string directory = TempDirectory();
        string importPath = Path.Combine(
            directory,
            "bad-import.json");
        try
        {
            AgentNameRecoveryStore store =
                AgentNameRecoveryStore.Load(directory);
            store.ObserveAgentName(
                Id(1), "A-05", 1, false, null, null, "FIRST", "Agent");
            await store.FlushAsync();

            File.WriteAllText(
                importPath,
                JsonSerializer.Serialize(
                    new AgentRegistrationDocument
                    {
                        FormatVersion = 2,
                        Registrations =
                        [
                            new AgentRegistrationRecord
                            {
                                DeviceId = Id(2),
                                UserId = "05"
                            },
                            new AgentRegistrationRecord
                            {
                                DeviceId = Id(2),
                                UserId = "A-05"
                            },
                            new AgentRegistrationRecord
                            {
                                DeviceId = "unknown",
                                UserId = "BAD"
                            }
                        ]
                    }));

            AgentRegistrationImportPreview preview =
                await store.PreviewImportAsync(importPath);
            Require(preview.DeviceIdConflicts > 0, "중복 ID가 감지되지 않았습니다.");
            Require(preview.InvalidEntries > 0, "잘못된 데이터가 감지되지 않았습니다.");
            Require(
                store.Find(Id(1))?.LastGoodUserId == "A-05",
                "미리보기 중 기존 데이터가 변경됐습니다.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static async Task RestartPreservesRegistry()
    {
        string directory = TempDirectory();
        try
        {
            AgentNameRecoveryStore first =
                AgentNameRecoveryStore.Load(directory);
            first.ObserveAgentName(
                Id(1), "A-05", 7, false, null, "192.168.0.11",
                "CHANGE", "Agent");
            await first.FlushAsync();

            AgentNameRecoveryStore restarted =
                AgentNameRecoveryStore.Load(directory);
            AgentRegistrationRecord record = restarted.Find(Id(1))!;
            Require(record.LastGoodUserId == "A-05", "재시작 후 이름 손실");
            Require(record.History.Count == 1, "재시작 후 이력 손실");
            Require(record.LastKnownIp == "192.168.0.11", "재시작 후 IP 손실");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static Task GatewaylessAdapterIsIncluded()
    {
        IReadOnlyList<string> candidates =
            AgentNetworkCandidateBuilder.Build(
            [
                new AgentNetworkAdapterSnapshot
                {
                    Name = "Wi-Fi",
                    IsUp = true,
                    Type = NetworkInterfaceType.Wireless80211,
                    IPv4Address = "192.168.50.20"
                }
            ]);

        Require(
            candidates.Contains("192.168.50.21"),
            "기본 게이트웨이 없이도 같은 서브넷 Agent 주소를 탐색해야 합니다.");
        Require(
            !candidates.Contains("192.168.50.20"),
            "자신의 주소는 후보에서 제외해야 합니다.");
        return Task.CompletedTask;
    }

    private static Task VirtualAndDownAdaptersAreExcluded()
    {
        IReadOnlyList<string> candidates =
            AgentNetworkCandidateBuilder.Build(
            [
                new AgentNetworkAdapterSnapshot
                {
                    Name = "vEthernet Default Switch",
                    IsUp = true,
                    Type = NetworkInterfaceType.Ethernet,
                    IPv4Address = "10.10.10.20"
                },
                new AgentNetworkAdapterSnapshot
                {
                    Name = "Wi-Fi",
                    IsUp = false,
                    Type = NetworkInterfaceType.Wireless80211,
                    IPv4Address = "192.168.1.20"
                }
            ]);

        Require(
            candidates.Count == 0,
            "가상 또는 비활성 어댑터 후보가 생성됐습니다.");
        return Task.CompletedTask;
    }

    private static Task DuplicateAdapterCandidatesAreMerged()
    {
        IReadOnlyList<string> candidates =
            AgentNetworkCandidateBuilder.Build(
            [
                new AgentNetworkAdapterSnapshot
                {
                    Name = "Wi-Fi",
                    IsUp = true,
                    Type = NetworkInterfaceType.Wireless80211,
                    IPv4Address = "192.168.1.20"
                },
                new AgentNetworkAdapterSnapshot
                {
                    Name = "Ethernet",
                    IsUp = true,
                    Type = NetworkInterfaceType.Ethernet,
                    IPv4Address = "192.168.1.30"
                }
            ]);

        Require(
            candidates.Distinct(
                StringComparer.OrdinalIgnoreCase).Count() ==
            candidates.Count,
            "중복 후보 주소가 병합되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static Task DiscoveryBackoffAndReset()
    {
        var backoff = new AgentDiscoveryBackoff(
            new long[] { 1_000, 5_000 });
        backoff.RecordFailure("DEVICE-1", 100);
        Require(
            !backoff.ShouldAttempt("DEVICE-1", 999),
            "첫 실패 백오프 전에 재시도됐습니다.");
        Require(
            backoff.ShouldAttempt("DEVICE-1", 1_100),
            "첫 실패 백오프가 끝나도 재시도되지 않았습니다.");

        backoff.RecordFailure("DEVICE-1", 1_100);
        Require(
            !backoff.ShouldAttempt("DEVICE-1", 6_099),
            "두 번째 실패 백오프가 적용되지 않았습니다.");
        backoff.Reset();
        Require(
            backoff.ShouldAttempt("DEVICE-1", 6_099),
            "네트워크 변경 시 검색 백오프가 초기화되지 않았습니다.");
        return Task.CompletedTask;
    }

    private static async Task RegisteredDiscoveryMergesDuplicateTargets()
    {
        string deviceId = "A000000000000001";
        var backend = new MockDiscoveryBackend(
            (request, token) =>
                Task.FromResult(
                    AgentResponse(
                        deviceId,
                        request.RequestUri!.Port)));
        var delivered = new List<QuestAgentInfo>();
        var target = new RegisteredAgentTarget
        {
            DeviceId = deviceId,
            Host = "127.0.0.1",
            Port = 18080
        };
        IReadOnlyList<QuestAgentInfo> discovered =
            await AgentMdnsDiscovery
                .DiscoverAutomaticallyWithEnvironmentAsync(
                    new[] { target, target },
                    mdnsTimeoutMs: 1,
                    registeredProbeTimeoutMs: 1_000,
                    delivered.Add,
                    CancellationToken.None,
                    backend.Environment());

        Require(
            backend.RequestCount == 1,
            "동일 등록 endpoint가 중복 요청됐습니다.");
        Require(
            discovered.Count == 1 &&
            discovered[0].DeviceId == deviceId,
            "등록 Agent 응답이 병합 결과에 반영되지 않았습니다.");
        Require(
            delivered.Count == 1 &&
            delivered[0].DeviceId == deviceId,
            "등록 Agent가 전체 검색 종료 전에 전달되지 않았습니다.");
        Require(
            backend.ActiveRequests == 0,
            "등록 발견 종료 후 mock HTTP 요청이 남았습니다.");
    }

    private static async Task RegisteredRetrySelectionIsMinimal()
    {
        var adapters = new[]
        {
            new AgentNetworkAdapterSnapshot
            {
                Name = "Ethernet",
                IsUp = true,
                Type = NetworkInterfaceType.Ethernet,
                IPv4Address = "192.168.10.2"
            }
        };
        string alreadyFoundId = Id(11);
        string missingId = Id(12);
        var targets = new[]
        {
            new RegisteredAgentTarget { DeviceId = alreadyFoundId, Host = "192.168.10.20", Port = 18080 },
            new RegisteredAgentTarget { DeviceId = missingId, Host = "192.168.10.21", Port = 18080 },
            new RegisteredAgentTarget { DeviceId = Id(13), Host = "192.168.11.21", Port = 18080 },
            new RegisteredAgentTarget { DeviceId = "invalid", Host = "192.168.10.22", Port = 18080 }
        };

        RegisteredAgentTarget[] selected =
            AgentMdnsDiscovery.SelectMissingRegisteredTargets(
                targets,
                new HashSet<string>([alreadyFoundId],
                    StringComparer.OrdinalIgnoreCase),
                adapters);
        Require(selected.Length == 1 &&
                selected[0].DeviceId == missingId,
            "현재 네트워크의 누락 등록 기기만 선택되지 않았습니다.");

        int probes = 0;
        var none = await AgentMdnsDiscovery
            .ProbeMissingRegisteredTargetsAsync(
                selected.Where(target => target.DeviceId == alreadyFoundId)
                    .ToArray(),
                new AgentDiscoveryMetrics(),
                CancellationToken.None,
                (_, token) =>
                {
                    Interlocked.Increment(ref probes);
                    return Task.FromResult<QuestAgentInfo?>(null);
                });
        Require(none.Count == 0 && probes == 0,
            "모든 등록 기기가 발견됐는데 추가 요청이 발생했습니다.");
    }

    private static async Task RegisteredRetryRecoversSlowConnection()
    {
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(21),
            Host = "127.0.0.1",
            Port = 18080
        };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    new[] { target },
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    async (candidate, token) =>
                    {
                        await Task.Delay(900, token);
                        return new QuestAgentInfo
                        {
                            DeviceId = candidate.DeviceId,
                            Host = candidate.Host,
                            StatusPort = candidate.Port
                        };
                    });
        timer.Stop();
        Console.WriteLine($"RegisteredRetrySlowMs={timer.ElapsedMilliseconds}");
        Require(found.Count == 1 &&
                found[0].DeviceId == target.DeviceId,
            "600ms 직접 검색 연결 제한을 넘는 등록 기기를 복구하지 못했습니다.");
        Require(timer.ElapsedMilliseconds >= 800 &&
                timer.ElapsedMilliseconds < 1_500,
            "선택 재확인 시간 예산이 의도와 다릅니다.");
    }

    private static async Task RegisteredRetryRejectsIpReuse()
    {
        var expected = new RegisteredAgentTarget
        {
            DeviceId = Id(31),
            Host = "127.0.0.1",
            Port = 18080
        };
        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    new[] { expected },
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    (candidate, token) =>
                        Task.FromResult<QuestAgentInfo?>(new QuestAgentInfo
                        {
                            DeviceId = Id(32),
                            Host = candidate.Host,
                            StatusPort = candidate.Port
                        }));
        Require(found.Count == 0,
            "다른 DeviceId가 기존 IP를 사용한 응답을 병합했습니다.");
    }

    private static async Task RegisteredRetryPreservesCompletedResults()
    {
        RegisteredAgentTarget[] targets = Enumerable.Range(0, 16)
            .Select(index => new RegisteredAgentTarget
            {
                DeviceId = Id(71 + index),
                Host = "127.0.0.1",
                Port = 18700 + index
            })
            .ToArray();

        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    targets,
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    async (candidate, token) =>
                    {
                        if (candidate.DeviceId == targets[0].DeviceId)
                        {
                            await Task.Delay(100, token);
                            return new QuestAgentInfo
                            {
                                DeviceId = candidate.DeviceId,
                                Host = candidate.Host,
                                StatusPort = candidate.Port
                            };
                        }

                        await Task.Delay(10_000, token);
                        return null;
                    });

        Require(found.Count == 1 &&
                found[0].DeviceId == targets[0].DeviceId,
            "전체 deadline 이후 이미 성공한 재확인 결과가 유실됐습니다.");
    }

    private static async Task RegisteredRetryPreservesMultipleResults()
    {
        RegisteredAgentTarget[] targets = Enumerable.Range(0, 16)
            .Select(index => new RegisteredAgentTarget
            {
                DeviceId = Id(90 + index),
                Host = "127.0.0.1",
                Port = 18800 + index
            })
            .ToArray();
        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    targets,
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    async (candidate, token) =>
                    {
                        int index = Array.IndexOf(
                            targets.Select(target => target.DeviceId)
                                .ToArray(),
                            candidate.DeviceId);
                        if (index < 3)
                            await Task.Delay(50 + index * 40, token);
                        else
                            await Task.Delay(10_000, token);
                        return new QuestAgentInfo
                        {
                            DeviceId = candidate.DeviceId,
                            Host = candidate.Host,
                            StatusPort = candidate.Port
                        };
                    });
        HashSet<string> expected = targets.Take(3)
            .Select(target => target.DeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Require(found.Count == 3 &&
                found.All(agent => expected.Contains(agent.DeviceId)),
            "전체 deadline에서 성공한 복수 결과를 모두 보존하지 못했습니다.");
    }

    private static async Task RegisteredRetryUserCancellationWinsAfterSuccess()
    {
        var targets = new[]
        {
            new RegisteredAgentTarget { DeviceId = Id(110), Host = "127.0.0.1", Port = 18900 },
            new RegisteredAgentTarget { DeviceId = Id(111), Host = "127.0.0.1", Port = 18901 }
        };
        var success = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var userCancel = new CancellationTokenSource();
        Task<IReadOnlyList<QuestAgentInfo>> operation =
            AgentMdnsDiscovery.ProbeMissingRegisteredTargetsAsync(
                targets,
                new AgentDiscoveryMetrics(),
                userCancel.Token,
                async (candidate, token) =>
                {
                    if (candidate == targets[0])
                    {
                        success.SetResult();
                        return new QuestAgentInfo
                        {
                            DeviceId = candidate.DeviceId,
                            Host = candidate.Host,
                            StatusPort = candidate.Port
                        };
                    }
                    try
                    {
                        await Task.Delay(10_000, token);
                    }
                    catch (OperationCanceledException)
                        when (token.IsCancellationRequested)
                    {
                        return new QuestAgentInfo
                        {
                            DeviceId = candidate.DeviceId,
                            Host = candidate.Host,
                            StatusPort = candidate.Port
                        };
                    }
                    return null;
                });
        await success.Task.WaitAsync(TimeSpan.FromSeconds(1));
        userCancel.Cancel();
        bool cancelled = false;
        try
        {
            await operation;
        }
        catch (OperationCanceledException)
            when (userCancel.IsCancellationRequested)
        {
            cancelled = true;
        }
        Require(cancelled,
            "성공 결과 후 사용자 취소가 성공 결과로 바뀌었습니다.");
    }

    private static async Task RegisteredRetryUserCancellationWinsRace()
    {
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(120),
            Host = "127.0.0.1",
            Port = 18910
        };
        using var userCancel = new CancellationTokenSource();
        bool deadlineReached = false;
        bool cancelled = false;
        try
        {
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    new[] { target },
                    new AgentDiscoveryMetrics(),
                    userCancel.Token,
                    async (_, token) =>
                    {
                        try
                        {
                            await Task.Delay(10_000, token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            // 동일 만료 시각의 타이머 두 개는 실행 순서를 보장하지 않는다.
                            deadlineReached = true;
                            userCancel.Cancel();
                            throw;
                        }
                        return null;
                    });
        }
        catch (OperationCanceledException)
            when (userCancel.IsCancellationRequested)
        {
            cancelled = true;
        }
        Require(deadlineReached && cancelled,
            "전체 timeout과 사용자 취소 경합에서 취소가 우선되지 않았습니다.");
    }

    private static async Task RegisteredRetryRejectsLateResult()
    {
        var targets = new[]
        {
            new RegisteredAgentTarget { DeviceId = Id(130), Host = "127.0.0.1", Port = 18920 },
            new RegisteredAgentTarget { DeviceId = Id(131), Host = "127.0.0.1", Port = 18921 }
        };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        long normalResponseMs = -1;
        long cancellationRequestMs = -1;
        long lateResponseMs = -1;
        int active = 0;
        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    targets,
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    async (candidate, token) =>
                    {
                        Interlocked.Increment(ref active);
                        try
                        {
                            if (candidate == targets[0])
                            {
                                await Task.Delay(100, token);
                                normalResponseMs =
                                    timer.ElapsedMilliseconds;
                            }
                            else
                            {
                                using var registered =
                                    token.Register(() =>
                                        cancellationRequestMs =
                                            timer.ElapsedMilliseconds);
                                await Task.Delay(
                                    1_800,
                                    CancellationToken.None);
                                lateResponseMs =
                                    timer.ElapsedMilliseconds;
                            }
                            return new QuestAgentInfo
                            {
                                DeviceId = candidate.DeviceId,
                                Host = candidate.Host,
                                StatusPort = candidate.Port
                            };
                        }
                        finally
                        {
                            Interlocked.Decrement(ref active);
                        }
                    });
        long returnMs = timer.ElapsedMilliseconds;
        Console.WriteLine(
            $"RegisteredRetryTiming " +
            $"stageStartMs=0 stageDeadlineMs=1500 " +
            $"lastValidMs={normalResponseMs} " +
            $"cancelRequestedMs={cancellationRequestMs} " +
            $"lateResponseMs={lateResponseMs} " +
            $"callerReturnMs={returnMs} " +
            $"remainingActive={active}");
        Require(found.Count == 1 &&
                found[0].DeviceId == targets[0].DeviceId,
            "deadline 이후 늦은 응답이 검색 결과에 추가됐습니다.");
        Require(normalResponseMs is >= 0 and < 1_500 &&
                cancellationRequestMs is >= 1_400 and < 1_800 &&
                lateResponseMs >= 1_800 &&
                returnMs >= lateResponseMs &&
                active == 0,
            "재확인 deadline과 자원 정리 시각이 예상과 다릅니다.");
    }

    private static async Task MockMdnsFailureAndCancellation()
    {
        var failure = new MockDiscoveryBackend(
            (_, _) => throw new InvalidOperationException(
                "HTTP should not be called."),
            resolveMdns: (_, _) =>
                throw new InvalidOperationException("mock resolver failure"));
        IReadOnlyList<QuestAgentInfo> failed =
            await AgentMdnsDiscovery
                .DiscoverAutomaticallyWithEnvironmentAsync(
                    Array.Empty<RegisteredAgentTarget>(),
                    mdnsTimeoutMs: 1,
                    registeredProbeTimeoutMs: 1,
                    onDiscovered: null,
                    CancellationToken.None,
                    failure.Environment());
        Require(failed.Count == 0 &&
                failure.RequestCount == 0 &&
                failure.MdnsCalls == 1,
            "모의 mDNS 실패가 실제 HTTP fallback으로 전환됐습니다.");

        var cancelled = new MockDiscoveryBackend(
            (_, _) => throw new InvalidOperationException(
                "HTTP should not be called."),
            resolveMdns: async (_, token) =>
            {
                await Task.Delay(10_000, token);
                return Array.Empty<AgentMdnsEndpoint>();
            });
        using var userCancel = new CancellationTokenSource(20);
        try
        {
            await AgentMdnsDiscovery
                .DiscoverAutomaticallyWithEnvironmentAsync(
                    Array.Empty<RegisteredAgentTarget>(),
                    mdnsTimeoutMs: 1,
                    registeredProbeTimeoutMs: 1,
                    onDiscovered: null,
                    userCancel.Token,
                    cancelled.Environment());
            throw new InvalidOperationException(
                "모의 mDNS 사용자 취소가 성공으로 처리됐습니다.");
        }
        catch (OperationCanceledException)
            when (userCancel.IsCancellationRequested)
        {
        }
        Require(cancelled.RequestCount == 0 &&
                cancelled.MdnsCalls == 1,
            "취소된 모의 mDNS가 HTTP fallback으로 전환됐습니다.");
    }

    private static async Task RegisteredRetryCancellationAndDeadline()
    {
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(41),
            Host = "127.0.0.1",
            Port = 18080
        };
        using var cancelled = new CancellationTokenSource(40);
        try
        {
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    new[] { target },
                    new AgentDiscoveryMetrics(),
                    cancelled.Token,
                    async (_, token) =>
                    {
                        await Task.Delay(10_000, token);
                        return null;
                    });
            throw new InvalidOperationException(
                "사용자 취소가 재확인 결과로 처리됐습니다.");
        }
        catch (OperationCanceledException)
            when (cancelled.IsCancellationRequested)
        {
        }

        RegisteredAgentTarget[] targets = Enumerable.Range(0, 16)
            .Select(index => new RegisteredAgentTarget
            {
                DeviceId = Id(42 + index),
                Host = "127.0.0.1",
                Port = 18600 + index
            })
            .ToArray();
        int active = 0;
        int maximumActive = 0;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    targets,
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    async (_, token) =>
                    {
                        int current = Interlocked.Increment(ref active);
                        int previous = Volatile.Read(ref maximumActive);
                        while (current > previous)
                        {
                            int updated = Interlocked.CompareExchange(
                                ref maximumActive, current, previous);
                            if (updated == previous)
                                break;
                            previous = updated;
                        }
                        try
                        {
                            await Task.Delay(10_000, token);
                            return null;
                        }
                        finally
                        {
                            Interlocked.Decrement(ref active);
                        }
                    });
        timer.Stop();
        Console.WriteLine(
            $"RegisteredRetryDeadlineMs={timer.ElapsedMilliseconds} " +
            $"MaxConcurrent={maximumActive}");
        Require(found.Count == 0,
            "취소된 재확인에서 늦은 결과가 반영됐습니다.");
        Require(timer.ElapsedMilliseconds < 1_900,
            "전체 선택 재확인 시간 제한을 초과했습니다.");
        Require(maximumActive <= 8,
            $"재확인 동시 요청 상한을 넘었습니다: {maximumActive}");
    }

    private static async Task ManualRegisteredRetryHasNoManagerEvidence()
    {
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(61),
            Host = "127.0.0.1",
            Port = 18080
        };
        bool managerHeaderObserved = false;
        var backend = new MockDiscoveryBackend(
            (request, token) =>
            {
                managerHeaderObserved =
                    request.Headers.Contains(
                        "X-MultiQuest-Manager");
                return Task.FromResult(
                    AgentResponse(
                        target.DeviceId,
                        request.RequestUri!.Port));
            });

        IReadOnlyList<QuestAgentInfo> found =
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    new[] { target },
                    new AgentDiscoveryMetrics(),
                    CancellationToken.None,
                    environment: backend.Environment());
        Require(found.Count == 1,
            "수동 등록 재확인 응답이 누락됐습니다.");
        Require(!managerHeaderObserved,
            "수동 검색이 관리자 연결 증거 헤더를 전송했습니다.");
        Require(backend.ActiveRequests == 0,
            "수동 재확인 종료 후 mock HTTP 요청이 남았습니다.");
    }

    private static async Task ManualDiscoveryWithSlowTargets()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        RegisteredAgentTarget[] initialTargets = Enumerable.Range(0, 16)
            .Select(index => new RegisteredAgentTarget
            {
                DeviceId = $"A{index + 10:D15}",
                Host = "127.0.0.1",
                Port = 19000 + index
            })
            .ToArray();
        var registeredTarget = new RegisteredAgentTarget
        {
            DeviceId = "A000000000000002",
            Host = "127.0.0.1",
            Port = 19100
        };
        var backend = new MockDiscoveryBackend(
            async (request, token) =>
            {
                int port = request.RequestUri!.Port;
                if (port == registeredTarget.Port)
                {
                    return AgentResponse(
                        registeredTarget.DeviceId,
                        port);
                }
                if (port == initialTargets[^1].Port)
                {
                    await Task.Delay(900, token);
                    return AgentResponse(
                        "A000000000000001",
                        port);
                }

                await Task.Delay(10_000, token);
                return AgentResponse(Id(port), port);
            });
        var timer = System.Diagnostics.Stopwatch.StartNew();
        List<QuestAgentInfo> found =
            await AgentMdnsDiscovery.DiscoverWithProgressAsync(
                mdnsTimeoutMs: 0,
                directScanTimeoutMs: 2_500,
                reportProgress: null,
                reportRegisteredProbeStarted: null,
                deadline.Token,
                new[] { registeredTarget },
                backend.Environment(initialTargets));
        timer.Stop();
        Console.WriteLine($"ManualDiscoveryMs={timer.ElapsedMilliseconds}");
        Require(found.Count == 2 &&
                found.Any(agent => agent.DeviceId == "A000000000000001") &&
                found.Any(agent => agent.DeviceId == registeredTarget.DeviceId),
            "뒤쪽의 지연 응답 또는 등록 기기 재확인 결과가 누락됐습니다.");
        Require(timer.ElapsedMilliseconds < 4000,
            "16대 검색이 4초 이상 걸렸습니다.");
        Require(backend.RequestCount == 17,
            $"모의 HTTP 요청 수가 예상과 다릅니다: {backend.RequestCount}");
        Require(backend.MaximumRequests <= 16,
            $"수동 검색 동시 요청 상한을 넘었습니다: {backend.MaximumRequests}");
        Require(backend.ActiveRequests == 0,
            "수동 검색 종료 후 mock HTTP 요청이 남았습니다.");
    }

    private static Task DefaultDiscoveryNetworkIsolation()
    {
        AgentDiscoveryEnvironment real =
            AgentDiscoveryEnvironment.Default;
        Console.WriteLine(
            "NetworkIsolation " +
            $"realHttp={real.HttpHandlerCreations} " +
            $"realMdns={real.MdnsResolverCalls} " +
            $"realAdapters={real.AdapterSnapshotCalls} " +
            $"realTcpListeners={Volatile.Read(ref _realTcpListenerCreations)} " +
            $"mockHttp={MockDiscoveryBackend.TotalRequests} " +
            $"mockMdns={MockDiscoveryBackend.TotalMdnsCalls} " +
            $"mockAdapters={MockDiscoveryBackend.TotalAdapterSnapshots} " +
            $"active={MockDiscoveryBackend.TotalActiveRequests}");
        Require(
            real.HttpHandlerCreations == 0 &&
            real.MdnsResolverCalls == 0 &&
            real.AdapterSnapshotCalls == 0 &&
            Volatile.Read(ref _realTcpListenerCreations) == 0,
            "기본 시험에서 실제 검색 네트워크 경로가 호출됐습니다.");
        Require(MockDiscoveryBackend.TotalRequests > 0 &&
                MockDiscoveryBackend.TotalMdnsCalls > 0 &&
                MockDiscoveryBackend.TotalAdapterSnapshots > 0,
            "모의 검색 네트워크 계측이 수행되지 않았습니다.");
        Require(MockDiscoveryBackend.TotalActiveRequests == 0,
            "기본 시험 종료 후 실행 중 mock 네트워크 요청이 남았습니다.");
        return Task.CompletedTask;
    }

    private static async Task DiscoveryTimesOutOnStalledBody()
    {
        var target = new RegisteredAgentTarget
        {
            DeviceId = "A000000000000001",
            Host = "127.0.0.1",
            Port = 18080
        };
        int activeBodies = 0;
        int stalledBodies = 0;
        var backend = new MockDiscoveryBackend(
            (request, token) =>
                Task.FromResult(
                    AgentResponse(
                        target.DeviceId,
                        request.RequestUri!.Port,
                        new StalledHttpContent(
                            () =>
                            {
                                Interlocked.Increment(ref stalledBodies);
                                Interlocked.Increment(ref activeBodies);
                            },
                            () => Interlocked.Decrement(ref activeBodies)))));
        IReadOnlyList<QuestAgentInfo> agents =
            await AgentMdnsDiscovery
                .DiscoverAutomaticallyWithEnvironmentAsync(
                    new[] { target },
                    mdnsTimeoutMs: 1,
                    registeredProbeTimeoutMs: 500,
                    onDiscovered: null,
                    cancellationToken: CancellationToken.None,
                    backend.Environment());
        Require(!agents.Any(agent => agent.DeviceId == target.DeviceId),
            "불완전한 응답이 검색 결과에 포함됐습니다.");
        Require(stalledBodies == 2,
            "기본 등록 요청과 1회 재확인의 본문 정지가 검증되지 않았습니다.");
        Require(activeBodies == 0 &&
                backend.ActiveRequests == 0,
            "본문 timeout 후 mock 요청 자원이 정리되지 않았습니다.");
    }

    private static async Task SixteenRegisteredAgentsStayBounded()
    {
        const int deviceCount = 16;
        RegisteredAgentTarget[] targets = Enumerable.Range(0, deviceCount)
            .Select(index => new RegisteredAgentTarget
            {
                DeviceId = $"A{index + 1:D15}",
                Host = "127.0.0.1",
                Port = 19200 + index
            })
            .ToArray();
        var backend = new MockDiscoveryBackend(
            async (request, token) =>
            {
                await Task.Delay(50, token);
                int index = request.RequestUri!.Port - 19200;
                return AgentResponse(
                    targets[index].DeviceId,
                    request.RequestUri.Port);
            });
        HashSet<string> expectedDeviceIds = targets
            .Select(target => target.DeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var delivered = new ConcurrentBag<QuestAgentInfo>();
        IReadOnlyList<QuestAgentInfo> discovered =
            await AgentMdnsDiscovery
                .DiscoverAutomaticallyWithEnvironmentAsync(
                    targets,
                    mdnsTimeoutMs: 0,
                    registeredProbeTimeoutMs: 2_000,
                    delivered.Add,
                    CancellationToken.None,
                    backend.Environment());

        int registeredDiscovered = discovered.Count(
            agent => expectedDeviceIds.Contains(agent.DeviceId));
        int registeredDelivered = delivered.Count(
            agent => expectedDeviceIds.Contains(agent.DeviceId));
        Require(registeredDiscovered == deviceCount,
            $"16대 기대에 대해 {registeredDiscovered}대만 발견됐습니다.");
        Require(registeredDelivered == deviceCount,
            "검증된 응답이 UI 전달 경로에 누락됐습니다.");
        Require(backend.MaximumRequests <= 8,
            $"동시 요청 상한을 넘었습니다: {backend.MaximumRequests}");
        Require(backend.MaximumRequests > 1,
            "16대 요청이 직렬 실행됐습니다.");
        Require(backend.RequestCount == deviceCount,
            $"예상과 다른 요청 수입니다: {backend.RequestCount}");
        Require(backend.ActiveRequests == 0,
            "16대 시험 종료 후 mock HTTP 요청이 남았습니다.");
    }

    private static AgentDiscoveryEnvironment LoopbackEnvironment(
        IReadOnlyList<RegisteredAgentTarget>? initialManualTargets = null) =>
        new(
            AgentDiscoveryEnvironment.Default.HttpHandlerFactory,
            (_, token) =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult<IReadOnlyList<AgentMdnsEndpoint>>(
                    Array.Empty<AgentMdnsEndpoint>());
            },
            () => Array.Empty<AgentNetworkAdapterSnapshot>(),
            initialManualTargets);

    private static async Task RealRegisteredDiscoveryMergesDuplicateTargets()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using TcpListener listener = StartRealTcpListener();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(200),
            Host = "127.0.0.1",
            Port = port
        };
        Task<int> server = Task.Run(async () =>
        {
            using TcpClient client =
                await listener.AcceptTcpClientAsync(timeout.Token);
            await using NetworkStream stream = client.GetStream();
            await ReadHttpRequestAsync(stream, timeout.Token);
            await WriteJsonResponseAsync(
                stream,
                target.DeviceId,
                timeout.Token);
            return 1;
        });
        try
        {
            var delivered = new ConcurrentBag<QuestAgentInfo>();
            IReadOnlyList<QuestAgentInfo> found =
                await AgentMdnsDiscovery
                    .DiscoverAutomaticallyWithEnvironmentAsync(
                        new[] { target, target },
                        mdnsTimeoutMs: 0,
                        registeredProbeTimeoutMs: 1_000,
                        delivered.Add,
                        timeout.Token,
                        LoopbackEnvironment());
            Require(await server.WaitAsync(timeout.Token) == 1 &&
                    found.Count == 1 &&
                    delivered.Count == 1,
                "실통신 등록 중복 요청 결과가 예상과 다릅니다.");
        }
        finally
        {
            timeout.Cancel();
            await DrainExpectedCancellationAsync(server);
        }
    }

    private static async Task RealManagerEvidenceHeaderPolicy()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using TcpListener listener = StartRealTcpListener();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(201),
            Host = "127.0.0.1",
            Port = port
        };
        var requests = new List<string>();
        Task server = Task.Run(async () =>
        {
            for (int index = 0; index < 2; index++)
            {
                using TcpClient client =
                    await listener.AcceptTcpClientAsync(timeout.Token);
                await using NetworkStream stream = client.GetStream();
                requests.Add(
                    await ReadHttpRequestAsync(
                        stream,
                        timeout.Token));
                await WriteJsonResponseAsync(
                    stream,
                    target.DeviceId,
                    timeout.Token);
            }
        });
        try
        {
            await AgentMdnsDiscovery
                .DiscoverAutomaticallyWithEnvironmentAsync(
                    new[] { target },
                    mdnsTimeoutMs: 0,
                    registeredProbeTimeoutMs: 1_000,
                    onDiscovered: null,
                    timeout.Token,
                    LoopbackEnvironment());
            await AgentMdnsDiscovery
                .ProbeMissingRegisteredTargetsAsync(
                    new[] { target },
                    new AgentDiscoveryMetrics(),
                    timeout.Token,
                    environment: LoopbackEnvironment());
            await server.WaitAsync(timeout.Token);
            Require(requests.Count == 2 &&
                    requests[0].Contains(
                        "X-MultiQuest-Manager",
                        StringComparison.OrdinalIgnoreCase) &&
                    !requests[1].Contains(
                        "X-MultiQuest-Manager",
                        StringComparison.OrdinalIgnoreCase),
                "실통신 자동/수동 관리자 증거 헤더 정책이 다릅니다.");
        }
        finally
        {
            timeout.Cancel();
            await DrainExpectedCancellationAsync(server);
        }
    }

    private static async Task RealManualDiscoveryWithSlowTargets()
    {
        const int deviceCount = 16;
        var listeners = new List<TcpListener>();
        Task[] servers = Array.Empty<Task>();
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            for (int index = 0; index <= deviceCount; index++)
                listeners.Add(StartRealTcpListener());
            RegisteredAgentTarget[] initial = listeners.Take(deviceCount)
                .Select((listener, index) => new RegisteredAgentTarget
                {
                    DeviceId = $"A{210 + index:D15}",
                    Host = "127.0.0.1",
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port
                })
                .ToArray();
            var registered = new RegisteredAgentTarget
            {
                DeviceId = Id(250),
                Host = "127.0.0.1",
                Port = ((IPEndPoint)listeners[^1].LocalEndpoint).Port
            };
            servers = listeners.Select((listener, index) =>
                ServeRealAgentAsync(
                    listener,
                    DelayedRealResponseAsync(
                        index,
                        deviceCount,
                        registered.DeviceId,
                        timeout.Token),
                    timeout.Token)).ToArray();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            List<QuestAgentInfo> found =
                await AgentMdnsDiscovery.DiscoverWithProgressAsync(
                    mdnsTimeoutMs: 0,
                    directScanTimeoutMs: 2_500,
                    reportProgress: null,
                    reportRegisteredProbeStarted: null,
                    timeout.Token,
                    new[] { registered },
                    LoopbackEnvironment(initial));
            timer.Stop();
            Require(found.Count == 2 &&
                    found.Any(agent =>
                        agent.DeviceId == "A000000000000251") &&
                    found.Any(agent =>
                        agent.DeviceId == registered.DeviceId),
                "실통신 지연 검색 또는 등록 재확인이 누락됐습니다.");
            Require(timer.ElapsedMilliseconds < 4_000,
                "실통신 16대 검색이 4초 이상 걸렸습니다.");
            await Task.WhenAll(servers)
                .WaitAsync(timeout.Token);
        }
        finally
        {
            timeout.Cancel();
            foreach (TcpListener listener in listeners)
                listener.Stop();
            await DrainExpectedCancellationAsync(servers);
        }
    }

    private static async Task RealDiscoveryTimesOutOnStalledBody()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using TcpListener listener = StartRealTcpListener();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var target = new RegisteredAgentTarget
        {
            DeviceId = Id(260),
            Host = "127.0.0.1",
            Port = port
        };
        Task server = Task.Run(async () =>
        {
            for (int index = 0; index < 2; index++)
            {
                using TcpClient client =
                    await listener.AcceptTcpClientAsync(timeout.Token);
                await using NetworkStream stream = client.GetStream();
                await ReadHttpRequestAsync(stream, timeout.Token);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n{"),
                    timeout.Token);
                await Task.Delay(700, timeout.Token);
            }
        });
        try
        {
            IReadOnlyList<QuestAgentInfo> found =
                await AgentMdnsDiscovery
                    .DiscoverAutomaticallyWithEnvironmentAsync(
                        new[] { target },
                        mdnsTimeoutMs: 0,
                        registeredProbeTimeoutMs: 500,
                        onDiscovered: null,
                        timeout.Token,
                        LoopbackEnvironment());
            await server.WaitAsync(timeout.Token);
            Require(found.Count == 0,
                "실통신 정지 본문이 유효 결과로 처리됐습니다.");
        }
        finally
        {
            timeout.Cancel();
            await DrainExpectedCancellationAsync(server);
        }
    }

    private static async Task RealSixteenRegisteredAgentsStayBounded()
    {
        var listeners = new List<TcpListener>();
        Task[] servers = Array.Empty<Task>();
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int active = 0;
        int maximum = 0;
        try
        {
            for (int index = 0; index < 16; index++)
                listeners.Add(StartRealTcpListener());
            RegisteredAgentTarget[] targets = listeners
                .Select((listener, index) => new RegisteredAgentTarget
                {
                    DeviceId = $"A{270 + index:D15}",
                    Host = "127.0.0.1",
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port
                })
                .ToArray();
            servers = listeners.Select((listener, index) =>
                Task.Run(async () =>
                {
                    using TcpClient client =
                        await listener.AcceptTcpClientAsync(
                            timeout.Token);
                    await using NetworkStream stream =
                        client.GetStream();
                    await ReadHttpRequestAsync(
                        stream,
                        timeout.Token);
                    int current = Interlocked.Increment(ref active);
                    int observed = Volatile.Read(ref maximum);
                    while (current > observed)
                    {
                        int updated = Interlocked.CompareExchange(
                            ref maximum, current, observed);
                        if (updated == observed)
                            break;
                        observed = updated;
                    }
                    try
                    {
                        await Task.Delay(50, timeout.Token);
                        await WriteJsonResponseAsync(
                            stream,
                            targets[index].DeviceId,
                            timeout.Token);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref active);
                    }
                })).ToArray();
            IReadOnlyList<QuestAgentInfo> found =
                await AgentMdnsDiscovery
                    .DiscoverAutomaticallyWithEnvironmentAsync(
                        targets,
                        mdnsTimeoutMs: 0,
                        registeredProbeTimeoutMs: 2_000,
                        onDiscovered: null,
                        timeout.Token,
                        LoopbackEnvironment());
            await Task.WhenAll(servers)
                .WaitAsync(timeout.Token);
            Require(found.Count == 16 &&
                    maximum > 1 &&
                    maximum <= 8,
                $"실통신 동시성 검증 실패: found={found.Count}, max={maximum}");
        }
        finally
        {
            timeout.Cancel();
            foreach (TcpListener listener in listeners)
                listener.Stop();
            await DrainExpectedCancellationAsync(servers);
        }
    }

    private static async Task RealMdnsIntegrationProbeAsync()
    {
        AgentMdnsObservation? observed = null;
        var environment = new AgentDiscoveryEnvironment(
            AgentDiscoveryEnvironment.Default.HttpHandlerFactory,
            AgentDiscoveryEnvironment.Default.MdnsResolver,
            AgentDiscoveryEnvironment.Default.AdapterSnapshot,
            mdnsObserver: observation => observed = observation);
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            IReadOnlyList<QuestAgentInfo> found =
                await AgentMdnsDiscovery
                    .DiscoverAutomaticallyWithEnvironmentAsync(
                        Array.Empty<RegisteredAgentTarget>(),
                        mdnsTimeoutMs: 3_000,
                        registeredProbeTimeoutMs: 1_000,
                        onDiscovered: null,
                        timeout.Token,
                        environment);
            AgentMdnsObservation result = observed ??
                throw new InvalidOperationException(
                    "mDNS resolver 관찰 결과가 생성되지 않았습니다.");
            string state = result.Failure != null
                ? "FAILURE:" + result.Failure
                : result.Cancelled
                    ? "CANCELLED"
                    : result.EndpointCount == 0
                        ? "RESOLVED_NO_TARGET"
                        : found.Count == 0
                            ? "TARGETS_RESOLVED_AGENT_HTTP_FAILED"
                            : "DISCOVERED";
            Console.WriteLine(
                $"MDNS_RESULT state={state} " +
                $"endpoints={result.EndpointCount} " +
                $"agents={found.Count} " +
                $"elapsedMs={result.ElapsedMilliseconds}");
            Require(result.Failure == null && !result.Cancelled,
                $"mDNS resolver가 정상 종료하지 않았습니다: state={state}");
            if (result.EndpointCount == 0)
            {
                Console.WriteLine(
                    "MDNS_DISCOVERY discovered=false " +
                    "reason=no_target");
            }
        }
        catch (OperationCanceledException)
            when (timeout.IsCancellationRequested)
        {
            Console.WriteLine(
                "MDNS_RESULT state=TIMEOUT elapsedLimitMs=10000");
            throw new TimeoutException(
                "mDNS resolver가 10초 제한 안에 종료하지 않았습니다.");
        }
    }

    private static async Task ServeRealAgentAsync(
        TcpListener listener,
        Task<string?> delayResponse,
        CancellationToken cancellationToken)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync(
            cancellationToken);
        await using NetworkStream stream = client.GetStream();
        await ReadHttpRequestAsync(stream, cancellationToken);
        string? deviceId = await delayResponse;
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            await WriteJsonResponseAsync(
                stream,
                deviceId,
                cancellationToken);
        }
    }

    private static TcpListener StartRealTcpListener()
    {
        Interlocked.Increment(ref _realTcpListenerCreations);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start();
            return listener;
        }
        catch
        {
            listener.Stop();
            throw;
        }
    }

    private static async Task<string?> DelayedRealResponseAsync(
        int index,
        int deviceCount,
        string registeredDeviceId,
        CancellationToken cancellationToken)
    {
        if (index < deviceCount - 1)
        {
            await Task.Delay(3_000, cancellationToken);
            return null;
        }
        if (index == deviceCount - 1)
        {
            await Task.Delay(900, cancellationToken);
            return "A000000000000251";
        }

        return registeredDeviceId;
    }

    private static async Task DrainExpectedCancellationAsync(
        params Task[] tasks)
    {
        if (tasks.Length == 0)
            return;

        try
        {
            await Task.WhenAll(tasks)
                .WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (OperationCanceledException)
        {
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException(
                "실통신 server task 정리 제한을 초과했습니다.",
                ex);
        }
    }

    private static async Task<string> ReadHttpRequestAsync(
        NetworkStream stream,
        CancellationToken cancellationToken = default)
    {
        var buffer = new byte[4096];
        int read = await stream.ReadAsync(buffer, cancellationToken);
        return Encoding.ASCII.GetString(buffer, 0, read);
    }

    private static async Task WriteJsonResponseAsync(
        NetworkStream stream,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        string body =
            "{\"deviceId\":\"" + deviceId +
            "\",\"model\":\"Quest-Test\",\"agentVersion\":\"test\"}";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        byte[] headers = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "Content-Type: application/json\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n\r\n");
        await stream.WriteAsync(headers, cancellationToken);
        await stream.WriteAsync(bodyBytes, cancellationToken);
    }

    private static async Task WithStoreAsync(
        Func<AgentNameRecoveryStore, string, Task> test)
    {
        string directory = TempDirectory();
        try
        {
            AgentNameRecoveryStore store =
                AgentNameRecoveryStore.Load(directory);
            await test(store, directory);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static AgentIdentitySnapshot Snapshot(
        string key,
        string? id,
        string? host,
        bool allowHostPromotion = false)
    {
        return new AgentIdentitySnapshot
        {
            Key = key,
            DeviceId = id,
            Host = host,
            AllowTemporaryHostPromotion =
                allowHostPromotion
        };
    }

    private sealed class MockDiscoveryBackend
    {
        private static int _totalActiveRequests;
        private static int _totalRequests;
        private static int _totalMdnsCalls;
        private static int _totalAdapterSnapshots;
        private readonly Func<HttpRequestMessage, CancellationToken,
            Task<HttpResponseMessage>> _respond;
        private readonly Func<TimeSpan, CancellationToken,
            Task<IReadOnlyList<AgentMdnsEndpoint>>> _resolveMdns;
        private int _activeRequests;
        private int _maximumRequests;
        private int _requestCount;
        private int _mdnsCalls;
        private int _adapterSnapshots;

        public MockDiscoveryBackend(
            Func<HttpRequestMessage, CancellationToken,
                Task<HttpResponseMessage>> respond,
            IReadOnlyList<AgentMdnsEndpoint>? mdnsEndpoints = null,
            IReadOnlyList<AgentNetworkAdapterSnapshot>? adapters = null,
            Func<TimeSpan, CancellationToken,
                Task<IReadOnlyList<AgentMdnsEndpoint>>>? resolveMdns = null)
        {
            _respond = respond;
            _resolveMdns = resolveMdns ??
                ((_, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    return Task.FromResult(
                        mdnsEndpoints ??
                        Array.Empty<AgentMdnsEndpoint>());
                });
            MdnsEndpoints = mdnsEndpoints ??
                Array.Empty<AgentMdnsEndpoint>();
            Adapters = adapters ??
                Array.Empty<AgentNetworkAdapterSnapshot>();
        }

        public IReadOnlyList<AgentMdnsEndpoint> MdnsEndpoints { get; }
        public IReadOnlyList<AgentNetworkAdapterSnapshot> Adapters { get; }
        public int ActiveRequests =>
            Volatile.Read(ref _activeRequests);
        public int MaximumRequests =>
            Volatile.Read(ref _maximumRequests);
        public int RequestCount =>
            Volatile.Read(ref _requestCount);
        public int MdnsCalls =>
            Volatile.Read(ref _mdnsCalls);
        public int AdapterSnapshots =>
            Volatile.Read(ref _adapterSnapshots);
        public static int TotalActiveRequests =>
            Volatile.Read(ref _totalActiveRequests);
        public static int TotalRequests =>
            Volatile.Read(ref _totalRequests);
        public static int TotalMdnsCalls =>
            Volatile.Read(ref _totalMdnsCalls);
        public static int TotalAdapterSnapshots =>
            Volatile.Read(ref _totalAdapterSnapshots);

        public static void ResetMetrics()
        {
            Interlocked.Exchange(ref _totalActiveRequests, 0);
            Interlocked.Exchange(ref _totalRequests, 0);
            Interlocked.Exchange(ref _totalMdnsCalls, 0);
            Interlocked.Exchange(ref _totalAdapterSnapshots, 0);
        }

        public AgentDiscoveryEnvironment Environment(
            IReadOnlyList<RegisteredAgentTarget>? initialManualTargets = null)
            => new(
                _ => new MockHttpMessageHandler(SendAsync),
                async (duration, token) =>
                {
                    Interlocked.Increment(ref _mdnsCalls);
                    Interlocked.Increment(ref _totalMdnsCalls);
                    return await _resolveMdns(duration, token);
                },
                () =>
                {
                    Interlocked.Increment(ref _adapterSnapshots);
                    Interlocked.Increment(ref _totalAdapterSnapshots);
                    return Adapters;
                },
                initialManualTargets);

        private async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            Interlocked.Increment(ref _totalRequests);
            int active = Interlocked.Increment(ref _activeRequests);
            Interlocked.Increment(ref _totalActiveRequests);
            int observed = Volatile.Read(ref _maximumRequests);
            while (active > observed)
            {
                int updated = Interlocked.CompareExchange(
                    ref _maximumRequests,
                    active,
                    observed);
                if (updated == observed)
                    break;
                observed = updated;
            }

            try
            {
                return await _respond(request, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _activeRequests);
                Interlocked.Decrement(ref _totalActiveRequests);
            }
        }
    }

    private sealed class MockHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken,
            Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class StalledHttpContent(
        Action started,
        Action completed) : HttpContent
    {
        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context) =>
            SerializeToStreamAsync(
                stream,
                context,
                CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            started();
            try
            {
                await stream.WriteAsync(
                    new byte[] { (byte)'{' },
                    cancellationToken);
                await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken);
            }
            finally
            {
                completed();
            }
        }

        protected override bool TryComputeLength(
            out long length)
        {
            length = 100;
            return true;
        }
    }

    private static HttpResponseMessage AgentResponse(
        string deviceId,
        int statusPort,
        HttpContent? content = null) =>
        new(System.Net.HttpStatusCode.OK)
        {
            Content = content ?? new StringContent(
                "{\"deviceId\":\"" + deviceId +
                "\",\"model\":\"Quest-Test\"," +
                "\"agentVersion\":\"test\",\"statusPort\":" +
                statusPort + "}")
        };

    private static string Id(int value) =>
        value.ToString("X8").PadLeft(16, '0');

    private static string TempDirectory()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "MultiQuest-MQ02-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Require(
        bool condition,
        string? message)
    {
        if (!condition)
            throw new InvalidOperationException(
                message ?? "Assertion failed.");
    }
}
