using System.Text.Json;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Collections.Concurrent;
using MultiQuest_Management;

internal static class Program
{
    private static readonly List<(string Name, Func<Task> Run)> Tests =
    [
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
        ("16대 등록 발견 동시성 제한", SixteenRegisteredAgentsStayBounded)
        ,
        ("동일 IP DeviceViewModel 참조 독립성", SameIpDeviceViewModelsRemainDistinct),
        ("영상 준비 복합 증거 정책", VideoReadinessEvidencePolicy),
        ("부분 검색 결과에서 정상 타일 유지", PartialSearchPreservesMissingTiles),
        ("잘못된 RTSP 주소 기존 송출 보호", InvalidRtspEndpointIsRejected),
        ("등록 폴링만 관리자 연결 증거", RegisteredDiscoveryMarksManagerEvidence),
        ("IP 재사용 RTSP 복구 대상 격리", RtspRecoveryTargetIsSessionBound)
    ];

    private static async Task<int> Main()
    {
        int failures = 0;
        foreach ((string name, Func<Task> run) in Tests)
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
            $"RESULT total={Tests.Count} passed={Tests.Count - failures} failed={failures}");
        return failures == 0 ? 0 : 1;
    }

    private static Task ExistingDeviceIdIsValid()
    {
        Require(
            AgentIdentity.IsValidDeviceId("ABCDEF0123456789"),
            "16자리 기존 해시 ID는 유효해야 합니다.");
        return Task.CompletedTask;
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
        using var listener =
            new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port =
            ((IPEndPoint)listener.LocalEndpoint).Port;
        int requestCount = 0;
        string deviceId = "A000000000000001";

        Task serverTask = Task.Run(async () =>
        {
            using TcpClient client =
                await listener.AcceptTcpClientAsync();
            await using NetworkStream stream =
                client.GetStream();
            var buffer = new byte[4096];
            await stream.ReadAsync(buffer);
            requestCount++;

            string json =
                "{\"deviceId\":\"" + deviceId +
                "\",\"model\":\"Quest-Test\"," +
                "\"rtspUrl\":\"rtsp://127.0.0.1:8554/live/1\"," +
                "\"agentVersion\":\"test\",\"statusPort\":" +
                port + "}";
            byte[] body =
                Encoding.UTF8.GetBytes(json);
            byte[] response =
                Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/json\r\n" +
                    $"Content-Length: {body.Length}\r\n" +
                    "Connection: close\r\n\r\n");
            await stream.WriteAsync(response);
            await stream.WriteAsync(body);
        });

        var delivered = new List<QuestAgentInfo>();
        var target = new RegisteredAgentTarget
        {
            DeviceId = deviceId,
            Host = "127.0.0.1",
            Port = port
        };
        IReadOnlyList<QuestAgentInfo> discovered =
            await AgentMdnsDiscovery.DiscoverAutomaticallyAsync(
                new[] { target, target },
                mdnsTimeoutMs: 1,
                registeredProbeTimeoutMs: 1_000,
                delivered.Add);
        await serverTask.WaitAsync(TimeSpan.FromSeconds(2));

        Require(
            requestCount == 1,
            "동일 등록 endpoint가 중복 요청됐습니다.");
        Require(
            discovered.Count == 1 &&
            discovered[0].DeviceId == deviceId,
            "등록 Agent 응답이 병합 결과에 반영되지 않았습니다.");
        Require(
            delivered.Count == 1 &&
            delivered[0].DeviceId == deviceId,
            "등록 Agent가 전체 검색 종료 전에 전달되지 않았습니다.");
    }

    private static async Task SixteenRegisteredAgentsStayBounded()
    {
        const int deviceCount = 16;
        var listeners = Enumerable
            .Range(0, deviceCount)
            .Select(_ =>
            {
                var server =
                    new TcpListener(IPAddress.Loopback, 0);
                server.Start();
                return server;
            })
            .ToArray();
        int activeRequests = 0;
        int maximumRequests = 0;

        try
        {
            Task[] servers = listeners
                .Select((listener, index) =>
                    Task.Run(async () =>
                    {
                        using TcpClient client =
                            await listener.AcceptTcpClientAsync();
                        int active =
                            Interlocked.Increment(
                                ref activeRequests);
                        int observed =
                            Volatile.Read(ref maximumRequests);
                        while (active > observed)
                        {
                            int previous =
                                Interlocked.CompareExchange(
                                    ref maximumRequests,
                                    active,
                                    observed);
                            if (previous == observed)
                                break;

                            observed = previous;
                        }

                        try
                        {
                            await Task.Delay(50);
                            await using NetworkStream stream =
                                client.GetStream();
                            var readBuffer = new byte[4096];
                            await stream.ReadAsync(readBuffer);
                            int port =
                                ((IPEndPoint)listener
                                    .LocalEndpoint).Port;
                            string deviceId =
                                $"A{index + 1:D15}";
                            string json =
                                "{\"deviceId\":\"" + deviceId +
                                "\",\"model\":\"Quest-Test\"," +
                                "\"rtspUrl\":\"rtsp://127.0.0.1:" +
                                "8554/live/1\"," +
                                "\"agentVersion\":\"test\"," +
                                "\"statusPort\":" + port + "}";
                            byte[] body =
                                Encoding.UTF8.GetBytes(json);
                            byte[] header =
                                Encoding.ASCII.GetBytes(
                                    "HTTP/1.1 200 OK\r\n" +
                                    "Content-Type: application/json\r\n" +
                                    $"Content-Length: {body.Length}\r\n" +
                                    "Connection: close\r\n\r\n");
                            await stream.WriteAsync(header);
                            await stream.WriteAsync(body);
                        }
                        finally
                        {
                            Interlocked.Decrement(
                                ref activeRequests);
                        }
                    }))
                .ToArray();

            RegisteredAgentTarget[] targets = listeners
                .Select((listener, index) =>
                    new RegisteredAgentTarget
                    {
                        DeviceId =
                            $"A{index + 1:D15}",
                        Host = "127.0.0.1",
                        Port =
                            ((IPEndPoint)listener
                                .LocalEndpoint).Port
                    })
                .ToArray();
            HashSet<string> expectedDeviceIds =
                targets
                    .Select(target => target.DeviceId)
                    .ToHashSet(
                        StringComparer.OrdinalIgnoreCase);
            var delivered =
                new ConcurrentBag<QuestAgentInfo>();

            IReadOnlyList<QuestAgentInfo> discovered =
                await AgentMdnsDiscovery
                    .DiscoverAutomaticallyAsync(
                        targets,
                        mdnsTimeoutMs: 0,
                        registeredProbeTimeoutMs: 2_000,
                        delivered.Add);
            await Task.WhenAll(servers)
                .WaitAsync(TimeSpan.FromSeconds(5));

            int registeredDiscovered =
                discovered.Count(
                    agent =>
                        expectedDeviceIds.Contains(
                            agent.DeviceId));
            int registeredDelivered =
                delivered.Count(
                    agent =>
                        expectedDeviceIds.Contains(
                            agent.DeviceId));
            Require(
                registeredDiscovered == deviceCount,
                $"16대 기대에 대해 {registeredDiscovered}대만 " +
                "발견됐습니다.");
            Require(
                registeredDelivered == deviceCount,
                "검증된 응답이 UI 전달 경로에 누락됐습니다.");
            Require(
                maximumRequests <= 8,
                $"동시 요청 상한을 넘었습니다: {maximumRequests}");
            Require(
                maximumRequests > 1,
                "16대 요청이 직렬 실행됐습니다.");
        }
        finally
        {
            foreach (TcpListener listener in listeners)
                listener.Stop();
        }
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
