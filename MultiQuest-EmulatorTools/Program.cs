using System.Diagnostics;
using System.ComponentModel;
using System.Net.Sockets;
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
    string package =
        Option(args, "--system-image") ??
        FindPreferredSystemImage();
    var report = NewReport(
        "prepare",
        args,
        managerRoot,
        agentRoot);
    var stopwatch = Stopwatch.StartNew();
    for (int index = 1; index <= count; index++)
    {
        string name = $"MQ-Test-{index:D2}";
        string avdIni = Path.Combine(
            EmulatorHost.AvdHome,
            name + ".ini");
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

        ConfigureAvd(name, index);
        AddScenario(
            report,
            name,
            "PASS",
            $"image={package}, data={GetAvdDataPath(name)}");
    }
    return WriteAndReturn(report, output, stopwatch);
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
    string gpuMode =
        Option(args, "--gpu") ?? "swiftshader_indirect";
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
        gpuMode,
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
    EmulatorRunState? state = LoadState();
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
    var report = NewReport("D-apk-http", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    EmulatorRunState? state = LoadState();
    if (state == null || state.Instances.Count == 0)
    {
        AddScenario(
            report,
            "실제 APK HTTP",
            "SKIP",
            "실행 중인 MQ-Test 에뮬레이터가 없습니다.");
        return WriteAndReturn(report, output, stopwatch);
    }

    bool ok = await VerifyProductConnectionsAsync(
        state,
        report,
        output,
        launchManager: !HasOption(args, "--skip-manager"),
        CancellationToken.None);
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
    var report = NewReport("hybrid", args, managerRoot, agentRoot);
    var stopwatch = Stopwatch.StartNew();
    EmulatorRunState? state = LoadState();
    if (state == null || state.Instances.Count == 0)
    {
        AddScenario(
            report,
            "실제 APK + 가상 Agent 혼합",
            "SKIP",
            "실행 중인 MQ-Test 에뮬레이터가 없습니다.");
        return WriteAndReturn(report, output, stopwatch);
    }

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
                RtspPort = instance.RtspHostPort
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
    bool ok = discovered.Count ==
        realCount + virtualCount;
    AddScenario(
        report,
        "실제 APK + 가상 Agent 발견",
        ok ? "PASS" : "FAIL",
        $"real={realCount}, virtual={virtualCount}, discovered={discovered.Count}");
    return WriteAndReturn(
        report,
        output,
        stopwatch,
        forcedFailure: !ok);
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
        await RunPrepareAsync(
        [
            "--count", maximum.ToString(),
            "--manager-root", managerRoot,
            "--agent-root", agentRoot,
            "--output", Path.Combine(output, "prepare"),
            "--internal"
        ]);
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
                Option(args, "--gpu") ??
                    "swiftshader_indirect",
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
    EmulatorRunState? state = LoadState();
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
        int prepared = await RunPrepareAsync(
        [
            "--count", "1",
            "--manager-root", managerRoot,
            "--agent-root", agentRoot,
            "--output", Path.Combine(output, "prepare"),
            "--internal"
        ]);
        AddScenario(
            report,
            "AVD 준비",
            prepared == 0 ? "PASS" : "FAIL",
            "MQ-Test-01");
        bool started = await StartEmulatorsAsync(
            state,
            1,
            allowSoftware: HasOption(args, "--allow-software"),
            gpuMode: Option(args, "--gpu") ??
                "swiftshader_indirect",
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
            CancellationToken.None);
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
    string gpuMode,
    bool showWindow,
    WindowsOwnedProcessJob? job,
    List<Process> processes,
    EmulatorTestReport report,
    CancellationToken cancellationToken)
{
    bool accelUsable =
        await IsAccelerationAvailableAsync();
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
            gpuMode);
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
            $"serial={serial}, androidId={MaskId(instance.AndroidId)}, softwareAccel={!accelUsable}");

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
    report.RunningEmulators = state.Instances.Count;
    SaveState(state);
    return started == count;
}

static async Task<bool> InstallAndConnectAsync(
    EmulatorRunState state,
    string apk,
    EmulatorTestReport report,
    CancellationToken cancellationToken)
{
    int success = 0;
    foreach (EmulatorInstanceState instance in state.Instances)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
        instance.ApkInstalled = true;

        ProcessResult launched =
            await EmulatorHost.RunAsync(
                EmulatorHost.Adb,
                $"-s {EmulatorHost.Quote(instance.Serial)} shell am start -W -n " +
                "tdg.MultiquestAgent/tdg.oculuswirelessadb.MainActivity",
                timeout: TimeSpan.FromMinutes(1));
        if (launched.ExitCode != 0)
        {
            AddScenario(
                report,
                $"{instance.AvdName} 앱 실행",
                "FAIL",
                launched.Output.Trim());
            continue;
        }

        await ForwardAsync(
            state,
            instance);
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
        success++;
    }

    report.ApkConnections = success;
    report.RunningEmulators = state.Instances.Count;
    return success == state.Instances.Count &&
        state.Instances.Count > 0;
}

static async Task<bool> VerifyProductConnectionsAsync(
    EmulatorRunState state,
    EmulatorTestReport report,
    string output,
    bool launchManager,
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

        await VerifyRtspAsync(
            instance,
            report,
            cancellationToken);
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
    bool discoveredAll =
        discovered.Count == state.Instances.Count;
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
            bool launched =
                await LaunchManagerSmokeAsync(
                    managerExe,
                    manifestPath,
                    Path.Combine(
                        output,
                        "manager-process-data"),
                    cancellationToken);
            AddScenario(
                report,
                "실제 WPF 관리자 테스트 모드",
                launched ? "PASS" : "FAIL",
                launched
                    ? "manifest로 실제 Agent 상태를 수집하고 정상 종료했습니다."
                    : "프로세스가 조기에 종료되거나 제한 시간을 넘겼습니다.");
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
            cancellationToken);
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
    QuestAgentInfo? first =
        await AgentApi.GetStatusAsync(
            "127.0.0.1",
            instance.HttpHostPort,
            cancellationToken);
    if (first == null ||
        !string.Equals(
            first.StreamState,
            "RUNNING",
            StringComparison.OrdinalIgnoreCase) ||
        string.IsNullOrWhiteSpace(first.RtspUrl))
    {
        AddScenario(
            report,
            $"{instance.AvdName} E 실제 APK RTSP",
            "SKIP",
            $"streamState={first?.StreamState ?? "Unknown"}; MediaProjection 사용자 승인이 필요할 수 있습니다.");
        return;
    }

    await Task.Delay(1_000, cancellationToken);
    QuestAgentInfo? second =
        await AgentApi.GetStatusAsync(
            "127.0.0.1",
            instance.HttpHostPort,
            cancellationToken);
    if (second?.EncodedFrameCount <=
        first.EncodedFrameCount)
    {
        AddScenario(
            report,
            $"{instance.AvdName} E 실제 APK RTSP",
            "FAIL",
            "RUNNING 상태에서 encodedFrameCount가 증가하지 않았습니다.");
        return;
    }

    try
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(
            "127.0.0.1",
            instance.RtspHostPort,
            cancellationToken);
        instance.RtspConnected = true;
        AddScenario(
            report,
            $"{instance.AvdName} E 실제 APK RTSP",
            "PASS",
            $"frame={first.EncodedFrameCount}->{second?.EncodedFrameCount}, forwardedPort={instance.RtspHostPort}");
    }
    catch (SocketException ex)
    {
        AddScenario(
            report,
            $"{instance.AvdName} E 실제 APK RTSP",
            "FAIL",
            ex.Message);
    }
}

static async Task<bool> LaunchManagerSmokeAsync(
    string executable,
    string manifest,
    string dataRoot,
    CancellationToken cancellationToken)
{
    var startInfo = new ProcessStartInfo
    {
        FileName = executable,
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory =
            Path.GetDirectoryName(executable)!
    };
    startInfo.ArgumentList.Add("--mq-test-mode");
    startInfo.ArgumentList.Add("--mq-test-manifest");
    startInfo.ArgumentList.Add(manifest);
    startInfo.ArgumentList.Add("--mq-test-data-root");
    startInfo.ArgumentList.Add(dataRoot);
    startInfo.ArgumentList.Add("--mq-test-exit-after-ms");
    startInfo.ArgumentList.Add("5000");
    using Process process = Process.Start(startInfo) ??
        throw new InvalidOperationException(
            "WPF 관리자를 시작하지 못했습니다.");
    try
    {
        await Task.Delay(
            1_000,
            cancellationToken);
        if (process.HasExited)
            return false;
        await process.WaitForExitAsync(cancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20));
        return process.ExitCode == 0;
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
        DeleteState();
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

static async Task<bool> IsAccelerationAvailableAsync()
{
    if (!File.Exists(EmulatorHost.Emulator))
        return false;
    ProcessResult result =
        await EmulatorHost.RunAsync(
            EmulatorHost.Emulator,
            "-accel-check",
            timeout: TimeSpan.FromSeconds(30));
    return IsPositiveAccelerationResult(result);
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
    EmulatorRunState? active = LoadState();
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

static void ConfigureAvd(
    string name,
    int index)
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
        ["hw.gpu.mode"] = "swiftshader_indirect"
    };
    foreach ((string key, string value) in values)
    {
        lines = lines
            .Where(line =>
                !line.StartsWith(
                    key + "=",
                    StringComparison.OrdinalIgnoreCase))
            .Append($"{key}={value}")
            .ToArray();
    }
    File.WriteAllLines(path, lines);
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
    string path = ActiveStatePath();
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

static EmulatorRunState? LoadState()
{
    string path = ActiveStatePath();
    if (!File.Exists(path))
        return null;
    return JsonSerializer.Deserialize<EmulatorRunState>(
        File.ReadAllText(path),
        new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
}

static void DeleteState()
{
    string path = ActiveStatePath();
    if (File.Exists(path))
        File.Delete(path);
}

static string ActiveStatePath() =>
    Path.Combine(
        RequiredRoot(
            [],
            "MultiQuest-Management"),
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
