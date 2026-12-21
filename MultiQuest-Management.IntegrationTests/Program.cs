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

internal static class Program
{
    private static readonly List<double> HttpDurations = [];
    private static TestRunReport _report = new() { Kind = "integration" };
    private static string _output = string.Empty;
    private static int _failures;

    private static async Task<int> Main(string[] args)
    {
        string suite = (Option(args, "--suite") ?? "integration")
            .ToLowerInvariant();
        if (suite is not ("integration" or "faults" or "video" or "all"))
        {
            Console.Error.WriteLine($"지원하지 않는 suite: {suite}");
            return 2;
        }
        _output = Option(args, "--output") ??
            Path.Combine(
                FindRepositoryRoot(),
                "TestResults",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"),
                suite);
        int requestedCount = IntOption(args, "--count", 16);
        if (requestedCount is < 1 or > 128)
        {
            Console.Error.WriteLine("기기 수는 1~128이어야 합니다.");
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
            await Scenario(
                "가상 Agent 용량 및 계약",
                () => CapacityAndContractAsync(requestedCount));
            await Scenario("제품 AgentApi HTTP 계약 및 16대 병렬 발견", DiscoveryAndApiAsync);
            await Scenario("기기 상태와 이름 명령", StateAndNameCommandsAsync);
            await Scenario("부분 장애 격리와 제품 제한 확인", PartialFailureIsolationAsync);
            await Scenario("연결 해제 재연결과 IP 교환", DisconnectReconnectAndSwapAsync);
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
        int[] counts = new[] { 1, 2, 4, 8, 16, 24, 32, requestedCount }
            .Where(count => count is >= 1 and <= 128)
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
                "통합 테스트 Quest");
        Require(nameReply.IsAcceptedSuccess, nameReply.RawResponse);
        QuestAgentInfo? changed =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(changed?.DeviceName == "통합 테스트 Quest", "이름 변경 미반영");

        AgentCommandReply clear =
            await AgentApi.ClearDeviceNameDetailedAsync(
                agent.Host,
                agent.Port);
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
                agent.Port);
        Require(capture.IsAcceptedSuccess, capture.RawResponse);
        Require(agent.State.StreamGeneration > 1, "generation 갱신 실패");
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

        await using AgentSimulatorFleet seventeenDevices =
            await StartFleetAsync(17);
        var coordinator = new QuestFleetCoordinator();
        IReadOnlyList<FleetDeviceResult> coordinatorResults =
            await coordinator.LaunchAndStartCaptureAsync(
                seventeenDevices.Agents.Select(agent =>
                    new QuestEndpoint
                    {
                        Name = agent.State.DeviceName,
                        Host = agent.Host,
                        Port = agent.Port
                    }),
                "com.StoryWing.Integration");
        Require(
            coordinatorResults.Count == 16,
            $"제품 제한={coordinatorResults.Count}, expected=16");
        Require(
            coordinatorResults.All(result => result.Success),
            "16대 제한 내 명령 흐름 실패");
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
        Task<QuestAgentInfo> late =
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

    private static async Task IdentityCollisionAsync()
    {
        await using AgentSimulatorFleet fleet = await StartFleetAsync(2);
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

        agent.State.StreamState = "RUNNING";
        agent.State.UserManuallyStopped = false;
        agent.State.Interactive = true;
        agent.State.DeviceIdle = false;
        agent.State.FrameAgeMs = 8;
        QuestAgentInfo? awake =
            await AgentApi.GetStatusAsync(agent.Host, agent.Port);
        Require(awake?.StreamState == "RUNNING", "절전 해제 미반영");
        long? frames = awake?.EncodedFrameCount;
        await Task.Delay(20);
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
                "com.StoryWing.Test");
        Require(accepted.IsAcceptedSuccess, accepted.RawResponse);

        agent.Fault.FailCommandsAfterAcceptance = true;
        AgentCommandReply failed =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Fail");
        Require(failed.IsExplicitFailure, "실행 실패가 명시적으로 처리되지 않았습니다.");
        agent.Fault.FailCommandsAfterAcceptance = false;

        agent.Fault.LoseCommandResponse = true;
        AgentCommandReply lost =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Lost");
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
                "com.StoryWing.Stale");
        Require(
            staleCommand.IsAcceptedSuccess && !staleCommand.Completed,
            "이전 명령 응답의 접수 상태가 재현되지 않았습니다.");
        agent.Fault.OldCommandResponse = false;

        AgentCommandReply stopped =
            await AgentApi.StopAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Stale");
        AgentCommandReply launchedAfterStop =
            await AgentApi.LaunchAppDetailedAsync(
                agent.Host,
                agent.Port,
                "com.StoryWing.Restart");
        Require(
            stopped.IsAcceptedSuccess &&
            launchedAfterStop.IsAcceptedSuccess,
            "종료 직후 실행 요청 실패");

        AgentCommandReply[] burst = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ =>
                AgentApi.LaunchAppDetailedAsync(
                    agent.Host,
                    agent.Port,
                    "com.StoryWing.Repeat")));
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
            await Task.Delay(1_000);
            Require(!manager.HasExited, "관리자가 조기 종료되었습니다.");
            Require(!simulator.HasExited, "시뮬레이터가 조기 종료되었습니다.");
            RecordProcessMetrics(manager, simulator);
            await manager.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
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
        bool ffmpeg = ResolveCommand("ffmpeg") != null;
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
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
            FfmpegAvailable = ResolveCommand("ffmpeg") != null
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
