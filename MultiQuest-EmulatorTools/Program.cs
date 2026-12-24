using System.Diagnostics;
using System.ComponentModel;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Text.Json;
using MultiQuest.AgentSimulator;
using MultiQuest.EmulatorTools;
using MultiQuest.TestTools;
using MultiQuest_Management;

string command =
    (args.FirstOrDefault() ?? "help")
    .ToLowerInvariant();
string[] values = args.Skip(1).ToArray();
return command switch
{
    "check" => await RunCheckAsync(values),
    "prepare" => await RunPrepareAsync(values),
    "start" => await RunStartAsync(values),
    "install" => await RunInstallAsync(values),
    "integration" => await RunIntegrationAsync(values),
    "hybrid" => await RunHybridAsync(values),
    "stress" => await RunStressAsync(values),
    "stop" => await RunStopAsync(values),
    "quick" => await RunQuickAsync(values),
    _ => PrintUsage()
};

static int PrintUsage()
{
    Console.WriteLine(
        "MultiQuest-EmulatorTools " +
        "check|prepare|start|install|integration|hybrid|stress|stop|quick");
    return 2;
}

static async Task<int> RunCheckAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "environment");
    var report = NewReport("check", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    try
    {
        bool sdk = Directory.Exists(EmulatorHost.AndroidHome);
        bool adb = File.Exists(EmulatorHost.Adb);
        bool emulator = File.Exists(EmulatorHost.Emulator);
        bool avdManager = File.Exists(EmulatorHost.AvdManager);
        ProcessResult acceleration =
            await EmulatorHost.RunAsync(
                EmulatorHost.Emulator,
                "-accel-check",
                timeout: TimeSpan.FromSeconds(30));
        bool accelOk =
            IsPositiveAccelerationResult(
                acceleration);
        string[] images = Directory.Exists(
            Path.Combine(
                EmulatorHost.AndroidHome,
                "system-images"))
                ? Directory.GetFiles(
                        Path.Combine(
                            EmulatorHost.AndroidHome,
                            "system-images"),
                        "package.xml",
                        SearchOption.AllDirectories)
                    .Select(Path.GetDirectoryName)
                    .Where(path =>
                        !string.IsNullOrWhiteSpace(path))
                    .Select(path => path!)
                    .Where(path =>
                        File.Exists(
                            Path.Combine(path, "system.img")) ||
                        File.Exists(
                            Path.Combine(path, "system.img.qcow2")) ||
                        File.Exists(
                            Path.Combine(path, "userdata.img")))
                    .ToArray()
                : [];
        bool api34 = images.Any(path =>
            path.Contains(
                "android-34",
                StringComparison.OrdinalIgnoreCase));
        bool api37 = images.Any(path =>
            path.Contains(
                "android-37.0",
                StringComparison.OrdinalIgnoreCase));
        bool imageAny = images.Length > 0;
        report.Resources = EmulatorHost.SampleResources(
            Array.Empty<EmulatorInstanceState>());

        AddScenario(
            report,
            "Android SDK 도구",
            sdk && adb && emulator && avdManager
                ? "PASS"
                : "FAIL",
            $"sdk={sdk}, adb={adb}, emulator={emulator}, avdmanager={avdManager}");
        AddScenario(
            report,
            "Android 시스템 이미지",
            imageAny ? "PASS" : "FAIL",
            $"api34={api34}, api37={api37}, count={images.Length}");
        AddScenario(
            report,
            "CPU 가상화 가속",
            accelOk ? "PASS" : "BLOCKED",
            acceleration.Output.Trim());
        AddScenario(
            report,
            "TCG 강제 소프트웨어 부팅 지원",
            "UNKNOWN",
            "개별 11/17 실행에서 ANDROID_I_WANT_MY_TCG=yes로 실제 부팅합니다.");
        AddScenario(
            report,
            "호스트 자원",
            report.Resources.AvailableMemoryBytes >=
                4L * 1024 * 1024 * 1024 &&
            report.Resources.DiskFreeGigabytes >= 10
                ? "PASS"
                : "WARN",
            $"CPU={report.Resources.CpuName}, logical={report.Resources.LogicalProcessors}, RAM={report.Resources.TotalMemoryBytes / 1024d / 1024d / 1024d:F1}GB, disk={report.Resources.DiskFreeGigabytes:F1}GB");
        ProcessResult virtualization =
            await EmulatorHost.RunAsync(
                "powershell.exe",
                "-NoProfile -Command " +
                "\"Get-CimInstance Win32_Processor | " +
                "Select-Object -First 1 Name,VirtualizationFirmwareEnabled,SecondLevelAddressTranslationExtensions | " +
                "ConvertTo-Json -Compress\"",
                timeout: TimeSpan.FromSeconds(20));
        ProcessResult hypervisor =
            await EmulatorHost.RunAsync(
                "powershell.exe",
                "-NoProfile -Command " +
                "\"Get-ComputerInfo -Property " +
                "HyperVRequirementVirtualizationFirmwareEnabled," +
                "HyperVRequirementSecondLevelAddressTranslation," +
                "HyperVRequirementVMMonitorModeExtensions," +
                "HyperVisorPresent | ConvertTo-Json -Compress\"",
                timeout: TimeSpan.FromSeconds(30));
        AddScenario(
            report,
            "CPU 및 가상화 사실",
            "INFO",
            $"cpu={virtualization.Output.Trim()}, hypervisor={hypervisor.Output.Trim()}");
        AddScenario(
            report,
            "Windows 세션",
            "INFO",
            $"SESSIONNAME={Environment.GetEnvironmentVariable("SESSIONNAME") ?? "Unknown"}, " +
            $"CLIENTNAME={Environment.GetEnvironmentVariable("CLIENTNAME") ?? string.Empty}");
        ProcessResult version =
            await EmulatorHost.RunAsync(
                EmulatorHost.Emulator,
                "-version",
                timeout: TimeSpan.FromSeconds(20));
        AddScenario(
            report,
            "Android Emulator 버전",
            version.TimedOut ? "FAIL" : "INFO",
            version.Output.Trim());
        await ResolveGpuModeAsync(
            null,
            report);
        AddScenario(
            report,
            "Agent APK ABI",
            "PASS",
            "normal APK=arm64-v8a/libadb.so; emulator APK excludes it only with -PmqEmulatorBuild");
        if (!api34)
        {
            report.MissingRequirements.Add(
                "system-images;android-34;google_apis;x86_64 " +
                "(license consent required; install with sdkmanager only after accepting licenses)");
        }
        if (!accelOk)
        {
            report.MissingRequirements.Add(
                "WHPX or Android Emulator Hypervisor Driver. " +
                "Do not install or enable BIOS/Windows security settings automatically.");
        }
        report.Warnings.Add(
            "actual emulator runtime is not proven by environment checks");
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
    catch (Exception ex)
    {
        AddScenario(
            report,
            "에뮬레이터 환경 검사",
            "FAIL",
            ex.ToString());
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
}

static async Task<int> RunPrepareAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using EmulatorRunLock? runLock =
        HasOption(args, "--internal")
            ? null
            : EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "prepare");
    int count = IntOption(args, "--count", 1);
    count = Math.Clamp(count, 1, 16);
    var report = NewReport(
        "prepare",
        args,
        managerRoot,
        agentRoot);
    var stopwatch = Stopwatch.StartNew();
    string package;
    try
    {
        package =
            Option(args, "--system-image") ??
            FindPreferredSystemImage();
    }
    catch (Exception ex)
    {
        AddScenario(
            report,
            "시스템 이미지 준비",
            "BLOCKED",
            ex.Message);
        return WriteAndReturn(
            report,
            output,
            stopwatch,
            forcedFailure: true);
    }

    if (!SystemImageIsInstalled(package))
    {
        AddScenario(
            report,
            "시스템 이미지 준비",
            "BLOCKED",
            $"요청 이미지가 설치되지 않았습니다: {package}");
        return WriteAndReturn(
            report,
            output,
            stopwatch,
            forcedFailure: true);
    }

    EmulatorRunState? active =
        LoadState(managerRoot);
    for (int index = 1; index <= count; index++)
    {
        string name = $"MQ-Test-{index:D2}";
        string avdIni = Path.Combine(
            EmulatorHost.AvdHome,
            name + ".ini");
        if (!File.Exists(avdIni) &&
            Directory.Exists(GetAvdDataPath(name)) &&
            AvdMatchesSystemImage(name, package))
        {
            RestoreArchivedIni(
                name,
                managerRoot);
            AddScenario(
                report,
                $"{name} AVD 메타데이터",
                "INFO",
                "보존된 Archive에서 테스트 소유 .ini를 복구했습니다.");
        }
        string activeSerial =
            active?.Instances.FirstOrDefault(
                    instance =>
                        instance.AvdName == name &&
                        ProcessAliveAndOwned(instance))
                ?.Serial ??
            string.Empty;
        if (!string.IsNullOrWhiteSpace(activeSerial))
        {
            AddScenario(
                report,
                name,
                "BLOCKED",
                $"활성 테스트 에뮬레이터가 실행 중입니다: {activeSerial}");
            continue;
        }

        if (File.Exists(avdIni) &&
            !AvdMatchesSystemImage(name, package))
        {
            try
            {
                ArchiveOwnedAvd(name, managerRoot);
            }
            catch (Exception ex)
            {
                AddScenario(
                    report,
                    name,
                    "FAIL",
                    $"시스템 이미지 불일치 AVD 보존 실패: {ex.Message}");
                continue;
            }
        }

        if (!File.Exists(avdIni))
        {
            ProcessResult created =
                await EmulatorHost.RunAsync(
                    EmulatorHost.AvdManager,
                    $"create avd --name {name} " +
                    $"--package \"{package}\" --device pixel_5",
                    timeout: TimeSpan.FromMinutes(2));
            if (created.ExitCode != 0)
            {
                AddScenario(
                    report,
                    name,
                    "FAIL",
                    created.Output.Trim());
                continue;
            }
        }

        ConfigureAvd(name);
        if (!AvdMatchesSystemImage(name, package))
        {
            AddScenario(
                report,
                name,
                "FAIL",
                $"생성 후 이미지 불일치: requested={package}, actual={ReadAvdSystemImage(name)}");
            continue;
        }
        AddScenario(
            report,
            name,
            "PASS",
            $"image={package}, data={GetAvdDataPath(name)}");
    }
    return WriteAndReturn(
        report,
        output,
        stopwatch,
        forcedFailure: report.Scenarios.Any(
            scenario =>
                scenario.Status is "FAIL" or "BLOCKED"));
}

static async Task<int> RunStartAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "start");
    Directory.CreateDirectory(output);
    int count = IntOption(args, "--count", 1);
    bool allowSoftware =
        HasOption(args, "--allow-software") ||
        Environment.GetEnvironmentVariable(
            "MQ_ALLOW_SOFTWARE_EMULATOR") == "1";
    var report = NewReport("start", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    var state = NewState(report, managerRoot, agentRoot);
    if (HasOption(args, "--job-object"))
    {
        AddScenario(
            report,
            "독립 Start Job Object",
            "FAIL",
            "start 명령은 상주 supervisor가 없으므로 --job-object를 지원하지 않습니다. 17 Quick을 사용하세요.");
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
    var processes = new List<Process>();
    bool success = await StartEmulatorsAsync(
        state,
        count,
        allowSoftware,
        Option(args, "--gpu"),
        HasOption(args, "--window"),
        null,
        processes,
        report,
        CancellationToken.None);
    SaveState(state);
    return WriteAndReturn(
        report,
        output,
        stopwatch,
        forcedFailure: !success);
}

static async Task<int> RunInstallAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "install");
    var report = NewReport("install", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    EmulatorRunState? state =
        LoadState(managerRoot);
    if (state == null || state.Instances.Count == 0)
    {
        AddScenario(
            report,
            "실행 중인 테스트 에뮬레이터",
            "SKIP",
            "11-StartEmulator 또는 17-RunEmulatorQuick을 먼저 실행하세요.");
        return WriteAndReturn(report, output, stopwatch);
    }

    string apk =
        Option(args, "--apk") ??
        await BuildEmulatorApkAsync(agentRoot);
    bool success =
        await InstallAndConnectAsync(
            state,
            apk,
            report,
            CancellationToken.None);
    SaveState(state);
    report.RunningEmulators =
        state.Instances.Count;
    return WriteAndReturn(
        report,
        output,
        stopwatch,
        forcedFailure: !success);
}

static async Task<int> RunIntegrationAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "integration");
    Directory.CreateDirectory(output);
    var report = NewReport("D-apk-http", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    EmulatorRunState? state =
        LoadState(managerRoot);
    if (state == null || state.Instances.Count == 0)
    {
        AddScenario(
            report,
            "실제 APK HTTP",
            "SKIP",
            "실행 중인 MQ-Test 에뮬레이터가 없습니다.");
        return WriteAndReturn(report, output, stopwatch);
    }

    report.RunningEmulators = state.Instances.Count;
    report.BootedEmulators = state.Instances.Count;
    report.InstalledApks =
        state.Instances.Count(
            instance => instance.ApkInstalled);
    report.ApkConnections =
        state.Instances.Count(
            instance => instance.HttpConnected);
    if (Option(args, "--existing-manifest") is string manifest)
    {
        IntegrationTestRuntime.Configure(
            ["--mq-test-mode", "--mq-test-manifest", manifest, "--mq-test-data-root", output]);
        var targets = IntegrationTestRuntime.LoadInjectedTargets();
        foreach (var instance in state.Instances)
        {
            var target = targets.Single(t => t.Host == "127.0.0.1" &&
                t.Port == instance.HttpHostPort && t.RtspPort == instance.RtspHostPort);
            if (!ProcessAliveAndOwned(instance) || !AgentIdentity.IsValidDeviceId(target.DeviceId) ||
                (!string.IsNullOrEmpty(instance.DeviceId) && instance.DeviceId != target.DeviceId))
                throw new InvalidOperationException($"Invalid existing target: {instance.AvdName}");
            instance.DeviceId = target.DeviceId;
        }
    }
    if (HasOption(args, "--capture-stress"))
    {
        if (state.Instances.Count != 2 || !HasOption(args, "--existing-manifest") ||
            state.Instances.Select(i => i.DeviceId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 2)
            throw new InvalidOperationException("Two owned, distinct manifest targets required.");
        for (int i = 0; i < 30; i++)
        {
            int index = i < 20 ? i / 10 : i % 2;
            var peer = state.Instances[1 - index];
            var baseline = await ReadCaptureStatusAsync(peer, CancellationToken.None);
            if (baseline?.StreamGeneration == null ||
                !await VerifyCaptureCycleAsync(state.Instances[index], report, i + 1, CancellationToken.None))
            {
                if (baseline?.StreamGeneration == null)
                    AddScenario(report, peer.AvdName, "FAIL", "Peer baseline unavailable");
                break;
            }
            var after = await ReadCaptureStatusAsync(peer, CancellationToken.None);
            Console.WriteLine($"peer={peer.DeviceId} generation={baseline.StreamGeneration}->{after?.StreamGeneration}");
            if (after?.StreamGeneration != baseline.StreamGeneration)
            {
                AddScenario(report, peer.AvdName, "FAIL", "Peer generation changed or unavailable");
                break;
            }
        }
        return WriteAndReturn(report, output, stopwatch);
    }
    bool ok = await VerifyProductConnectionsAsync(
        state,
        report,
        output,
        launchManager: !HasOption(args, "--skip-manager"),
        videoMode: Option(args, "--video-mode") ??
            IntegrationTestRuntime.VideoModeProductTile,
        productTileStage: Option(args, "--product-tile-stage") ??
            IntegrationTestRuntime.ProductTileStageVideo,
        managerDurationMilliseconds: IntOption(
            args,
            "--manager-duration-ms",
            120_000),
        prepareLevel3: HasOption(
            args,
            "--prepare-level3"),
        cancellationToken: CancellationToken.None);
    return WriteAndReturn(
        report,
        output,
        stopwatch,
        forcedFailure: !ok);
}

static async Task<int> RunHybridAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "hybrid");
    Directory.CreateDirectory(output);
    var report = NewReport("hybrid", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    EmulatorRunState? state =
        LoadState(managerRoot);
    if (state == null || state.Instances.Count == 0)
    {
        AddScenario(
            report,
            "실제 APK + 가상 Agent 혼합",
            "SKIP",
            "실행 중인 MQ-Test 에뮬레이터가 없습니다.");
        return WriteAndReturn(report, output, stopwatch);
    }

    report.RunningEmulators = state.Instances.Count;
    report.BootedEmulators = state.Instances.Count;
    report.InstalledApks =
        state.Instances.Count(
            instance => instance.ApkInstalled);
    report.ApkConnections =
        state.Instances.Count(
            instance => instance.HttpConnected);
    int realCount = state.Instances.Count;
    int virtualCount = IntOption(
        args,
        "--virtual-count",
        Math.Max(0, 16 - realCount));
    string manifest = Path.Combine(
        output,
        "hybrid-manifest.json");
    await using AgentSimulatorFleet? fleet =
        virtualCount > 0
            ? await AgentSimulatorFleet.StartAsync(
            new SimulatorOptions
            {
                Count = virtualCount,
                BasePort = EmulatorHost.FindFreePort(26000),
                SameIp = true,
                Seed = 303,
                ManifestPath = manifest
            })
            : null;
    SimulatorManifest simulatorManifest;
    if (virtualCount > 0)
    {
        simulatorManifest =
            JsonSerializer.Deserialize<SimulatorManifest>(
                await File.ReadAllTextAsync(manifest),
                SimulatorJson.Options)!;
    }
    else
    {
        simulatorManifest = new SimulatorManifest
        {
            Seed = 303,
            Count = 0
        };
    }
    List<SimulatorManifestAgent> actual =
        state.Instances.Select(instance =>
            new SimulatorManifestAgent
            {
                Index = realCount +
                    state.Instances.IndexOf(instance),
                Host = "127.0.0.1",
                Port = instance.HttpHostPort,
                DeviceId = instance.DeviceId,
                Name = $"Emulator-{instance.AvdName}",
                RtspHost = "127.0.0.1",
                RtspPort = instance.RtspHostPort,
                Source = "android-emulator"
            }).ToList();
    var combined = new SimulatorManifest
    {
        Seed = simulatorManifest.Seed,
        Count = actual.Count + simulatorManifest.Count,
        Agents =
        [
            .. actual,
            .. simulatorManifest.Agents
        ]
    };
    await File.WriteAllTextAsync(
        manifest,
        JsonSerializer.Serialize(
            combined,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy =
                    JsonNamingPolicy.CamelCase
            }));

    IntegrationTestRuntime.Configure(
    [
        "--mq-test-mode",
        "--mq-test-manifest", manifest,
        "--mq-test-data-root",
        Path.Combine(output, "manager-data")
    ]);
    List<QuestAgentInfo> discovered =
        await AgentMdnsDiscovery.DiscoverAsync(
            mdnsTimeoutMs: 0,
            directScanTimeoutMs: 5_000);
    HashSet<string> expectedDeviceIds =
        combined.Agents
            .Select(agent => agent.DeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    bool ok =
        discovered.Count == expectedDeviceIds.Count &&
        discovered
            .Select(agent => agent.DeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            .SetEquals(expectedDeviceIds);
    report.HybridConnections = discovered.Count;
    AddScenario(
        report,
        "실제 APK + 가상 Agent 발견",
        ok ? "PASS" : "FAIL",
        $"real={realCount}, virtual={virtualCount}, discovered={discovered.Count}");
    bool managerOk = ok;
    string managerExe = Path.Combine(
        AppContext.BaseDirectory,
        "MultiQuest-Management.exe");
    if (ok && File.Exists(managerExe))
    {
        HashSet<string> expectedVideoDeviceIds =
            actual
                .Select(agent => agent.DeviceId)
                .ToHashSet(
                    StringComparer.OrdinalIgnoreCase);
        (
            bool launched,
            int registered,
            int decoded,
            string decoderMode
        ) =
            await LaunchManagerSmokeAsync(
                managerExe,
                manifest,
                Path.Combine(
                    output,
                    "hybrid-manager-data"),
                "ProductTile",
                "Video",
                IntOption(
                    args,
                    "--manager-duration-ms",
                    120_000),
                expectedDeviceIds,
                expectedVideoDeviceIds,
                CancellationToken.None);
        managerOk = launched &&
            registered == expectedDeviceIds.Count &&
            decoded == expectedVideoDeviceIds.Count;
        report.ManagerRegisteredEmulators =
            registered;
        AddScenario(
            report,
            "혼합 관리자 실제 2대 영상",
            managerOk ? "PASS" : "FAIL",
            $"registered={registered}/{expectedDeviceIds.Count}, decoded={decoded}/{expectedVideoDeviceIds.Count}, decoder={decoderMode}");
    }
    else if (ok)
    {
        managerOk = false;
        AddScenario(
            report,
            "혼합 관리자 실제 2대 영상",
            "FAIL",
            "MultiQuest-Management.exe를 찾지 못했습니다.");
    }
    return WriteAndReturn(
        report,
        output,
        stopwatch,
        forcedFailure:
            !ok || !managerOk);
}

static async Task<int> RunStressAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "stress");
    int maximum = IntOption(args, "--max", 16);
    int[] stages = Option(args, "--stages")
        ?.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries)
        .Select(int.Parse)
        .ToArray() ??
        [1, 2, 4, 8, 12, 16];
    stages = stages
        .Where(stage => stage <= maximum)
        .Distinct()
        .Order()
        .ToArray();
    var report = NewReport("stress", args, managerRoot, agentRoot);
    report.RequestedEmulators = stages.LastOrDefault();
    var stopwatch = Stopwatch.StartNew();
    var state = NewState(report, managerRoot, agentRoot);
    using var job = new WindowsOwnedProcessJob();
    var processes = new List<Process>();
    using var cancellation =
        new CancellationTokenSource(
            TimeSpan.FromMinutes(
                IntOption(args, "--max-minutes", 45)));

    try
    {
        string[] prepareArgs =
        [
            "--count", maximum.ToString(),
            "--manager-root", managerRoot,
            "--agent-root", agentRoot,
            "--output", Path.Combine(output, "prepare"),
            "--internal"
        ];
        string? requestedSystemImage =
            Option(args, "--system-image");
        if (!string.IsNullOrWhiteSpace(
                requestedSystemImage))
        {
            prepareArgs =
            [
                .. prepareArgs,
                "--system-image",
                requestedSystemImage
            ];
        }
        int prepared =
            await RunPrepareAsync(prepareArgs);
        if (prepared != 0)
        {
            AddScenario(
                report,
                "스트레스 AVD 준비",
                "BLOCKED",
                "AVD 준비가 실패해 에뮬레이터 부팅을 시작하지 않았습니다.");
            return WriteAndReturn(
                report,
                output,
                stopwatch,
                forcedFailure: true);
        }
        string apk =
            await BuildEmulatorApkAsync(agentRoot);
        int stable = 0;
        foreach (int stage in stages)
        {
            bool previousCleaned =
                await StopStateAsync(state, keepState: true);
            if (!previousCleaned)
            {
                AddScenario(
                    report,
                    $"{stage}대 단계",
                    "FAIL",
                    string.Join(
                        "; ",
                        state.CleanupFailures));
                break;
            }
            state.Instances.Clear();
            bool withinLimits =
                IsResourceSafe(
                    EmulatorHost.SampleResources(
                        state.Instances),
                    report,
                    stage);
            if (!withinLimits)
            {
                AddScenario(
                    report,
                    $"{stage}대 단계",
                    "SKIP",
                    "자원 보호 기준을 벗어나 다음 단계 시작을 중단했습니다.");
                break;
            }

            bool started = await StartEmulatorsAsync(
                state,
                stage,
                HasOption(args, "--allow-software"),
                Option(args, "--gpu"),
                HasOption(args, "--window"),
                job,
                processes,
                report,
                cancellation.Token);
            if (!started)
            {
                AddScenario(
                    report,
                    $"{stage}대 단계",
                    "BLOCKED",
                    "에뮬레이터 부팅 또는 가속에 실패했습니다.");
                break;
            }
            bool installed = await InstallAndConnectAsync(
                state,
                apk,
                report,
                cancellation.Token);
            var after =
                EmulatorHost.SampleResources(
                    state.Instances);
            bool stableStage = installed &&
                IsResourceSafe(after, report, 0);
            report.RunningEmulators =
                state.Instances.Count;
            if (!stableStage)
            {
                AddScenario(
                    report,
                    $"{stage}대 단계",
                    "STOPPED",
                    "연결 성공률 또는 자원 보호 기준으로 중단했습니다.");
                break;
            }
            stable = stage;
            report.StableMaximumEmulators = stable;
            AddScenario(
                report,
                $"{stage}대 단계",
                "PASS",
                $"availableRam={after.AvailableMemoryBytes / 1024d / 1024d:F0}MB");
        }
        bool cleaned =
            await StopStateAsync(
                state,
                keepState: false);
        if (!cleaned)
        {
            AddScenario(
                report,
                "부하 테스트 정리",
                "FAIL",
                string.Join(
                    "; ",
                    state.CleanupFailures));
        }
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
    catch (OperationCanceledException)
    {
        AddScenario(
            report,
            "부하 테스트",
            "CANCELLED",
            "전체 제한 시간을 초과했습니다.");
        bool cleaned =
            await StopStateAsync(
                state,
                keepState: false);
        if (!cleaned)
        {
            AddScenario(
                report,
                "취소 후 정리",
                "FAIL",
                string.Join(
                    "; ",
                    state.CleanupFailures));
        }
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
}

static async Task<int> RunStopAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "stop");
    var report = NewReport("stop", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    EmulatorRunState? state =
        LoadState(managerRoot);
    if (state == null)
    {
        AddScenario(
            report,
            "테스트 에뮬레이터 정리",
            "PASS",
            "활성 테스트 상태가 없습니다.");
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
    bool cleaned =
        await StopStateAsync(state, keepState: false);
    AddScenario(
        report,
        "테스트 에뮬레이터 정리",
        cleaned ? "PASS" : "FAIL",
        cleaned
            ? $"{state.Instances.Count}대 상태를 정리했습니다."
            : string.Join("; ", state.CleanupFailures));
    return WriteAndReturn(report, output, stopwatch);
}

static async Task<int> RunQuickAsync(string[] args)
{
    string managerRoot = RequiredRoot(args, "MultiQuest-Management");
    using var runLock =
        EmulatorRunLock.Acquire(managerRoot);
    string agentRoot = RequiredRoot(args, "MultiQuestAgent");
    string output = OutputDirectory(args, "quick");
    var report = NewReport("quick-D-apk", args, managerRoot, agentRoot);
    report.RequestedEmulators = 1;
    var stopwatch = Stopwatch.StartNew();
    var state = NewState(report, managerRoot, agentRoot);
    using var job = new WindowsOwnedProcessJob();
    var processes = new List<Process>();

    try
    {
        string[] prepareArgs =
        [
            "--count", "1",
            "--manager-root", managerRoot,
            "--agent-root", agentRoot,
            "--output", Path.Combine(output, "prepare"),
            "--internal"
        ];
        string? requestedSystemImage =
            Option(args, "--system-image");
        if (!string.IsNullOrWhiteSpace(
                requestedSystemImage))
        {
            prepareArgs =
            [
                .. prepareArgs,
                "--system-image",
                requestedSystemImage
            ];
        }
        int prepared =
            await RunPrepareAsync(prepareArgs);
        if (prepared != 0)
        {
            AddScenario(
                report,
                "AVD 준비",
                "BLOCKED",
                "AVD 준비가 실패해 에뮬레이터 부팅을 시작하지 않았습니다.");
            bool prepareCleanup =
                await StopStateAsync(
                    state,
                    keepState: false);
            if (!prepareCleanup)
                AddCleanupFailure(report, state);
            return WriteAndReturn(
                report,
                output,
                stopwatch,
                forcedFailure: true);
        }
        AddScenario(
            report,
            "AVD 준비",
            "PASS",
            "MQ-Test-01");
        bool started = await StartEmulatorsAsync(
            state,
            1,
            allowSoftware: HasOption(args, "--allow-software"),
            gpuMode: Option(args, "--gpu"),
            showWindow: HasOption(args, "--window"),
            job: job,
            processes: processes,
            report: report,
            cancellationToken: CancellationToken.None);
        if (!started)
        {
            AddScenario(
                report,
                "실제 APK D 단계",
                "BLOCKED",
                "에뮬레이터가 실행되지 않아 D(실제 APK HTTP)를 검증하지 못했습니다.");
            bool blockedCleanup =
                await StopStateAsync(
                    state,
                    keepState: false);
            if (!blockedCleanup)
                AddCleanupFailure(report, state);
            return WriteAndReturn(
                report,
                output,
                stopwatch);
        }

        string apk =
            await BuildEmulatorApkAsync(agentRoot);
        bool installed = await InstallAndConnectAsync(
            state,
            apk,
            report,
            CancellationToken.None);
        if (!installed)
        {
            bool installCleanup =
                await StopStateAsync(
                    state,
                    keepState: false);
            if (!installCleanup)
                AddCleanupFailure(report, state);
            return WriteAndReturn(
                report,
                output,
                stopwatch,
                forcedFailure: true);
        }

        await VerifyProductConnectionsAsync(
            state,
            report,
            output,
            launchManager: true,
            videoMode: Option(args, "--video-mode") ??
                IntegrationTestRuntime.VideoModeProductTile,
            productTileStage: Option(args, "--product-tile-stage") ??
                IntegrationTestRuntime.ProductTileStageVideo,
            managerDurationMilliseconds: IntOption(
                args,
                "--manager-duration-ms",
                120_000),
            prepareLevel3: false,
            cancellationToken: CancellationToken.None);
        SaveState(state);
        bool finalCleanup =
            await StopStateAsync(
                state,
                keepState: false);
        if (!finalCleanup)
            AddCleanupFailure(report, state);
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
    catch (Exception ex)
    {
        AddScenario(
            report,
            "Quick 실행",
            "FAIL",
            ex.ToString());
        bool exceptionCleanup =
            await StopStateAsync(
                state,
                keepState: false);
        if (!exceptionCleanup)
            AddCleanupFailure(report, state);
        return WriteAndReturn(
            report,
            output,
            stopwatch);
    }
}

static void AddCleanupFailure(
    EmulatorTestReport report,
    EmulatorRunState state)
{
    AddScenario(
        report,
        "테스트 자원 정리",
        "FAIL",
        string.Join(
            "; ",
            state.CleanupFailures));
}

static async Task<bool> StartEmulatorsAsync(
    EmulatorRunState state,
    int count,
    bool allowSoftware,
    string? gpuMode,
    bool showWindow,
    WindowsOwnedProcessJob? job,
    List<Process> processes,
    EmulatorTestReport report,
    CancellationToken cancellationToken)
{
    string? resolvedGpuMode =
        await ResolveGpuModeAsync(
            gpuMode,
            report);
    if (resolvedGpuMode == null)
        return false;

    ProcessResult acceleration =
        await EmulatorHost.RunAsync(
            EmulatorHost.Emulator,
            "-accel-check",
            timeout: TimeSpan.FromSeconds(30));
    bool accelUsable =
        IsPositiveAccelerationResult(
            acceleration);
    AddScenario(
        report,
        "에뮬레이터 가속",
        accelUsable
            ? "PASS"
            : allowSoftware
                ? "WARN"
                : "BLOCKED",
        acceleration.Output.Trim());
    if (!accelUsable && !allowSoftware)
    {
        report.MissingRequirements.Add(
            "hardware emulator acceleration; re-run with --allow-software to test TCG explicitly");
        AddScenario(
            report,
            "에뮬레이터 가속",
            "BLOCKED",
            "AEHD/WHPX가 확인되지 않았고 --allow-software도 없습니다.");
        return false;
    }

    int started = 0;
    for (int index = 1; index <= count; index++)
    {
        string avdName = $"MQ-Test-{index:D2}";
        if (!AvdExists(avdName))
        {
            AddScenario(
                report,
                avdName,
                "SKIP",
                "AVD가 준비되지 않았습니다. 10-PrepareTestAvd.cmd를 먼저 실행하세요.");
            continue;
        }

        EmulatorInstanceState? existing =
            state.Instances.FirstOrDefault(
                value =>
                    value.AvdName == avdName);
        if (existing != null &&
            ProcessAliveAndOwned(existing))
        {
            started++;
            continue;
        }

        int consolePort =
            EmulatorHost.FindFreePort(5600 + (index - 1) * 2);
        string serial = $"emulator-{consolePort}";
        Stopwatch bootStopwatch = Stopwatch.StartNew();
        string logPath = Path.Combine(
            state.ManagerRoot,
            "TestResults",
            state.RunId,
            $"{avdName}.log");
        Directory.CreateDirectory(
            Path.GetDirectoryName(logPath)!);
        var startInfo = new ProcessStartInfo
        {
            FileName = EmulatorHost.Emulator,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory =
                Path.GetDirectoryName(EmulatorHost.Emulator)!
        };
        startInfo.ArgumentList.Add("-avd");
        startInfo.ArgumentList.Add(avdName);
        startInfo.ArgumentList.Add("-port");
        startInfo.ArgumentList.Add(consolePort.ToString());
        if (!showWindow)
            startInfo.ArgumentList.Add("-no-window");
        startInfo.ArgumentList.Add("-no-audio");
        startInfo.ArgumentList.Add("-no-boot-anim");
        startInfo.ArgumentList.Add("-no-snapshot");
        startInfo.ArgumentList.Add("-gpu");
        startInfo.ArgumentList.Add(
            resolvedGpuMode);
        startInfo.ArgumentList.Add("-memory");
        startInfo.ArgumentList.Add("1536");
        startInfo.ArgumentList.Add("-cores");
        startInfo.ArgumentList.Add("2");
        if (!accelUsable)
        {
            startInfo.ArgumentList.Add("-accel");
            startInfo.ArgumentList.Add("off");
            startInfo.Environment[
                "ANDROID_I_WANT_MY_TCG"] = "yes";
        }
        Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException(
                $"에뮬레이터를 시작하지 못했습니다: {avdName}");
        processes.Add(process);
        if (job != null)
        {
            try
            {
                job.Assign(process);
            }
            catch (Exception ex)
            {
                AddScenario(
                    report,
                    $"{avdName} Job Object",
                    "FAIL",
                    ex.Message);
                try
                {
                    process.Kill(
                        entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
                return false;
            }
        }
        Task<string> stdout =
            process.StandardOutput.ReadToEndAsync();
        Task<string> stderr =
            process.StandardError.ReadToEndAsync();
        _ = Task.Run(async () =>
        {
            await File.WriteAllTextAsync(
                logPath,
                await stdout +
                Environment.NewLine +
                await stderr);
        });

        var instance = new EmulatorInstanceState
        {
            AvdName = avdName,
            Serial = serial,
            ProcessId = process.Id,
            ProcessName = process.ProcessName,
            ProcessStartedUtc =
                process.StartTime.ToUniversalTime(),
            ConsolePort = consolePort,
            GpuMode = resolvedGpuMode,
            HttpHostPort =
                EmulatorHost.FindFreePort(
                    19001 + (index - 1)),
            RtspHostPort =
                EmulatorHost.FindFreePort(
                    20001 + (index - 1))
        };
        state.Instances.Add(instance);
        SaveState(state);

        bool booted = await WaitForEmulatorBootAsync(
            process,
            serial,
            TimeSpan.FromMinutes(
                accelUsable ? 3 : 2),
            cancellationToken);
        if (!booted)
        {
            AddScenario(
                report,
                avdName,
                "BLOCKED",
                process.HasExited
                    ? $"emulator exit={process.ExitCode}, log={logPath}"
                    : $"boot timeout, log={logPath}");
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(
                        entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }
            break;
        }
        instance.BootElapsedMilliseconds =
            bootStopwatch.ElapsedMilliseconds;

        instance.AndroidId =
            await EmulatorHost.GetAndroidIdAsync(serial) ??
            string.Empty;
        if (string.IsNullOrWhiteSpace(instance.AndroidId))
        {
            AddScenario(
                report,
                avdName,
                "FAIL",
                "ANDROID_ID를 조회하지 못했습니다.");
            continue;
        }
        started++;
        AddScenario(
            report,
            avdName,
            "PASS",
            $"serial={serial}, androidId={MaskId(instance.AndroidId)}, cpuAccel={accelUsable}, gpu={resolvedGpuMode}");

        if (state.Instances
                .Any(other =>
                    other != instance &&
                    other.AndroidId ==
                    instance.AndroidId))
        {
            AddScenario(
                report,
                $"{avdName} ANDROID_ID",
                "FAIL",
                "다른 테스트 AVD와 동일한 ANDROID_ID가 생성되었습니다.");
            return false;
        }
    }
    report.BootedEmulators = started;
    report.RunningEmulators = started;
    SaveState(state);
    return started == count;
}

static async Task<bool> InstallAndConnectAsync(
    EmulatorRunState state,
    string apk,
    EmulatorTestReport report,
    CancellationToken cancellationToken)
{
    ApkMetadata? expected =
        await ReadApkMetadataAsync(apk);
    if (expected == null)
    {
        AddScenario(
            report,
            "현재 빌드 APK 메타데이터",
            "FAIL",
            "aapt dump badging에서 package/version 정보를 읽지 못했습니다.");
        return false;
    }

    int success = 0;
    foreach (EmulatorInstanceState instance in state.Instances)
    {
        cancellationToken.ThrowIfCancellationRequested();
        instance.ApkInstalled = false;
        instance.HttpConnected = false;
        Stopwatch installStopwatch =
            Stopwatch.StartNew();
        ProcessResult device =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(instance.Serial)} get-state",
                timeout: TimeSpan.FromSeconds(20));
        bool deviceReady =
            !device.TimedOut &&
            device.ExitCode == 0 &&
            device.Output.Trim().EndsWith(
                "device",
                StringComparison.OrdinalIgnoreCase);
        AddScenario(
            report,
            $"{instance.AvdName} ADB device",
            deviceReady ? "PASS" : "FAIL",
            device.Output.Trim());
        if (!deviceReady)
            continue;

        bool packageManagerReady =
            await WaitForPackageManagerAsync(
                instance.Serial,
                TimeSpan.FromMinutes(1),
                cancellationToken);
        AddScenario(
            report,
            $"{instance.AvdName} Package Manager",
            packageManagerReady ? "PASS" : "FAIL",
            packageManagerReady
                ? "pm list packages 응답 확인"
                : "Package Manager가 제한 시간 안에 응답하지 않았습니다.");
        if (!packageManagerReady)
            continue;

        ProcessResult install =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(instance.Serial)} install -r {EmulatorHost.Quote(apk)}",
                timeout: TimeSpan.FromMinutes(3));
        if (install.ExitCode != 0 ||
            !install.Output.Contains(
                "Success",
                StringComparison.OrdinalIgnoreCase))
        {
            AddScenario(
                report,
                $"{instance.AvdName} APK 설치",
                "FAIL",
                install.Output.Trim());
            continue;
        }

        ApkMetadata? installed =
            await ReadInstalledPackageAsync(
                instance.Serial,
                expected.Package);
        if (installed == null ||
            installed.VersionCode !=
                expected.VersionCode ||
            !string.Equals(
                installed.VersionName,
                expected.VersionName,
                StringComparison.Ordinal))
        {
            AddScenario(
                report,
                $"{instance.AvdName} 설치 package/version",
                "FAIL",
                $"expected={expected.Package} v{expected.VersionName}/{expected.VersionCode}, " +
                $"actual={(installed == null ? "missing" : $"{installed.Package} v{installed.VersionName}/{installed.VersionCode}")}");
            continue;
        }
        instance.ApkInstalled = true;
        instance.InstallElapsedMilliseconds =
            installStopwatch.ElapsedMilliseconds;
        instance.InstalledVersionCode =
            installed.VersionCode;
        instance.InstalledVersionName =
            installed.VersionName;
        AddScenario(
            report,
            $"{instance.AvdName} APK 설치",
            "PASS",
            $"package={installed.Package}, version={installed.VersionName}/{installed.VersionCode}, elapsedMs={instance.InstallElapsedMilliseconds}");

        (
            bool appOpAllowed,
            string appOpBefore,
            string appOpAfter,
            bool appOpChanged
        ) = await EnsureMediaProjectionAllowedAsync(
            instance.Serial);
        AddScenario(
            report,
            $"{instance.AvdName} MediaProjection AppOp",
            appOpAllowed ? "PASS" : "FAIL",
            $"before={appOpBefore}, after={appOpAfter}, changed={appOpChanged}");
        if (!appOpAllowed)
            continue;

        ProcessResult launched =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(instance.Serial)} shell am start -W -n " +
                "tdg.MultiquestAgent/tdg.oculuswirelessadb.MainActivity",
                timeout: TimeSpan.FromMinutes(1));
        bool activityStarted =
            launched.ExitCode == 0 &&
            !launched.TimedOut &&
            launched.Output.Contains(
                "Status: ok",
                StringComparison.OrdinalIgnoreCase);
        AddScenario(
            report,
            $"{instance.AvdName} MainActivity",
            activityStarted ? "PASS" : "FAIL",
            launched.Output.Trim());
        if (!activityStarted)
        {
            continue;
        }

        bool serviceRunning =
            await WaitForAgentServiceAsync(
                instance.Serial,
                TimeSpan.FromMinutes(1),
                cancellationToken);
        AddScenario(
            report,
            $"{instance.AvdName} AgentService",
            serviceRunning ? "PASS" : "FAIL",
            serviceRunning
                ? "tdg.MultiquestAgent/tdg.oculuswirelessadb.agent.AgentService"
                : "실행 중인 AgentService를 확인하지 못했습니다.");
        if (!serviceRunning)
            continue;

        try
        {
            await ForwardAsync(
                state,
                instance);
        }
        catch (Exception ex)
        {
            AddScenario(
                report,
                $"{instance.AvdName} ADB 포워딩",
                "FAIL",
                ex.Message);
            continue;
        }

        bool health =
            await WaitForHealthAsync(
                "127.0.0.1",
                instance.HttpHostPort,
                TimeSpan.FromMinutes(2),
                cancellationToken);
        AddScenario(
            report,
            $"{instance.AvdName} GET /health",
            health ? "PASS" : "FAIL",
            health ? "HTTP 200, body=ok" : "HTTP 200/body ok를 확인하지 못했습니다.");
        if (!health)
            continue;

        bool http = await EmulatorHost.WaitForHttpAsync(
            "127.0.0.1",
            instance.HttpHostPort,
            TimeSpan.FromMinutes(2),
            cancellationToken);
        instance.HttpConnected = http;
        if (!http)
        {
            ProcessResult pid =
                await EmulatorHost.RunAsync(
                    EmulatorHost.Adb,
                    $"-s {EmulatorHost.Quote(instance.Serial)} shell pidof tdg.MultiquestAgent",
                    timeout: TimeSpan.FromSeconds(20));
            ProcessResult log =
                await EmulatorHost.RunAsync(
                    EmulatorHost.Adb,
                    $"-s {EmulatorHost.Quote(instance.Serial)} logcat -d -t 200",
                    timeout: TimeSpan.FromSeconds(20));
            AddScenario(
                report,
                $"{instance.AvdName} HTTP",
                "FAIL",
                $"pid={pid.Output.Trim()}, logTail={TakeTail(log.Output, 40)}");
            continue;
        }

        QuestAgentInfo? status =
            await AgentApi.GetStatusAsync(
                "127.0.0.1",
                instance.HttpHostPort);
        instance.DeviceId = status?.DeviceId ?? string.Empty;
        if (status == null ||
            !AgentIdentity.IsValidDeviceId(
                status.DeviceId))
        {
            AddScenario(
                report,
                $"{instance.AvdName} DeviceId",
                "FAIL",
                "실제 APK /status에서 유효한 DeviceId를 확인하지 못했습니다.");
            continue;
        }
        AddScenario(
            report,
            $"{instance.AvdName} 실제 APK HTTP",
            "PASS",
            $"deviceId={MaskId(instance.DeviceId)}, api={status.ApiVersion}, state={status.StreamState}");
        AddScenario(
            report,
            $"{instance.AvdName} GET /status",
            "PASS",
            $"api={status.ApiVersion}, state={status.StreamState}");
        success++;
    }

    report.ApkConnections = success;
    report.InstalledApks =
        state.Instances.Count(
            instance => instance.ApkInstalled);
    return success == state.Instances.Count &&
        state.Instances.Count > 0;
}

static async Task<bool> VerifyProductConnectionsAsync(
    EmulatorRunState state,
    EmulatorTestReport report,
    string output,
    bool launchManager,
    string videoMode,
    string productTileStage,
    int managerDurationMilliseconds,
    bool prepareLevel3,
    CancellationToken cancellationToken)
{
    string manifestPath = Path.Combine(
        output,
        "emulator-manifest.json");
    var agents = new List<object>();
    foreach (EmulatorInstanceState instance in state.Instances)
    {
        agents.Add(
            new
            {
                host = "127.0.0.1",
                port = instance.HttpHostPort,
                rtspHost = "127.0.0.1",
                rtspPort = instance.RtspHostPort,
                deviceId = instance.DeviceId,
                name = instance.AvdName,
                source = "android-emulator",
                serial = instance.Serial
            });
        AgentStatusResult result =
            await AgentApi.GetStatusDetailedAsync(
                "127.0.0.1",
                instance.HttpHostPort,
                TimeSpan.FromSeconds(5),
                instance.DeviceId,
                cancellationToken);
        if (!result.IsSuccess)
        {
            AddScenario(
                report,
                $"{instance.AvdName} 제품 AgentApi",
                "FAIL",
                result.FailureKind.ToString());
            return false;
        }
        QuestAgentInfo status = result.Status!;
        var device = new Device
        {
            Name = instance.AvdName,
            Ip = $"127.0.0.1:{instance.HttpHostPort}",
            AgentHost = "127.0.0.1",
            AgentStatusPort = instance.HttpHostPort,
            AgentDeviceId = status.DeviceId,
            Status = "Connected"
        };
        ConnectionDiagnosticSnapshot diagnostic =
            ConnectionDiagnosticPolicy.Evaluate(
                new DeviceDiagnosticInput
                {
                    Device = device,
                    Result = result,
                    ManagerNetworkAvailable = true
                });
        AddScenario(
            report,
            $"{instance.AvdName} MQ-03B 진단",
            "PASS",
            diagnostic.IsVisible
                ? diagnostic.Code
                : "정상");
        bool restarted =
            await VerifyEmulatorRestartAsync(
                state,
                instance,
                cancellationToken);
        AddScenario(
            report,
            $"{instance.AvdName} 앱 재시작 및 이름 유지",
            restarted ? "PASS" : "FAIL",
            restarted
                ? "APK HTTP와 DeviceId/이름이 유지되었습니다."
                : "앱 재시작 후 HTTP, DeviceId 또는 이름이 유지되지 않았습니다.");
        if (!restarted)
            return false;

        (bool appOpAllowed, string appOpOutput) =
            await ReadMediaProjectionAppOpAsync(
                instance.Serial);
        AddScenario(
            report,
            $"{instance.AvdName} AppOp 재시작 유지",
            appOpAllowed ? "PASS" : "FAIL",
            appOpOutput);
        if (!appOpAllowed)
            return false;

        await VerifyRtspAsync(
            instance,
            report,
            cancellationToken);
    }
    var simultaneous =
        new List<QuestAgentInfo>();
    foreach (EmulatorInstanceState instance
             in state.Instances)
    {
        QuestAgentInfo? status =
            await AgentApi.GetStatusAsync(
                "127.0.0.1",
                instance.HttpHostPort,
                cancellationToken);
        if (status != null &&
            !string.Equals(
                status.StreamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase))
        {
            AgentCommandReply finalRestart =
                await AgentApi.RestartCaptureDetailedAsync(
                    "127.0.0.1",
                    instance.HttpHostPort,
                    cancellationToken,
                    instance.DeviceId);
            AddScenario(
                report,
                $"{instance.AvdName} 동시 미러링 전 최종 복구",
                finalRestart.IsAcceptedSuccess
                    ? "PASS"
                    : "FAIL",
                finalRestart.Message);
            if (finalRestart.IsAcceptedSuccess)
            {
                status =
                    await WaitForRunningCaptureAsync(
                        instance,
                        TimeSpan.FromMinutes(1),
                        cancellationToken);
            }
        }
        if (status != null)
            simultaneous.Add(status);
    }
    bool simultaneousMirroring =
        simultaneous.Count == state.Instances.Count &&
        simultaneous.All(status =>
            string.Equals(
                status.StreamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase) &&
            status.EncodedFrameCount > 0 &&
            (status.RtspClientCount == 0 ||
             status.FrameAgeMs is >= 0 and <= 5_000));
    AddScenario(
        report,
        "두 에뮬레이터 동시 미러링",
        simultaneousMirroring ? "PASS" : "FAIL",
        string.Join(
            ", ",
            simultaneous.Select(status =>
                $"{MaskId(status.DeviceId)}:{status.StreamState}/{status.EncodedFrameCount}")));
    if (prepareLevel3 &&
        state.Instances.Count > 0)
    {
        EmulatorInstanceState level3Target =
            state.Instances[0];
        ProcessResult denied =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(level3Target.Serial)} shell appops set " +
                "tdg.MultiquestAgent PROJECT_MEDIA ignore",
                timeout: TimeSpan.FromSeconds(20));
        ProcessResult forced =
            denied.ExitCode == 0 &&
            !denied.TimedOut
                ? await EmulatorHost.RunAsync(
                    EmulatorHost.Adb,
                    $"-s {EmulatorHost.Quote(level3Target.Serial)} shell am force-stop tdg.MultiquestAgent",
                    timeout: TimeSpan.FromSeconds(20))
                : new ProcessResult(
                    -1,
                    denied.Output,
                    denied.TimedOut);
        ProcessResult relaunched =
            forced.ExitCode == 0 &&
            !forced.TimedOut
                ? await EmulatorHost.RunAsync(
                    EmulatorHost.Adb,
                    $"-s {EmulatorHost.Quote(level3Target.Serial)} shell am start -W -n " +
                    "tdg.MultiquestAgent/tdg.oculuswirelessadb.MainActivity",
                    timeout: TimeSpan.FromMinutes(1))
                : new ProcessResult(
                    -1,
                    forced.Output,
                    forced.TimedOut);
        bool captureStopped =
            relaunched.ExitCode == 0 &&
            !relaunched.TimedOut;
        bool observedStopped = false;
        if (captureStopped)
        {
            Stopwatch wait =
                Stopwatch.StartNew();
            while (wait.Elapsed <
                   TimeSpan.FromSeconds(10))
            {
                QuestAgentInfo? stoppedStatus =
                    await AgentApi.GetStatusAsync(
                        "127.0.0.1",
                        level3Target.HttpHostPort,
                        cancellationToken);
                if (stoppedStatus != null &&
                    !string.Equals(
                        stoppedStatus.StreamState,
                        "RUNNING",
                        StringComparison
                            .OrdinalIgnoreCase))
                {
                    observedStopped = true;
                    break;
                }
                await Task.Delay(
                    500,
                    cancellationToken);
            }
        }
        ProcessResult restored =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(level3Target.Serial)} shell appops set " +
                "tdg.MultiquestAgent PROJECT_MEDIA allow",
                timeout: TimeSpan.FromSeconds(20));
        bool permissionRestored =
            restored.ExitCode == 0 &&
            !restored.TimedOut;
        AddScenario(
            report,
            $"{level3Target.AvdName} Level 3 장애 준비",
            captureStopped &&
            observedStopped &&
            permissionRestored
                ? "PASS"
                : "FAIL",
            captureStopped &&
            observedStopped &&
            permissionRestored
                ? "권한 ignore→앱 재시작→비정상 확인→권한 allow 복원으로 Agent 재캡처 경로를 준비했습니다."
                : $"deny={denied.Output.Trim()}, force={forced.Output.Trim()}, relaunch={relaunched.Output.Trim()}, restore={restored.Output.Trim()}, observedStopped={observedStopped}");
    }
    await File.WriteAllTextAsync(
        manifestPath,
        JsonSerializer.Serialize(
            new { agents },
            new JsonSerializerOptions
            {
                WriteIndented = true
            }),
        cancellationToken);

    IntegrationTestRuntime.Configure(
    [
        "--mq-test-mode",
        "--mq-test-manifest", manifestPath,
        "--mq-test-data-root",
        Path.Combine(output, "manager-data")
    ]);
    List<QuestAgentInfo> discovered =
        await AgentMdnsDiscovery.DiscoverAsync(
            mdnsTimeoutMs: 0,
            directScanTimeoutMs: 5_000,
            cancellationToken);
    HashSet<string> expectedDeviceIds =
        state.Instances
            .Select(instance => instance.DeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    bool discoveredAll =
        discovered.Count == state.Instances.Count &&
        discovered
            .Select(agent => agent.DeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            .SetEquals(expectedDeviceIds);
    report.ManagerRegisteredEmulators =
        discoveredAll ? discovered.Count : 0;
    AddScenario(
        report,
        "관리자 발견 및 독립 endpoint",
        discoveredAll ? "PASS" : "FAIL",
        $"expected={state.Instances.Count}, actual={discovered.Count}");
    if (!discoveredAll)
        return false;

    if (launchManager)
    {
        string managerExe = Path.Combine(
            AppContext.BaseDirectory,
            "MultiQuest-Management.exe");
        if (!File.Exists(managerExe))
        {
            AddScenario(
                report,
                "실제 WPF 관리자",
                "SKIP",
                "빌드 출력에 MultiQuest-Management.exe가 없습니다.");
        }
        else
        {
            (
                bool launched,
                int registrations,
                int decoded,
                string decoderMode
            ) =
                await LaunchManagerSmokeAsync(
                    managerExe,
                    manifestPath,
                    Path.Combine(
                        output,
                        "manager-process-data"),
                    videoMode,
                    productTileStage,
                        managerDurationMilliseconds,
                    expectedDeviceIds,
                        expectedDeviceIds,
                    cancellationToken);
            report.ManagerRegisteredEmulators = registrations;
            AddScenario(
                report,
                "실제 WPF 관리자 테스트 모드",
                launched ? "PASS" : "FAIL",
                launched
                    ? $"mode={videoMode}, manifest={state.Instances.Count}, registered={registrations}, decoded={decoded}, decoder={decoderMode}, 정상 종료"
                    : $"mode={videoMode}, 프로세스/등록/LibVLC 검증 실패: registered={registrations}, decoded={decoded}, decoder={decoderMode}");
        }
    }
    return true;
}

static async Task<bool> VerifyEmulatorRestartAsync(
    EmulatorRunState state,
    EmulatorInstanceState instance,
    CancellationToken cancellationToken)
{
    string testName =
        $"Emulator {instance.AvdName}";
    AgentCommandReply rename =
        await AgentApi.SetDeviceNameDetailedAsync(
            "127.0.0.1",
            instance.HttpHostPort,
            testName,
            cancellationToken,
            instance.DeviceId);
    if (!rename.IsAcceptedSuccess)
        return false;

    await EmulatorHost.RunAsync(
        EmulatorHost.Adb,
        $"-s {EmulatorHost.Quote(instance.Serial)} shell am force-stop tdg.MultiquestAgent",
        timeout: TimeSpan.FromSeconds(30));
    ProcessResult launched =
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(instance.Serial)} shell am start -W -n " +
            "tdg.MultiquestAgent/tdg.oculuswirelessadb.MainActivity",
            timeout: TimeSpan.FromMinutes(1));
    if (launched.ExitCode != 0)
        return false;
    bool http = await EmulatorHost.WaitForHttpAsync(
        "127.0.0.1",
        instance.HttpHostPort,
        TimeSpan.FromMinutes(2),
        cancellationToken);
    if (!http)
        return false;
    QuestAgentInfo? status =
        await AgentApi.GetStatusAsync(
            "127.0.0.1",
            instance.HttpHostPort,
            cancellationToken);
    return status != null &&
        string.Equals(
            status.DeviceId,
            instance.DeviceId,
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(
            status.DeviceName,
            testName,
            StringComparison.Ordinal);
}

static async Task VerifyRtspAsync(
    EmulatorInstanceState instance,
    EmulatorTestReport report,
    CancellationToken cancellationToken)
{
    for (int cycle = 1; cycle <= 5; cycle++)
    {
        if (!await VerifyCaptureCycleAsync(instance, report, cycle, cancellationToken))
            return;
    }

    AddScenario(
        report,
        $"{instance.AvdName} 미러링 5회 재시작",
        "PASS",
        "Agent MediaProjection과 인코딩 프레임을 5회 재시작 확인했습니다.");
}

static async Task<QuestAgentInfo?> ReadCaptureStatusAsync(EmulatorInstanceState instance, CancellationToken token)
{
    var result = await AgentApi.GetStatusDetailedAsync("127.0.0.1", instance.HttpHostPort,
        expectedDeviceId: instance.DeviceId, cancellationToken: token);
    if (!result.IsSuccess)
        Console.WriteLine($"{DateTime.UtcNow:O} {instance.AvdName} status={result.FailureKind}");
    return result.IsSuccess ? result.Status : null;
}

static async Task<bool> VerifyCaptureCycleAsync(
    EmulatorInstanceState instance, EmulatorTestReport report, int cycle, CancellationToken token)
{
    string name = $"{instance.AvdName} capture {cycle}";
    string evidence = $"device={instance.DeviceId}";
    bool Fail(string reason)
    {
        AddScenario(report, name, "FAIL", $"{reason} {evidence}");
        return false;
    }
    var before = await ReadCaptureStatusAsync(instance, token);
    if (before == null) return Fail("HTTP_UNAVAILABLE");
    if (before.StreamGeneration is not long previous || previous < 0)
        return Fail("MISSING_GENERATION");
    if (ConnectionDiagnosticPolicy.IsManualStop(before)) return Fail("MANUAL_STOP");
    long expected = checked(previous + 1);
    var timer = Stopwatch.StartNew();
    var reply = await AgentApi.RestartCaptureDetailedAsync("127.0.0.1", instance.HttpHostPort,
        token, instance.DeviceId, captureIntentContext: CaptureIntentCommandContext.Create(before.AutoCapturePause, true));
    evidence += $" acceptedUtc={DateTime.UtcNow:O} previous={previous} expected={expected} op={reply.OperationId}";
    if (!reply.IsAcceptedSuccess || string.IsNullOrWhiteSpace(reply.OperationId))
        return Fail($"COMMAND_REJECTED {reply.StatusCode} {reply.Error} {reply.Message}");

    var op = await AgentApi.WaitForOperationAsync("127.0.0.1", instance.HttpHostPort,
        reply.OperationId, TimeSpan.FromSeconds(60), token);
    evidence += $" operation={op.State} message={op.Message}";
    if (op.Failed && op.Message == "capture_first_frame_timeout")
        return Fail("FIRST_FRAME_TIMEOUT");
    if (!op.Completed || op.Failed || op.Cancelled || op.OperationId != reply.OperationId ||
        op.Details.ValueKind != JsonValueKind.Object ||
        !op.Details.TryGetProperty("firstFrame", out var first) || first.ValueKind != JsonValueKind.True ||
        !op.Details.TryGetProperty("streamGeneration", out var gen) || gen.ValueKind != JsonValueKind.Number ||
        !gen.TryGetInt64(out long actual) || actual != expected)
        return Fail(op.Cancelled ? "CANCELLED" : "OPERATION_NOT_CONFIRMED");

    QuestAgentInfo? running;
    do
    {
        running = await ReadCaptureStatusAsync(instance, token);
        if (running != null && ConnectionDiagnosticPolicy.IsManualStop(running)) return Fail("MANUAL_STOP");
        if (running?.StreamGeneration > expected)
            return Fail($"STALE_GENERATION actual={running.StreamGeneration}");
        if (running?.StreamGeneration == expected && running.EncodedFrameCount > 0 &&
            MirroringReadinessPolicy.IsCaptureHealthy(running)) break;
        if (timer.Elapsed >= TimeSpan.FromSeconds(60))
            return Fail(running == null ? "HTTP_UNAVAILABLE" :
                $"CAPTURE_NOT_READY state={running.StreamState} generation={running.StreamGeneration}");
        await Task.Delay(250, token);
    } while (true);
    if (!Uri.TryCreate(running.RtspUrl, UriKind.Absolute, out var url) || url.Scheme != "rtsp")
        return Fail("INVALID_RTSP_URL");
    if (!op.Details.TryGetProperty("rtspUrl", out var reportedUrl) ||
        reportedUrl.ValueKind != JsonValueKind.String ||
        !CaptureProbe.IsSession(url, reportedUrl.GetString(), expected, instance.RtspHostPort,
            IntegrationTestRuntime.IsDiscoveryInjectionEnabled))
        return Fail("RTSP_SESSION_MISMATCH");
    evidence += $" runningMs={timer.ElapsedMilliseconds}";
    var (bytes, advanced) = await ReadRtspH264PacketAsync(
        instance, running, url.PathAndQuery, TimeSpan.FromSeconds(20), token);
    evidence += $" frames={running.EncodedFrameCount}->{advanced?.EncodedFrameCount} generation={advanced?.StreamGeneration} videoBytes={bytes} totalMs={timer.ElapsedMilliseconds}";
    if (bytes <= 0) return Fail("RTSP_NO_VIDEO");
    if (!CaptureProbe.IsFrameAdvance(instance.DeviceId, expected, running, advanced))
        return Fail("FRAME_OR_GENERATION_MISMATCH");
    instance.RtspConnected = true;
    AddScenario(report, name, "PASS", evidence);
    return true;
}

static async Task<QuestAgentInfo?> WaitForRunningCaptureAsync(
    EmulatorInstanceState instance,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    Stopwatch stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < timeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AgentStatusResult result = await AgentApi.GetStatusDetailedAsync(
            "127.0.0.1", instance.HttpHostPort, expectedDeviceId: instance.DeviceId,
            cancellationToken: cancellationToken);
        QuestAgentInfo? status = result.IsSuccess ? result.Status : null;
        Console.WriteLine($"{DateTime.UtcNow:O} capture-wait {instance.AvdName} " +
            $"http={result.StatusCode} failure={result.FailureKind} state={status?.StreamState} " +
            $"generation={status?.StreamGeneration} frames={status?.EncodedFrameCount} " +
            $"clients={status?.RtspClientCount} url={!string.IsNullOrWhiteSpace(status?.RtspUrl)}");
        if (status != null &&
            string.Equals(
                status.StreamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase) &&
            status.EncodedFrameCount > 0 &&
            !string.IsNullOrWhiteSpace(status.RtspUrl))
        {
            return status;
        }
        await Task.Delay(
            1_000,
            cancellationToken);
    }
    return null;
}

static async Task<QuestAgentInfo?> WaitForFrameAdvanceAsync(
    EmulatorInstanceState instance,
    QuestAgentInfo baseline,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    Stopwatch stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < timeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var status = await ReadCaptureStatusAsync(instance, cancellationToken);
        if (status?.StreamGeneration > baseline.StreamGeneration ||
            (status?.StreamGeneration == baseline.StreamGeneration &&
             status?.EncodedFrameCount > baseline.EncodedFrameCount))
            return status;
        await Task.Delay(
            500,
            cancellationToken);
    }
    return null;
}

static async Task<(
    int PacketBytes,
    QuestAgentInfo? Advanced)> ReadRtspH264PacketAsync(
    EmulatorInstanceState instance,
    QuestAgentInfo frameBaseline,
    string path,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    using var tcp = new TcpClient();
    using var timeoutCancellation =
        CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
    timeoutCancellation.CancelAfter(timeout);
    try
    {
        await tcp.ConnectAsync(
            "127.0.0.1",
            instance.RtspHostPort,
            timeoutCancellation.Token);
        NetworkStream stream = tcp.GetStream();
        string uri =
            $"rtsp://127.0.0.1:{instance.RtspHostPort}{path}";
        string session =
            await SendRtspSequenceAsync(
                stream,
                uri,
                timeoutCancellation.Token);
        byte[] play =
            System.Text.Encoding.ASCII.GetBytes(
                $"PLAY {uri} RTSP/1.0\r\nCSeq: 4\r\nSession: {session}\r\n\r\n");
        await stream.WriteAsync(
            play,
            timeoutCancellation.Token);
        await ReadRtspResponseAsync(
            stream,
            timeoutCancellation.Token);

        var header = new byte[4];
        int length;
        while (true)
        {
            await stream.ReadExactlyAsync(header, timeoutCancellation.Token);
            if (header[0] != '$') return (0, null);
            length = (header[2] << 8) | header[3];
            var payload = new byte[length];
            await stream.ReadExactlyAsync(payload, timeoutCancellation.Token);
            if (header[1] == 0 && CaptureProbe.IsVideo(payload))
                break;
        }
        Console.WriteLine($"{DateTime.UtcNow:O} {instance.AvdName} video generation={frameBaseline.StreamGeneration} bytes={length}");
        QuestAgentInfo? advanced =
            await WaitForFrameAdvanceAsync(
            instance,
            frameBaseline,
            timeout -
                TimeSpan.FromMilliseconds(
                    1),
            timeoutCancellation.Token);
        return (length, advanced);
    }
    catch (OperationCanceledException)
        when (!cancellationToken.IsCancellationRequested)
    {
        return (0, null);
    }
    catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException)
    {
        Console.WriteLine($"RTSP {instance.AvdName}: {ex.Message}");
        return (0, null);
    }
}

static async Task<string> SendRtspSequenceAsync(
    NetworkStream stream,
    string uri,
    CancellationToken cancellationToken)
{
    string[] requests =
    [
        $"OPTIONS {uri} RTSP/1.0\r\nCSeq: 1\r\n\r\n",
        $"DESCRIBE {uri} RTSP/1.0\r\nCSeq: 2\r\nAccept: application/sdp\r\n\r\n",
        $"SETUP {uri}/trackID=1 RTSP/1.0\r\nCSeq: 3\r\nTransport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n\r\n"
    ];
    string setupHeaders = string.Empty;
    foreach (string request in requests)
    {
        await stream.WriteAsync(
            System.Text.Encoding.ASCII.GetBytes(request),
            cancellationToken);
        setupHeaders =
            await ReadRtspResponseAsync(
                stream,
                cancellationToken);
    }
    Match session =
        Regex.Match(
            setupHeaders,
            @"(?im)^Session:\s*([^;\r\n]+)");
    return session.Success
        ? session.Groups[1].Value.Trim()
        : throw new InvalidDataException("Missing RTSP session");
}

static async Task<string> ReadRtspResponseAsync(
    NetworkStream stream,
    CancellationToken cancellationToken)
{
    var builder = new System.Text.StringBuilder();
    int contentLength = 0;
    while (true)
    {
        string line =
            await ReadAsciiLineAsync(
                stream,
                cancellationToken);
        builder.AppendLine(line);
        if (line.StartsWith(
                "Content-Length:",
                StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(
                line[
                    (line.IndexOf(':') + 1)..]
                    .Trim(),
                out int length))
        {
            contentLength = length;
        }
        if (line.Length == 0)
            break;
    }
    for (int index = 0;
         index < contentLength;
         index++)
    {
        if (await ReadNetworkByteAsync(
                stream,
                cancellationToken) < 0)
            break;
    }
    string headers = builder.ToString();
    if (!headers.StartsWith("RTSP/1.0 200 ", StringComparison.Ordinal))
        throw new InvalidDataException("RTSP response not successful");
    return headers;
}

static async Task<string> ReadAsciiLineAsync(
    NetworkStream stream,
    CancellationToken cancellationToken)
{
    var bytes = new List<byte>();
    while (true)
    {
        int value =
            await ReadNetworkByteAsync(
                stream,
                cancellationToken);
        if (value < 0)
            return System.Text.Encoding.ASCII.GetString(
                bytes.ToArray());
        if (value == '\n')
            break;
        if (value != '\r')
            bytes.Add((byte)value);
    }
    return System.Text.Encoding.ASCII.GetString(
        bytes.ToArray());
}

static async Task<int> ReadNetworkByteAsync(
    NetworkStream stream,
    CancellationToken cancellationToken)
{
    var buffer = new byte[1];
    int count =
        await stream.ReadAsync(
            buffer,
            cancellationToken);
    return count == 1
        ? buffer[0]
        : -1;
}

static async Task<(
    bool Passed,
    int RegisteredCount,
    int DecodedCount,
    string DecoderMode)> LaunchManagerSmokeAsync(
    string executable,
    string manifest,
    string dataRoot,
    string videoMode,
    string productTileStage,
    int managerDurationMilliseconds,
    HashSet<string> expectedDeviceIds,
    HashSet<string> expectedVideoDeviceIds,
    CancellationToken cancellationToken)
{
    var startInfo = new ProcessStartInfo
    {
        FileName = executable,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        WorkingDirectory =
            Path.GetDirectoryName(executable)!
    };
    startInfo.ArgumentList.Add("--mq-test-mode");
    startInfo.ArgumentList.Add("--mq-test-manifest");
    startInfo.ArgumentList.Add(manifest);
    startInfo.ArgumentList.Add("--mq-test-data-root");
    startInfo.ArgumentList.Add(dataRoot);
    startInfo.ArgumentList.Add("--mq-test-exit-after-ms");
    bool requiresVideo =
        string.Equals(
            productTileStage,
            IntegrationTestRuntime.ProductTileStageVideo,
            StringComparison.OrdinalIgnoreCase);
    int exitAfterMilliseconds =
        requiresVideo
            ? managerDurationMilliseconds
            : Math.Min(
                managerDurationMilliseconds,
                15_000);
    startInfo.ArgumentList.Add(
        exitAfterMilliseconds.ToString());
    startInfo.ArgumentList.Add("--mq-test-video-mode");
    startInfo.ArgumentList.Add(videoMode);
    startInfo.ArgumentList.Add("--mq-test-product-tile-stage");
    startInfo.ArgumentList.Add(productTileStage);
    using Process process = Process.Start(startInfo) ??
        throw new InvalidOperationException(
            "WPF 관리자를 시작하지 못했습니다.");
    Task<string> stdout =
        process.StandardOutput.ReadToEndAsync();
    Task<string> stderr =
        process.StandardError.ReadToEndAsync();
    Task<ManagerProcessMetrics> metricsTask =
        MonitorManagerProcessAsync(
            process,
            cancellationToken);
    try
    {
        await Task.Delay(
            1_000,
            cancellationToken);
        if (process.HasExited)
            return (false, 0, 0, "Unknown");
        await process.WaitForExitAsync(cancellationToken)
            .WaitAsync(
                TimeSpan.FromMilliseconds(
                    exitAfterMilliseconds + 15_000));
        int registered =
            CountManagerRegistrations(
                dataRoot,
                expectedDeviceIds);
        int decoded =
            CountManagerDecodedStreams(
                dataRoot,
                expectedVideoDeviceIds);
        ManagerProcessMetrics metrics =
            await metricsTask;
        await File.WriteAllTextAsync(
            Path.Combine(
                dataRoot,
                "manager-stdout.log"),
            await stdout,
            cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(
                dataRoot,
                "manager-stderr.log"),
            await stderr,
            cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(
                dataRoot,
                "manager-process-metrics.json"),
            JsonSerializer.Serialize(
                metrics,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy =
                        JsonNamingPolicy.CamelCase
                }),
            cancellationToken);
        string decoderMode =
            DetectManagerDecoderMode(
                dataRoot);
        return (
            process.ExitCode == 0 &&
            !File.Exists(
                Path.Combine(
                    dataRoot,
                    "unhandled-ui.log")) &&
            registered == expectedDeviceIds.Count &&
            (!requiresVideo ||
             decoded == expectedVideoDeviceIds.Count) &&
            (!string.Equals(
                 videoMode,
                 IntegrationTestRuntime
                     .VideoModeProductTile,
                 StringComparison.OrdinalIgnoreCase) ||
             ValidateManagerStage(
                 dataRoot,
                 productTileStage,
                 expectedDeviceIds.Count,
                 expectedVideoDeviceIds)) &&
            (!requiresVideo ||
             !string.Equals(
                 videoMode,
                 IntegrationTestRuntime
                     .VideoModeProductTile,
                 StringComparison.OrdinalIgnoreCase) ||
             decoderMode.StartsWith(
                 "Hardware",
                 StringComparison.OrdinalIgnoreCase)) &&
            (!requiresVideo ||
             ValidateProductTileActions(
                 dataRoot,
                 expectedRegistered:
                     expectedDeviceIds.Count,
                 expectedVideo:
                     expectedVideoDeviceIds
                         .Count)),
            registered,
            decoded,
            decoderMode);
    }

    finally
    {
        if (!process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        }

    }
}

static bool ValidateManagerStage(
    string dataRoot,
    string productTileStage,
    int expectedRegistered,
    IReadOnlyCollection<string> expectedVideoDeviceIds)
{
    if (File.Exists(
            Path.Combine(
                dataRoot,
                "unhandled-ui.log")))
    {
        return false;
    }
    string snapshotPath =
        Path.Combine(
            dataRoot,
            "Video",
            "manager-video.json");
    if (!File.Exists(snapshotPath))
        return false;
    try
    {
        using JsonDocument document =
            JsonDocument.Parse(
                File.ReadAllText(
                    snapshotPath));
        JsonElement root =
            document.RootElement;
        if (!root.TryGetProperty(
                "Devices",
                out JsonElement devices) ||
            devices.ValueKind !=
                JsonValueKind.Array)
        {
            return false;
        }
        if (string.Equals(
                productTileStage,
                IntegrationTestRuntime
                    .ProductTileStageTileOnly,
                StringComparison.OrdinalIgnoreCase))
        {
            return devices
                .EnumerateArray()
                .Count(device =>
                    device.TryGetProperty(
                        "DeviceTileCreated",
                        out JsonElement created) &&
                    created.GetBoolean()) ==
                expectedRegistered;
        }
        if (string.Equals(
                productTileStage,
                IntegrationTestRuntime
                    .ProductTileStageDiagnostic,
                StringComparison.OrdinalIgnoreCase))
        {
            return devices
                .EnumerateArray()
                .Any(device =>
                    device.TryGetProperty(
                        "DiagnosticVisible",
                        out JsonElement visible) &&
                    visible.GetBoolean());
        }
        if (expectedRegistered >
            expectedVideoDeviceIds.Count)
        {
            JsonElement[] deviceArray =
                devices.EnumerateArray().ToArray();
            var expectedVideoIds =
                expectedVideoDeviceIds.ToHashSet(
                    StringComparer.OrdinalIgnoreCase);
            int expectedVideoTiles =
                deviceArray.Count(device =>
                    TryReadVideoTargetId(
                        device,
                        out string deviceId) &&
                    expectedVideoIds.Contains(
                        deviceId) &&
                    device.TryGetProperty(
                        "ProductTileCreated",
                        out JsonElement created) &&
                    created.GetBoolean());
            int unexpectedVideoTiles =
                deviceArray.Count(device =>
                    device.TryGetProperty(
                        "ProductTileCreated",
                        out JsonElement created) &&
                    created.GetBoolean() &&
                    (!TryReadVideoTargetId(
                         device,
                         out string deviceId) ||
                     !expectedVideoIds.Contains(
                         deviceId)));
            return deviceArray.Count(device =>
                       device.TryGetProperty(
                           "DeviceTileCreated",
                           out JsonElement created) &&
                       created.GetBoolean()) ==
                   expectedRegistered &&
                expectedVideoTiles ==
                    expectedVideoDeviceIds.Count &&
                unexpectedVideoTiles == 0;
        }
        return devices
            .EnumerateArray()
            .Count(device =>
                device.TryGetProperty(
                    "ProductTileCreated",
                    out JsonElement created) &&
                created.GetBoolean()) ==
            expectedVideoDeviceIds.Count;
    }
    catch (JsonException)
    {
        return false;
    }
}

static bool TryReadVideoTargetId(
    JsonElement device,
    out string deviceId)
{
    deviceId = string.Empty;
    return device.TryGetProperty(
               "DeviceId",
               out JsonElement id) &&
        (deviceId = id.GetString() ??
                    string.Empty).Length > 0;
}

static bool ValidateProductTileActions(
    string dataRoot,
    int expectedRegistered,
    int expectedVideo)
{
    if (expectedRegistered > expectedVideo)
        return true;
    string path =
        Path.Combine(
            dataRoot,
            "Video",
            "product-tile-actions.json");
    if (!File.Exists(path))
        return false;
    try
    {
        using JsonDocument document =
            JsonDocument.Parse(
                File.ReadAllText(path));
        string[] actions =
            document.RootElement
                .GetProperty(
                    "CompletedActions")
                .EnumerateArray()
                .Select(item =>
                    item.GetString() ??
                    string.Empty)
                .ToArray();
        int minimumRefreshes =
            expectedRegistered ==
            expectedVideo
                ? 10
                : 1;
        return actions
                .Count(action =>
                    action.StartsWith(
                        "refresh:",
                        StringComparison
                            .Ordinal) &&
                    action.Contains(
                        ":passed:",
                        StringComparison
                            .Ordinal))                             >= minimumRefreshes &&
            actions.Contains(
                "diagnostic:show") &&
            actions.Contains(
                "diagnostic:hide") &&
            actions
                .Count(action =>
                    action.StartsWith(
                        "device-window:open:",
                        StringComparison.Ordinal)) >=
                10 &&
            actions
                .Count(action =>
                    action.StartsWith(
                        "device-window:close:",
                        StringComparison.Ordinal)) >=
                10;
    }
    catch (JsonException)
    {
        return false;
    }
    catch (KeyNotFoundException)
    {
        return false;
    }
}

static async Task<ManagerProcessMetrics> MonitorManagerProcessAsync(
    Process process,
    CancellationToken cancellationToken)
{
    var metrics = new ManagerProcessMetrics
    {
        ProcessId = process.Id,
        StartedAtUtc =
            process.StartTime.ToUniversalTime()
    };
    var cpu = new List<double>();
    var gpu = new List<double>();
    TimeSpan previousCpu =
        process.TotalProcessorTime;
    Stopwatch sampleClock =
        Stopwatch.StartNew();
    while (!process.HasExited)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Delay(
            1_000,
            cancellationToken);
        try
        {
            process.Refresh();
            if (process.HasExited)
                break;
            double elapsedSeconds =
                Math.Max(
                    0.001,
                    sampleClock.Elapsed
                        .TotalSeconds);
            sampleClock.Restart();
            TimeSpan currentCpu =
                process.TotalProcessorTime;
            double percent =
                (currentCpu - previousCpu)
                    .TotalSeconds /
                (elapsedSeconds *
                 Environment.ProcessorCount) *
                100d;
            previousCpu = currentCpu;
            cpu.Add(
                Math.Clamp(
                    percent,
                    0,
                    100));
            metrics.SampleCount++;
            if (metrics.SampleCount == 1)
            {
                metrics.WorkingSetStartBytes =
                    process.WorkingSet64;
                metrics.PrivateBytesStart =
                    process.PrivateMemorySize64;
            }
            metrics.WorkingSetEndBytes =
                process.WorkingSet64;
            metrics.PrivateBytesEnd =
                process.PrivateMemorySize64;
            metrics.WorkingSetMaxBytes =
                Math.Max(
                    metrics.WorkingSetMaxBytes,
                    process.WorkingSet64);
            metrics.PrivateBytesMax =
                Math.Max(
                    metrics.PrivateBytesMax,
                    process.PrivateMemorySize64);
            metrics.HandleCountMax =
                Math.Max(
                    metrics.HandleCountMax,
                    process.HandleCount);
            metrics.ThreadCountMax =
                Math.Max(
                    metrics.ThreadCountMax,
                    process.Threads.Count);
            if (metrics.SampleCount % 5 == 0)
            {
                double? gpuSample =
                    SampleGpuVideoDecode(
                        process.Id);
                if (gpuSample.HasValue)
                {
                    metrics.GpuVideoDecodeAvailable =
                        true;
                    gpu.Add(gpuSample.Value);
                }
            }
        }
        catch (InvalidOperationException)
            when (process.HasExited)
        {
            break;
        }
        catch (Exception ex)
        {
            metrics.Errors.Add(
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }
    metrics.FinishedAtUtc =
        DateTimeOffset.UtcNow;
    metrics.CpuAveragePercent =
        Average(cpu);
    metrics.CpuP95Percent =
        Percentile95(cpu);
    metrics.CpuMaxPercent =
        cpu.Count > 0
            ? cpu.Max()
            : 0;
    metrics.GpuVideoDecodeAveragePercent =
        Average(gpu);
    metrics.GpuVideoDecodeP95Percent =
        Percentile95(gpu);
    metrics.GpuVideoDecodeMaxPercent =
        gpu.Count > 0
            ? gpu.Max()
            : 0;
    return metrics;
}

static double? SampleGpuVideoDecode(
    int processId)
{
    const string categoryName = "GPU Engine";
    const string counterName =
        "Utilization Percentage";
    try
    {
        var category =
            new PerformanceCounterCategory(
                categoryName);
        string marker =
            $"pid_{processId}_";
        string[] instances =
            category.GetInstanceNames()
                .Where(name =>
                    name.Contains(
                        marker,
                        StringComparison
                            .OrdinalIgnoreCase) &&
                    name.Contains(
                        "engtype_VideoDecode",
                        StringComparison
                            .OrdinalIgnoreCase))
                .ToArray();
        if (instances.Length == 0)
            return null;
        PerformanceCounter[] counters =
            instances
                .Select(instance =>
                    new PerformanceCounter(
                        categoryName,
                        counterName,
                        instance))
                .ToArray();
        try
        {
            foreach (PerformanceCounter counter
                     in counters)
            {
                counter.NextValue();
            }
            Thread.Sleep(100);
            return counters.Sum(
                counter =>
                    counter.NextValue());
        }
        finally
        {
            foreach (PerformanceCounter counter
                     in counters)
            {
                counter.Dispose();
            }
        }
    }
    catch (InvalidOperationException)
    {
        return null;
    }
    catch (Win32Exception)
    {
        return null;
    }
}

static double Average(
    IReadOnlyCollection<double> values) =>
    values.Count == 0
        ? 0
        : values.Average();

static double Percentile95(
    IReadOnlyCollection<double> values)
{
    if (values.Count == 0)
        return 0;
    double[] ordered =
        values.Order().ToArray();
    int index =
        Math.Min(
            ordered.Length - 1,
            (int)Math.Ceiling(
                ordered.Length * 0.95) - 1);
    return ordered[index];
}

static string DetectManagerDecoderMode(
    string dataRoot)
{
    string logPath =
        Path.Combine(
            dataRoot,
            "manager-stderr.log");
    if (!File.Exists(logPath))
        return "Unknown";
    string text =
        File.ReadAllText(logPath);
    if (text.Contains(
            "using hw decoder module",
            StringComparison.OrdinalIgnoreCase) &&
        text.Contains(
            "for hardware decoding",
            StringComparison.OrdinalIgnoreCase))
    {
        Match device =
            Regex.Match(
                text,
                @"Using D3D11VA \((?<device>[^)]+)\)");
        return device.Success
            ? $"HardwareD3D11VA:{device.Groups["device"].Value}"
            : "HardwareD3D11VA";
    }
    if (text.Contains(
            "avcodec-hw=none",
            StringComparison.OrdinalIgnoreCase) ||
        text.Contains(
            "hardware decoding is disabled",
            StringComparison.OrdinalIgnoreCase))
    {
        return "SoftwareForced";
    }
    return "Unknown";
}

static int CountManagerRegistrations(
    string dataRoot,
    HashSet<string> expectedDeviceIds)
{
    string registryPath =
        Path.Combine(
            dataRoot,
            "AgentRegistry",
            "agent-registry-v2.json");
    if (!File.Exists(registryPath))
        return 0;
    try
    {
        using JsonDocument document =
            JsonDocument.Parse(
                File.ReadAllText(registryPath));
        JsonElement registrations =
            document.RootElement.GetProperty(
                "Registrations");
        return registrations
            .EnumerateArray()
            .Select(record =>
                record.TryGetProperty(
                    "DeviceId",
                    out JsonElement id)
                    ? id.GetString()
                    : null)
            .Where(id =>
                !string.IsNullOrWhiteSpace(id) &&
                expectedDeviceIds.Contains(id!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
    }
    catch (JsonException)
    {
        return 0;
    }
    catch (KeyNotFoundException)
    {
        return 0;
    }
}

static int CountManagerDecodedStreams(
    string dataRoot,
    HashSet<string> expectedDeviceIds)
{
    string snapshotPath =
        Path.Combine(
            dataRoot,
            "Video",
            "manager-video.json");
    if (!File.Exists(snapshotPath))
        return 0;
    try
    {
        using JsonDocument document =
            JsonDocument.Parse(
                File.ReadAllText(snapshotPath));
        JsonElement devices =
            document.RootElement.GetProperty(
                "Devices");
        return devices
            .EnumerateArray()
            .Where(device =>
            {
                string? id =
                    device.TryGetProperty(
                        "DeviceId",
                        out JsonElement idElement)
                        ? idElement.GetString()
                        : null;
                return !string.IsNullOrWhiteSpace(id) &&
                    expectedDeviceIds.Contains(id) &&
                    device.TryGetProperty(
                        "IsFrozen",
                        out JsonElement frozen) &&
                    !frozen.GetBoolean() &&
                    (
                        device.TryGetProperty(
                            "HasVideoOutputEvidence",
                            out JsonElement outputEvidence) &&
                        outputEvidence.GetBoolean() &&
                        device.TryGetProperty(
                            "VideoEvidenceAgeMs",
                            out JsonElement evidenceAge) &&
                        evidenceAge.TryGetDouble(
                            out double evidenceAgeMs) &&
                        evidenceAgeMs <= 3_000 ||
                        !device.TryGetProperty(
                            "HasVideoOutputEvidence",
                            out _) &&
                        device.TryGetProperty(
                            "IsPlaying",
                            out JsonElement playing) &&
                        playing.GetBoolean() &&
                        device.TryGetProperty(
                            "OutputSnapshotCount",
                            out JsonElement snapshots) &&
                        snapshots.TryGetInt32(
                            out int snapshotCount) &&
                        snapshotCount >= 2
                    ) &&
                    device.TryGetProperty(
                        "VideoViewConnected",
                        out JsonElement connected) &&
                    connected.GetBoolean() &&
                    device.TryGetProperty(
                        "VideoViewVisible",
                        out JsonElement visible) &&
                    visible.GetBoolean() &&
                    device.TryGetProperty(
                        "VideoViewWidth",
                        out JsonElement width) &&
                    width.TryGetDouble(
                        out double videoWidth) &&
                    videoWidth > 0 &&
                    device.TryGetProperty(
                        "VideoViewHeight",
                        out JsonElement height) &&
                    height.TryGetDouble(
                        out double videoHeight) &&
                    videoHeight > 0;
            })
            .Select(device =>
                device.GetProperty(
                    "DeviceId")
                    .GetString())
            .Where(id =>
                !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
    }
    catch (JsonException)
    {
        return 0;
    }
    catch (KeyNotFoundException)
    {
        return 0;
    }
}

static async Task<string> BuildEmulatorApkAsync(
    string agentRoot)
{
    string javaHome = FindJava17Home();
    string gradle = Path.Combine(
        agentRoot,
        "gradlew.bat");
    ProcessResult build =
        await EmulatorHost.RunAsync(
            gradle,
            "assembleDebug -PmqEmulatorBuild --no-daemon --console=plain",
            agentRoot,
            new Dictionary<string, string?>
            {
                ["JAVA_HOME"] = javaHome,
                ["ANDROID_HOME"] =
                    EmulatorHost.AndroidHome,
                ["ANDROID_SDK_ROOT"] =
                    EmulatorHost.AndroidHome
            },
            TimeSpan.FromMinutes(10));
    if (build.ExitCode != 0 || build.TimedOut)
    {
        throw new InvalidOperationException(
            $"Emulator APK build failed:\n{build.Output}");
    }

    string apk =
        Directory.GetFiles(
                Path.Combine(
                    agentRoot,
                    "app",
                    "build",
                    "outputs",
                    "apk",
                    "debug"),
                "*.apk",
                SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault() ??
        throw new FileNotFoundException(
            "Debug APK를 찾지 못했습니다.");
    if (ApkContainsNativeLibraries(apk))
    {
        throw new InvalidOperationException(
            "에뮬레이터 APK에 ARM64 네이티브 라이브러리가 남아 있습니다.");
    }
    return apk;
}

static async Task<ApkMetadata?> ReadApkMetadataAsync(
    string apk)
{
    string buildTools =
        Path.Combine(
            EmulatorHost.AndroidHome,
            "build-tools");
    if (!Directory.Exists(buildTools))
        return null;
    string? aapt =
        Directory.GetDirectories(buildTools)
            .OrderByDescending(Path.GetFileName)
            .Select(directory =>
                Path.Combine(directory, "aapt.exe"))
            .FirstOrDefault(File.Exists);
    if (aapt == null)
        return null;
    ProcessResult result =
        await EmulatorHost.RunAsync(
            aapt,
            $"dump badging {EmulatorHost.Quote(apk)}",
            timeout: TimeSpan.FromMinutes(1));
    if (result.ExitCode != 0 ||
        result.TimedOut)
        return null;
    Match match =
        Regex.Match(
            result.Output,
            @"package:\s+name='(?<package>[^']+)'\s+versionCode='(?<code>\d+)'\s+versionName='(?<version>[^']+)'");
    return match.Success &&
        long.TryParse(
            match.Groups["code"].Value,
            out long versionCode)
            ? new ApkMetadata(
                match.Groups["package"].Value,
                versionCode,
                match.Groups["version"].Value)
            : null;
}

static async Task<(
    bool Allowed,
    string Before,
    string After,
    bool Changed)> EnsureMediaProjectionAllowedAsync(
        string serial)
{
    const string command =
        "shell appops get tdg.MultiquestAgent PROJECT_MEDIA";
    ProcessResult before =
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(serial)} {command}",
            timeout: TimeSpan.FromSeconds(20));
    string beforeText =
        before.Output.Trim();
    bool alreadyAllowed =
        before.ExitCode == 0 &&
        !before.TimedOut &&
        IsProjectMediaAllowed(beforeText);
    bool changed = false;
    if (!alreadyAllowed)
    {
        ProcessResult set =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(serial)} shell appops set tdg.MultiquestAgent PROJECT_MEDIA allow",
                timeout: TimeSpan.FromSeconds(20));
        changed =
            set.ExitCode == 0 &&
            !set.TimedOut;
        if (!changed)
        {
            return (
                false,
                beforeText,
                set.Output.Trim(),
                false);
        }
    }

    ProcessResult after =
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(serial)} {command}",
            timeout: TimeSpan.FromSeconds(20));
    string afterText =
        after.Output.Trim();
    return (
        after.ExitCode == 0 &&
        !after.TimedOut &&
        IsProjectMediaAllowed(afterText),
        beforeText,
        afterText,
        changed);
}

static async Task<(bool Allowed, string Output)>
    ReadMediaProjectionAppOpAsync(
        string serial)
{
    ProcessResult result =
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(serial)} shell appops get tdg.MultiquestAgent PROJECT_MEDIA",
            timeout: TimeSpan.FromSeconds(20));
    string output = result.Output.Trim();
    return (
        result.ExitCode == 0 &&
        !result.TimedOut &&
        IsProjectMediaAllowed(output),
        output);
}

static bool IsProjectMediaAllowed(string output) =>
    Regex.IsMatch(
        output,
        @"PROJECT_MEDIA\s*:\s*allow",
        RegexOptions.IgnoreCase);

static async Task<ApkMetadata?> ReadInstalledPackageAsync(
    string serial,
    string package)
{
    ProcessResult path =
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(serial)} shell pm path {EmulatorHost.Quote(package)}",
            timeout: TimeSpan.FromSeconds(30));
    if (path.ExitCode != 0 ||
        path.TimedOut ||
        !path.Output.Contains(
            $"package:",
            StringComparison.OrdinalIgnoreCase))
    {
        return null;
    }

    ProcessResult result =
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(serial)} shell dumpsys package {EmulatorHost.Quote(package)}",
            timeout: TimeSpan.FromSeconds(30));
    if (result.ExitCode != 0 ||
        result.TimedOut)
        return null;
    Match code =
        Regex.Match(
            result.Output,
            @"versionCode=(?<code>\d+)",
            RegexOptions.IgnoreCase);
    Match version =
        Regex.Match(
            result.Output,
            @"versionName=(?<version>[^\s]+)",
            RegexOptions.IgnoreCase);
    return code.Success &&
        version.Success &&
        long.TryParse(
            code.Groups["code"].Value,
            out long versionCode)
            ? new ApkMetadata(
                package,
                versionCode,
                version.Groups["version"].Value)
            : null;
}

static async Task<bool> WaitForPackageManagerAsync(
    string serial,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    Stopwatch stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < timeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProcessResult result =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(serial)} shell pm list packages",
                timeout: TimeSpan.FromSeconds(15));
        if (!result.TimedOut &&
            result.ExitCode == 0 &&
            result.Output.Contains(
                "package:",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        await Task.Delay(
            500,
            cancellationToken);
    }
    return false;
}

static async Task<bool> WaitForAgentServiceAsync(
    string serial,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    Stopwatch stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < timeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProcessResult result =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(serial)} shell dumpsys activity services tdg.MultiquestAgent",
                timeout: TimeSpan.FromSeconds(20));
        if (!result.TimedOut &&
            result.ExitCode == 0 &&
            result.Output.Contains(
                "tdg.MultiquestAgent/tdg.oculuswirelessadb.agent.AgentService",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        await Task.Delay(
            1_000,
            cancellationToken);
    }
    return false;
}

static async Task<bool> WaitForHealthAsync(
    string host,
    int port,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    using var client =
        new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
    Stopwatch stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < timeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using HttpResponseMessage response =
                await client.GetAsync(
                    $"http://{host}:{port}/health",
                    cancellationToken);
            string body =
                await response.Content.ReadAsStringAsync(
                    cancellationToken);
            if (response.IsSuccessStatusCode &&
                string.Equals(
                    body.Trim(),
                    "ok",
                    StringComparison.Ordinal))
            {
                return true;
            }
        }
        catch (HttpRequestException)
        {
        }
        catch (TaskCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
        }
        await Task.Delay(
            500,
            cancellationToken);
    }
    return false;
}

static bool ApkContainsNativeLibraries(string apk)
{
    using System.IO.Compression.ZipArchive archive =
        System.IO.Compression.ZipFile.OpenRead(apk);
    return archive.Entries.Any(entry =>
        entry.FullName.StartsWith(
            "lib/",
            StringComparison.Ordinal));
}

static async Task ForwardAsync(
    EmulatorRunState state,
    EmulatorInstanceState instance)
{
    ProcessResult http =
        await EmulatorHost.RunAsync(
        EmulatorHost.Adb,
        $"-s {EmulatorHost.Quote(instance.Serial)} forward " +
        $"tcp:{instance.HttpHostPort} tcp:18080",
        timeout: TimeSpan.FromSeconds(30));
    if (http.ExitCode != 0 || http.TimedOut)
        throw new InvalidOperationException(
            $"HTTP forward failed: {http.Output}");
    ProcessResult rtsp =
        await EmulatorHost.RunAsync(
        EmulatorHost.Adb,
        $"-s {EmulatorHost.Quote(instance.Serial)} forward " +
        $"tcp:{instance.RtspHostPort} tcp:8554",
        timeout: TimeSpan.FromSeconds(30));
    if (rtsp.ExitCode != 0 || rtsp.TimedOut)
    {
        await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(instance.Serial)} forward --remove tcp:{instance.HttpHostPort}",
            timeout: TimeSpan.FromSeconds(20));
        throw new InvalidOperationException(
            $"RTSP forward failed: {rtsp.Output}");
    }
    state.Forwards.Add(
        $"{instance.Serial}:tcp:{instance.HttpHostPort}");
    state.Forwards.Add(
        $"{instance.Serial}:tcp:{instance.RtspHostPort}");
}

static async Task<bool> WaitForEmulatorBootAsync(
    Process process,
    string serial,
    TimeSpan timeout,
    CancellationToken cancellationToken)
{
    Stopwatch stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < timeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (process.HasExited)
            return false;
        string[] devices =
            await EmulatorHost.ListAdbDevicesAsync();
        if (devices.Contains(
                serial,
                StringComparer.OrdinalIgnoreCase) &&
            await EmulatorHost.WaitForBootAsync(
                serial,
                TimeSpan.FromSeconds(10),
                cancellationToken))
        {
            return true;
        }
        await Task.Delay(
            2_000,
            cancellationToken);
    }
    return false;
}

static async Task<bool> StopStateAsync(
    EmulatorRunState state,
    bool keepState)
{
    state.CleanupFailures.Clear();
    foreach (EmulatorInstanceState instance in state.Instances)
    {
        if (!ProcessAliveAndOwned(instance))
        {
            if (state.Forwards.Any(value =>
                    value.StartsWith(
                        instance.Serial + ":",
                        StringComparison.OrdinalIgnoreCase)))
            {
                state.CleanupFailures.Add(
                    $"{instance.Serial}: process exited before owned forwards were verified removed");
            }
            continue;
        }
        ProcessResult avdName =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(instance.Serial)} emu avd name",
                timeout: TimeSpan.FromSeconds(20));
        string activeAvd =
            avdName.Output
                .Split(
                    ['\r', '\n'],
                    StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?
                .Trim() ??
            string.Empty;
        if (!string.Equals(
                activeAvd,
                instance.AvdName,
                StringComparison.OrdinalIgnoreCase))
        {
            state.CleanupFailures.Add(
                $"{instance.Serial}: AVD identity mismatch '{activeAvd}' != '{instance.AvdName}'");
            continue;
        }
        foreach (int port in
                 new[]
                 {
                     instance.HttpHostPort,
                     instance.RtspHostPort
                 })
        {
            if (port > 0)
            {
                ProcessResult result =
                    await EmulatorHost.RunAsync(
                    EmulatorHost.Adb,
                    $"-s {EmulatorHost.Quote(instance.Serial)} forward --remove tcp:{port}",
                    timeout: TimeSpan.FromSeconds(20));
                if (result.ExitCode != 0 &&
                    !result.Output.Contains(
                        "not found",
                        StringComparison.OrdinalIgnoreCase))
                {
                    state.CleanupFailures.Add(
                        $"{instance.Serial} forward {port}: {result.Output.Trim()}");
                }
            }
        }
        ProcessResult stop =
            await EmulatorHost.RunAsync(
            EmulatorHost.Adb,
            $"-s {EmulatorHost.Quote(instance.Serial)} emu kill",
            timeout: TimeSpan.FromSeconds(20));
        if (stop.TimedOut)
        {
            state.CleanupFailures.Add(
                $"{instance.Serial}: emu kill timeout");
        }
        else if (stop.ExitCode != 0)
        {
            state.CleanupFailures.Add(
                $"{instance.Serial}: emu kill failed: {stop.Output.Trim()}");
        }
        if (!ProcessAliveAndOwned(instance))
            continue;
        try
        {
            using Process process =
                Process.GetProcessById(
                    instance.ProcessId);
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync()
                .WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
            state.CleanupFailures.Add(
                $"{instance.Serial}: PID {instance.ProcessId} access denied");
        }
        if (ProcessAliveAndOwned(instance))
            state.CleanupFailures.Add(
                $"{instance.Serial}: PID {instance.ProcessId} still running");
    }
    bool success = state.CleanupFailures.Count == 0;
    if (!keepState && success)
        DeleteState(state.ManagerRoot);
    else
        SaveState(state);
    return success;
}

static bool ProcessAliveAndOwned(
    EmulatorInstanceState instance)
{
    try
    {
        using Process process =
            Process.GetProcessById(
                instance.ProcessId);
        return !process.HasExited &&
            process.ProcessName.Equals(
                instance.ProcessName,
                StringComparison.OrdinalIgnoreCase) &&
            Math.Abs(
                (process.StartTime.ToUniversalTime() -
                 instance.ProcessStartedUtc.UtcDateTime)
                .TotalSeconds) < 2;
    }
    catch
    {
        return false;
    }
}

static async Task<string?> ResolveGpuModeAsync(
    string? requestedMode,
    EmulatorTestReport report)
{
    ProcessResult help =
        await EmulatorHost.RunAsync(
            EmulatorHost.Emulator,
            "-help-all",
            timeout: TimeSpan.FromSeconds(30));
    string[] supported =
        help.Output
            .Split(
                ['\r', '\n'],
                StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line =>
                line.Contains(
                    "->",
                    StringComparison.Ordinal))
            .Select(line =>
                line.Split(
                    [' ', '\t'],
                    2,
                    StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault())
            .Where(mode =>
                !string.IsNullOrWhiteSpace(mode))
            .Select(mode => mode!)
            .Where(mode =>
                mode is "auto" or
                    "host" or
                    "software" or
                    "lavapipe" or
                    "swiftshader" or
                    "swangle" or
                    "guest" or
                    "mesa" or
                    "angle" or
                    "swiftshader_indirect" or
                    "angle_indirect")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    string mode =
        string.IsNullOrWhiteSpace(requestedMode)
            ? "auto"
            : requestedMode.Trim().ToLowerInvariant();
    bool valid =
        help.ExitCode == 0 &&
        !help.TimedOut &&
        supported.Contains(
            mode,
            StringComparer.OrdinalIgnoreCase);
    AddScenario(
        report,
        "GPU 렌더링",
        valid ? "PASS" : "FAIL",
        valid
            ? $"mode={mode}, supported={string.Join(',', supported)}"
            : $"mode={mode}, supported={string.Join(',', supported)}; output={TakeTail(help.Output, 5)}");
    return valid ? mode : null;
}

static bool IsPositiveAccelerationResult(
    ProcessResult result)
{
    if (result.ExitCode != 0 ||
        result.TimedOut)
    {
        return false;
    }

    string text = result.Output;
    if (text.Contains(
            "not installed",
            StringComparison.OrdinalIgnoreCase) ||
        text.Contains(
            "not usable",
            StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    return text.Contains(
            "installed and usable",
            StringComparison.OrdinalIgnoreCase) ||
        text.Contains(
            "KVM acceleration can be used",
            StringComparison.OrdinalIgnoreCase);
}

static bool IsResourceSafe(
    EmulatorResourceSample sample,
    EmulatorTestReport report,
    int projectedEmulators)
{
    double availableGb =
        sample.AvailableMemoryBytes /
        1024d / 1024d / 1024d;
    double usedPercent =
        sample.MemoryUsedPercent;
    double commitPercent =
        sample.CommitLimitBytes > 0
            ? sample.CommitUsedBytes *
                100d /
                sample.CommitLimitBytes
            : 0;
    const double emulatorRamGb = 1.5;
    const double emulatorDiskGb = 4;
    double projectedAvailableGb =
        availableGb -
        projectedEmulators * emulatorRamGb;
    double projectedDiskGb =
        sample.DiskFreeGigabytes -
        projectedEmulators * emulatorDiskGb;
    double projectedCommitPercent =
        sample.CommitLimitBytes > 0
            ? (sample.CommitUsedBytes +
                projectedEmulators *
                (long)(emulatorRamGb *
                    1024 * 1024 * 1024)) *
                100d /
                sample.CommitLimitBytes
            : 0;
    bool safe =
        projectedAvailableGb >= 4 &&
        usedPercent < 85 &&
        commitPercent < 90 &&
        projectedCommitPercent < 90 &&
        sample.CpuUsedPercent < 90 &&
        projectedDiskGb >= 10;
    report.Resources = sample;
    return safe;
}

static EmulatorTestReport NewReport(
    string mode,
    string[] args,
    string managerRoot,
    string agentRoot)
{
    string ownedAvdHome = Path.Combine(
        managerRoot,
        "TestResults",
        "AndroidAvd");
    Directory.CreateDirectory(ownedAvdHome);
    Environment.SetEnvironmentVariable(
        "ANDROID_AVD_HOME",
        ownedAvdHome);
    return new()
    {
        Mode = mode,
        RunId = Option(args, "--run-id") ??
            Guid.NewGuid().ToString("N"),
        ManagerSha = ReadGitSha(managerRoot),
        AgentSha = ReadGitSha(agentRoot),
        RequestedEmulators =
            IntOption(args, "--count", 1),
        Resources = EmulatorHost.SampleResources(
            Array.Empty<EmulatorInstanceState>())
    };
}

static EmulatorRunState NewState(
    EmulatorTestReport report,
    string managerRoot,
    string agentRoot)
{
    EmulatorRunState? active =
        LoadState(managerRoot);
    if (active != null &&
        active.Instances.Any(ProcessAliveAndOwned))
    {
        throw new InvalidOperationException(
            $"이미 활성 테스트 실행 {active.RunId}가 있습니다. " +
            "16-StopTestEmulators.cmd를 먼저 실행하세요.");
    }
    return new()
    {
        RunId = report.RunId,
        ManagerRoot = managerRoot,
        AgentRoot = agentRoot,
        OwnedByJobObject =
            report.Mode is "quick" or "stress"
    };
}

static void AddScenario(
    EmulatorTestReport report,
    string name,
    string status,
    string detail)
{
    Console.WriteLine(
        $"{status} {name}" +
        (string.IsNullOrWhiteSpace(detail)
            ? string.Empty
            : $" - {detail}"));
    report.Scenarios.Add(
        new EmulatorScenarioResult
        {
            Name = name,
            Status = status,
            Detail = detail
        });
}

static int WriteAndReturn(
    EmulatorTestReport report,
    string output,
    Stopwatch stopwatch,
    bool forcedFailure = false,
    bool failureOnFail = true)
{
    stopwatch.Stop();
    report.FinishedAtUtc = DateTimeOffset.UtcNow;
    EmulatorReportWriter.Write(
        report,
        output);
    Console.WriteLine(
        $"RESULT emulator={report.RunningEmulators} " +
        $"connected={report.ApkConnections} " +
        $"stableMax={report.StableMaximumEmulators} " +
        $"output={output}");
    bool fail = forcedFailure ||
        failureOnFail &&
        report.Scenarios.Any(
            scenario => scenario.Status == "FAIL");
    return fail ? 1 : 0;
}

static void ConfigureAvd(string name)
{
    string path = Path.Combine(
        EmulatorHost.AvdHome,
        $"{name}.avd",
        "config.ini");
    if (!File.Exists(path))
        throw new FileNotFoundException(
            $"AVD config를 찾지 못했습니다: {path}");
    string[] lines = File.ReadAllLines(path);
    var values = new Dictionary<string, string>
    {
        ["avd.ini.displayname"] = name,
        ["hw.cpu.ncore"] = "2",
        ["hw.ramSize"] = "1536",
        ["vm.heapSize"] = "192",
        ["hw.lcd.width"] = "720",
        ["hw.lcd.height"] = "1280",
        ["hw.lcd.density"] = "300",
        ["hw.audioInput"] = "no",
        ["hw.audioOutput"] = "no",
        ["hw.camera.back"] = "none",
        ["hw.camera.front"] = "none",
        ["showDeviceFrame"] = "no",
        ["disk.dataPartition.size"] = "3G",
        ["sdcard.size"] = "128M",
        ["hw.gpu.enabled"] = "yes",
        ["hw.gpu.mode"] = "auto"
    };
    foreach ((string key, string value) in values)
    {
        lines = lines
            .Where(line =>
                !IsAvdConfigKey(
                    line,
                    key))
            .Append($"{key}={value}")
            .ToArray();
    }
    File.WriteAllLines(path, lines);
}

static bool SystemImageIsInstalled(string package)
{
    string[] parts = package.Split(';');
    return parts.Length >= 2 &&
        Directory.Exists(
            Path.Combine(
                [
                    EmulatorHost.AndroidHome,
                    .. parts
                ]));
}

static string SystemImageRelativeDirectory(
    string package)
{
    return Path.Combine(
        package.Split(';'));
}

static string ReadAvdSystemImage(string name)
{
    string path = Path.Combine(
        EmulatorHost.AvdHome,
        $"{name}.avd",
        "config.ini");
    if (!File.Exists(path))
        return string.Empty;
    return File.ReadLines(path)
        .Where(line =>
            IsAvdConfigKey(
                line,
                "image.sysdir.1"))
        .Select(line =>
            line.Split(
                    '=',
                    2)[1]
                .Trim()
                .TrimEnd('\\', '/'))
        .FirstOrDefault() ??
        string.Empty;
}

static bool IsAvdConfigKey(
    string line,
    string key)
{
    string[] parts = line.Split('=', 2);
    return parts.Length == 2 &&
        parts[0].Trim().Equals(
            key,
            StringComparison.OrdinalIgnoreCase);
}

static bool AvdMatchesSystemImage(
    string name,
    string package)
{
    string expected =
        SystemImageRelativeDirectory(package)
            .Replace('/', '\\');
    string actual =
        ReadAvdSystemImage(name)
            .Replace('/', '\\')
            .TrimEnd('\\');
    return string.Equals(
        actual,
        expected,
        StringComparison.OrdinalIgnoreCase);
}

static void ArchiveOwnedAvd(
    string name,
    string managerRoot)
{
    string ownedAvdRoot =
        Path.GetFullPath(
            Path.Combine(
                managerRoot,
                "TestResults",
                "AndroidAvd"));
    string currentAvdRoot =
        Path.GetFullPath(
            EmulatorHost.AvdHome);
    if (!string.Equals(
            currentAvdRoot,
            ownedAvdRoot,
            StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            $"테스트 소유가 검증되지 않은 AVD HOME입니다: {currentAvdRoot}");
    }

    string archiveRoot =
        Path.Combine(
            currentAvdRoot,
            "Archived",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{name}");
    Directory.CreateDirectory(archiveRoot);
    string ini = Path.Combine(
        currentAvdRoot,
        name + ".ini");
    string data = Path.Combine(
        currentAvdRoot,
        name + ".avd");
    if (Directory.Exists(data))
    {
        Directory.Move(
            data,
            Path.Combine(
                archiveRoot,
                name + ".avd"));
    }
    if (File.Exists(ini))
    {
        File.Move(
            ini,
            Path.Combine(
                archiveRoot,
                name + ".ini"));
    }
}

static void RestoreArchivedIni(
    string name,
    string managerRoot)
{
    string ownedAvdRoot =
        Path.GetFullPath(
            Path.Combine(
                managerRoot,
                "TestResults",
                "AndroidAvd"));
    string currentAvdRoot =
        Path.GetFullPath(
            EmulatorHost.AvdHome);
    if (!string.Equals(
            currentAvdRoot,
            ownedAvdRoot,
            StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            $"테스트 소유가 검증되지 않은 AVD HOME입니다: {currentAvdRoot}");
    }
    string archiveRoot =
        Path.Combine(
            currentAvdRoot,
            "Archived");
    string? archivedIni =
        Directory.Exists(archiveRoot)
            ? Directory.GetDirectories(
                    archiveRoot,
                    $"*-{name}")
                .OrderByDescending(
                    Path.GetFileName)
                .Select(directory =>
                    Path.Combine(
                        directory,
                        name + ".ini"))
                .FirstOrDefault(File.Exists)
            : null;
    if (archivedIni == null)
        throw new FileNotFoundException(
            $"복구 가능한 AVD INI가 없습니다: {name}");
    File.Move(
        archivedIni,
        Path.Combine(
            currentAvdRoot,
            name + ".ini"));
}

static string FindPreferredSystemImage()
{
    string root = Path.Combine(
        EmulatorHost.AndroidHome,
        "system-images");
    string[] packages =
    [
        "system-images;android-34;google_apis;x86_64",
        "system-images;android-34;google_apis_playstore;x86_64",
        "system-images;android-37.0;google_apis_playstore;x86_64"
    ];
    foreach (string package in packages)
    {
        string[] parts = package.Split(';');
        string directory = Path.Combine(
            [
                root,
                .. parts.Skip(1)
            ]);
        if (Directory.Exists(directory))
            return package;
    }
    throw new InvalidOperationException(
        "x86_64 시스템 이미지가 없습니다. " +
        "system-images;android-34;google_apis;x86_64 설치와 라이선스 동의가 필요합니다.");
}

static string GetAvdDataPath(string name) =>
    Path.Combine(
        EmulatorHost.AvdHome,
        $"{name}.avd");

static bool AvdExists(string name) =>
    File.Exists(
        Path.Combine(
            EmulatorHost.AvdHome,
            $"{name}.ini"));

static void SaveState(EmulatorRunState state)
{
    string path =
        ActiveStatePath(state.ManagerRoot);
    Directory.CreateDirectory(
        Path.GetDirectoryName(path)!);
    File.WriteAllText(
        path,
        JsonSerializer.Serialize(
            state,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy =
                    JsonNamingPolicy.CamelCase
            }));
}

static EmulatorRunState? LoadState(
    string managerRoot)
{
    string path =
        ActiveStatePath(managerRoot);
    if (!File.Exists(path))
        return null;
    return JsonSerializer.Deserialize<EmulatorRunState>(
        File.ReadAllText(path),
        new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
}

static void DeleteState(string managerRoot)
{
    string path =
        ActiveStatePath(managerRoot);
    if (File.Exists(path))
        File.Delete(path);
}

static string ActiveStatePath(
    string managerRoot) =>
    Path.Combine(
        Path.GetFullPath(managerRoot),
        "TestResults",
        "emulator-active.json");

static string ReadGitSha(string repository)
{
    try
    {
        ProcessResult result =
            EmulatorHost.RunAsync(
                    "git",
                    $"-C {EmulatorHost.Quote(repository)} rev-parse HEAD",
                    timeout: TimeSpan.FromSeconds(10))
                .GetAwaiter()
                .GetResult();
        return result.Output.Trim();
    }
    catch
    {
        return string.Empty;
    }
}

static string RequiredRoot(
    string[] args,
    string marker)
{
    string optionName = marker ==
        "MultiQuestAgent"
            ? "--agent-root"
            : "--manager-root";
    string? option = Option(args, optionName);
    if (!string.IsNullOrWhiteSpace(option))
        return Path.GetFullPath(option);
    DirectoryInfo?[] starts =
    [
        new DirectoryInfo(
            Directory.GetCurrentDirectory()),
        new DirectoryInfo(AppContext.BaseDirectory)
    ];
    foreach (DirectoryInfo? start in starts)
    {
        DirectoryInfo? directory = start;
        while (directory != null)
        {
            if (Directory.Exists(
                    Path.Combine(
                        directory.FullName,
                        marker)))
            {
                if (marker == "MultiQuestAgent")
                    return Path.Combine(
                        directory.FullName,
                        marker);
                return directory.FullName;
            }
            directory = directory.Parent;
        }
    }
    throw new DirectoryNotFoundException(
        $"저장소 루트를 찾지 못했습니다: {marker}");
}

static string OutputDirectory(
    string[] args,
    string name) =>
    Path.GetFullPath(
        Option(args, "--output") ??
        Path.Combine(
            RequiredRoot(
                args,
                "MultiQuest-Management"),
            "TestResults",
            DateTime.UtcNow.ToString(
                "yyyyMMdd-HHmmss"),
            name));

static string FindJava17Home()
{
    string? current =
        Environment.GetEnvironmentVariable(
            "JAVA_HOME");
    if (!string.IsNullOrWhiteSpace(current) &&
        File.Exists(
            Path.Combine(current, "bin", "java.exe")))
    {
        return current;
    }
    string root = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.ProgramFiles),
        "Eclipse Adoptium");
    return Directory.Exists(root)
        ? Directory.GetDirectories(root, "jdk-17*")
            .OrderDescending()
            .FirstOrDefault() ??
            throw new DirectoryNotFoundException(
                "Java 17을 찾지 못했습니다.")
        : throw new DirectoryNotFoundException(
            "Java 17을 찾지 못했습니다.");
}

static string MaskId(string value) =>
    value.Length > 8
        ? value[..4] +
          "••••" +
          value[^4..]
        : value;

static string TakeTail(
    string value,
    int lines) =>
    string.Join(
        Environment.NewLine,
        value.Split(
                Environment.NewLine,
                StringSplitOptions.RemoveEmptyEntries)
            .TakeLast(lines));

static string? Option(
    string[] args,
    string name)
{
    for (int index = 0; index < args.Length - 1; index++)
    {
        if (string.Equals(
                args[index],
                name,
                StringComparison.OrdinalIgnoreCase))
        {
            return args[index + 1];
        }
    }
    return null;
}

static bool HasOption(
    string[] args,
    string name) =>
    args.Any(value =>
        value.Equals(
            name,
            StringComparison.OrdinalIgnoreCase));

static int IntOption(
    string[] args,
    string name,
    int fallback) =>
    int.TryParse(
        Option(args, name),
        out int value)
        ? value
        : fallback;

sealed record ApkMetadata(
    string Package,
    long VersionCode,
    string VersionName);
