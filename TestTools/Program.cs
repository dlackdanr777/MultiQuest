using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MultiQuest.TestTools;

return args.FirstOrDefault()?.ToLowerInvariant() switch
{
    "environment" => await RunEnvironmentAsync(args.Skip(1).ToArray()),
    "real-device" => await RunRealDeviceSafelyAsync(args.Skip(1).ToArray()),
    "video" => await RunVideoAsync(args.Skip(1).ToArray()),
    "local-video" => await RunLocalVideoAsync(args.Skip(1).ToArray()),
    _ => PrintUsage()
};

static int PrintUsage()
{
    Console.Error.WriteLine(
        "사용법: dotnet run --project TestTools -- " +
        "environment|real-device|video|local-video [옵션]");
    return 2;
}

static async Task<int> RunLocalVideoAsync(string[] args)
{
    string output = Option(args, "--output") ??
        Path.Combine(
            "TestResults",
            "local-video");
    int rtspPort =
        IntOption(args, "--rtsp-port", 24554);
    int rtpPort =
        IntOption(args, "--rtp-port", 24600);
    int durationSeconds =
        IntOption(args, "--duration-seconds", 0);
    string profileName =
        Option(args, "--profile") ??
        "640x360-12";
    string sourceId =
        Option(args, "--source-id") ??
        "LOCAL-A";
    string ffmpegPath =
        Option(args, "--ffmpeg") ??
        string.Empty;
    LocalVideoProfile profile =
        LocalVideoProfile.Parse(profileName);
    Directory.CreateDirectory(output);

    await using var source =
        new LoopbackRtspSource(
            new LoopbackRtspSourceOptions
            {
                RtspPort = rtspPort,
                RtpPort = rtpPort,
                SourceId = sourceId,
                Profile = profile,
                FfmpegPath = ffmpegPath,
                OutputDirectory = output
            });
    using var stop =
        new CancellationTokenSource();
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        stop.Cancel();
    };

    try
    {
        await source.StartAsync(stop.Token);
        await File.WriteAllTextAsync(
            Path.Combine(
                output,
                "local-video.json"),
            JsonSerializer.Serialize(
                new
                {
                    readyAtUtc = DateTime.UtcNow,
                    sourceId,
                    source.Url,
                    source.RtspPort,
                    source.RtpPort,
                    source.Generation,
                    Profile = profile
                },
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
        Console.WriteLine(
            $"READY url={source.Url} " +
            $"profile={profile.Name} " +
            $"pid={source.EncoderProcessId}");

        if (durationSeconds > 0)
        {
            await Task.Delay(
                TimeSpan.FromSeconds(
                    durationSeconds),
                stop.Token);
        }
        else
        {
            await Task.Delay(
                Timeout.InfiniteTimeSpan,
                stop.Token);
        }
    }
    catch (OperationCanceledException)
        when (stop.IsCancellationRequested)
    {
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(
            $"FAIL local RTSP source: " +
            $"{ex.GetType().Name}: {ex.Message}");
        await File.WriteAllTextAsync(
            Path.Combine(
                output,
                "local-video-error.json"),
            JsonSerializer.Serialize(
                new
                {
                    failedAtUtc = DateTime.UtcNow,
                    sourceId,
                    Error = ex.Message
                },
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
        return 1;
    }

    Console.WriteLine(
        $"STOPPED frames={source.PublishedFrameCount} " +
        $"error={source.LastError}");
    return 0;
}

static int IntOption(
    string[] args,
    string name,
    int fallback) =>
    int.TryParse(Option(args, name), out int value)
        ? value
        : fallback;

static async Task<int> RunEnvironmentAsync(string[] args)
{
    string managerRoot = Option(args, "--manager-root") ??
        FindParent(args, "MultiQuest-Management");
    string agentRoot = Option(args, "--agent-root") ??
        FindParent(args, "MultiQuestAgent");
    string output = Option(args, "--output") ??
        Path.Combine("TestResults", "environment");
    bool java17 = TryFindJava17(out string javaPath, out string javaVersion);
    string androidHome = ResolveAndroidHome(agentRoot);
    var checks = new List<EnvironmentCheck>();

    checks.Add(await CheckCommandAsync("git", "required"));
    checks.Add(await CheckCommandAsync("dotnet", "required"));
    checks.Add(new EnvironmentCheck("Java 17+", java17 ? "OK" : "MISSING", "required", javaVersion, javaPath));
    checks.Add(await CheckAndroidAsync(androidHome, agentRoot));
    checks.Add(new EnvironmentCheck(
        "WPF runtime",
        File.Exists(Path.Combine(managerRoot, "MultiQuest-Management.sln")) ? "OK" : "MISSING",
        "required",
        ".NET 8 Windows Desktop",
        managerRoot));
    string nugetRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".nuget",
        "packages");
    string libVlcPackage = Path.Combine(
        nugetRoot,
        "videolan.libvlc.windows",
        "3.0.23.1");
    bool libVlcSharp =
        Directory.Exists(Path.Combine(nugetRoot, "libvlcsharp.wpf", "3.10.0"));
    bool zeroconf =
        Directory.Exists(Path.Combine(nugetRoot, "zeroconf", "3.7.16"));
    bool nativeVlc = Directory.Exists(libVlcPackage) &&
        Directory.EnumerateFiles(
                libVlcPackage,
                "libvlc.dll",
                SearchOption.AllDirectories)
            .Any();
    checks.Add(new EnvironmentCheck(
        "NuGet / LibVLCSharp / native VLC",
        libVlcSharp && zeroconf && nativeVlc ? "OK" : "RESTORE",
        "required",
        $"LibVLCSharp={libVlcSharp}, nativeVlc={nativeVlc}, Zeroconf={zeroconf}"));
    checks.Add(await CheckGradleAsync(agentRoot, javaPath, androidHome));
    checks.Add(await CheckMediaCommandAsync(
        "ffmpeg",
        managerRoot,
        "optional"));
    checks.Add(await CheckMediaCommandAsync(
        "ffprobe",
        managerRoot,
        "optional"));
    checks.Add(await CheckLocalRtspAsync(managerRoot));
    checks.Add(await CheckCommandAsync("adb", "optional"));

    var payload = new
    {
        checkedAtUtc = DateTime.UtcNow,
        os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        architecture =
            System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
        managerRoot,
        agentRoot,
        javaPath,
        javaHome = java17 ? Directory.GetParent(javaPath)?.Parent?.FullName : null,
        androidHome,
        checks
    };
    Directory.CreateDirectory(output);
    string json = JsonSerializer.Serialize(
        payload,
        new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(Path.Combine(output, "environment.json"), json);
    File.WriteAllLines(
        Path.Combine(output, "environment.txt"),
        checks.Select(check =>
            $"{check.Status.PadRight(8)} {check.Importance.PadRight(8)} {check.Name} - {check.Detail}"));
    foreach (EnvironmentCheck check in checks)
        Console.WriteLine(
            $"{check.Status,-8} {check.Importance,-8} {check.Name} - {check.Detail}");

    return checks.Any(check =>
        check.Importance == "required" &&
        check.Status is "MISSING" or "FAIL")
        ? 1
        : 0;
}

static async Task<int> RunRealDeviceAsync(string[] args)
{
    string? endpoint = Option(args, "--endpoint") ?? Option(args, "--host");
    string output = Option(args, "--output") ??
        Path.Combine("TestResults", "real-device");
    if (string.IsNullOrWhiteSpace(endpoint))
    {
        Console.WriteLine("SKIP 실제 Quest가 명시되지 않았습니다.");
        await FileWriteAsync(output, "SKIP 실제 Quest가 명시되지 않았습니다.");
        return 0;
    }

    ParseEndpoint(endpoint, out string host, out int port);
    bool allowStateChange = HasOption(args, "--allow-state-change");
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
    ContractProbeResult first = await AgentHttpContract.ProbeAsync(client, host, port);
    if (first.StatusCode != 200)
    {
        Console.Error.WriteLine($"FAIL /status HTTP {first.StatusCode}");
        return 1;
    }
    using HttpResponseMessage health = await client.GetAsync(
        $"http://{host}:{port}/health");
    if (!health.IsSuccessStatusCode ||
        (await health.Content.ReadAsStringAsync()).Trim() != "ok")
    {
        Console.Error.WriteLine("FAIL /health 응답이 ok가 아닙니다.");
        return 1;
    }
    await Task.Delay(1_000);
    ContractProbeResult second = await AgentHttpContract.ProbeAsync(client, host, port);
    if (second.StatusCode != 200 ||
        !first.Contract.IsValid ||
        !second.Contract.IsValid)
    {
        Console.Error.WriteLine(
            "FAIL API 계약: " +
            string.Join("; ", first.Contract.Errors.Concat(second.Contract.Errors)));
        return 1;
    }

    using JsonDocument before = JsonDocument.Parse(first.StatusJson);
    using JsonDocument after = JsonDocument.Parse(second.StatusJson);
    long beforeFrame = before.RootElement.GetProperty("encodedFrameCount").GetInt64();
    long afterFrame = after.RootElement.GetProperty("encodedFrameCount").GetInt64();
    string streamState = before.RootElement
        .GetProperty("streamState")
        .GetString() ?? string.Empty;
    string rtspUrl = before.RootElement
        .GetProperty("rtspUrl")
        .GetString() ?? string.Empty;
    bool frameIncreased = afterFrame > beforeFrame;
    bool running = string.Equals(
        streamState,
        "RUNNING",
        StringComparison.OrdinalIgnoreCase);
    if (running && !frameIncreased)
    {
        Console.Error.WriteLine("FAIL RUNNING 상태에서 프레임 수가 증가하지 않았습니다.");
        return 1;
    }
    if (running &&
        (!Uri.TryCreate(rtspUrl, UriKind.Absolute, out Uri? rtspUri) ||
         !string.Equals(
             rtspUri?.Scheme,
             "rtsp",
             StringComparison.OrdinalIgnoreCase)))
    {
        Console.Error.WriteLine("FAIL RUNNING 상태의 RTSP URL이 유효하지 않습니다.");
        return 1;
    }
    string stateChange = Option(args, "--command") ?? string.Empty;
    if (!string.IsNullOrWhiteSpace(stateChange) && !allowStateChange)
    {
        Console.Error.WriteLine(
            "상태 변경 명령은 --allow-state-change가 명시된 경우에만 실행할 수 있습니다.");
        return 2;
    }

    string? stateChangeResponse = null;
    int? stateChangeStatus = null;
    if (!string.IsNullOrWhiteSpace(stateChange))
    {
        (string path, string json) = BuildStateChangeRequest(
            stateChange,
            args);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"http://{host}:{port}{path}")
        {
            Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json")
        };
        using HttpResponseMessage response = await client.SendAsync(request);
        stateChangeStatus = (int)response.StatusCode;
        stateChangeResponse = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            return 1;
    }

    var result = new
    {
        testedAtUtc = DateTime.UtcNow,
        endpoint = $"{host}:{port}",
        apiVersion = 7,
        contract = "PASS",
        statusElapsedMs = new[]
        {
            first.ElapsedMilliseconds,
            second.ElapsedMilliseconds
        },
        verificationLevel = running ? "C-frame-growth" : "C-status-only",
        frameIncreased,
        frameCheck = running ? "PASS" : "SKIP",
        streamState,
        rtspUrl,
        readOnly = string.IsNullOrWhiteSpace(stateChange),
        requestedStateChange = stateChange,
        stateChangeExecuted = !string.IsNullOrWhiteSpace(stateChange),
        stateChangeStatus,
        stateChangeResponse
    };
    await FileWriteAsync(
        output,
        JsonSerializer.Serialize(
            result,
            new JsonSerializerOptions { WriteIndented = true }),
        "real-device.json");
    Console.WriteLine(
        $"PASS {host}:{port} 계약 확인, " +
        $"state={streamState}, frameCheck={result.frameCheck}");
    return 0;
}

static async Task<int> RunRealDeviceSafelyAsync(string[] args)
{
    string output = Option(args, "--output") ??
        Path.Combine("TestResults", "real-device");
    try
    {
        return await RunRealDeviceAsync(args);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(
            $"FAIL 실제 기기 검사: {ex.GetType().Name}: {ex.Message}");
        await FileWriteAsync(
            output,
            JsonSerializer.Serialize(
                new
                {
                    testedAtUtc = DateTime.UtcNow,
                    status = "FAIL",
                    error = ex.GetType().Name,
                    message = ex.Message
                },
                new JsonSerializerOptions { WriteIndented = true }),
            "real-device.json");
        return 1;
    }
}

static async Task<int> RunVideoAsync(string[] args)
{
    string output = Option(args, "--output") ??
        Path.Combine("TestResults", "video");
    string endpoint = Option(args, "--rtsp") ?? string.Empty;
    string profile = Option(args, "--profile") ?? "custom";
    bool ffmpeg = TryResolveMediaCommand(
        "ffmpeg",
        out string ffmpegPath);
    if (!ffmpeg || string.IsNullOrWhiteSpace(endpoint))
    {
        string reason = !ffmpeg
            ? "FFmpeg가 설치되지 않았습니다."
            : "RTSP endpoint가 지정되지 않았습니다.";
        Console.WriteLine($"SKIP {reason}");
        await FileWriteAsync(output, $"SKIP {reason}");
        return 0;
    }

    (int width, int height, double fps)? expected =
        profile.ToLowerInvariant() switch
        {
            "480x270-10" => (480, 270, 10),
            "640x360-12" => (640, 360, 12),
            "960x540-10" => (960, 540, 10),
            "960x540-15" => (960, 540, 15),
            "custom" => null,
            _ => throw new ArgumentException(
                "지원하지 않는 --profile입니다. " +
                "480x270-10, 640x360-12, 960x540-10, " +
                "960x540-15 또는 custom을 사용하세요.")
        };
    string probeJson = string.Empty;
    bool profileMatched = expected == null;
    if (TryResolveMediaCommand(
            "ffprobe",
            out string ffprobePath))
    {
        ProcessResult metadata = await RunProcessAsync(
            ffprobePath,
            $"-v error -select_streams v:0 " +
            $"-show_entries stream=width,height,r_frame_rate " +
            $"-of json -rw_timeout 3000000 -rtsp_transport tcp \"{endpoint}\"",
            timeout: TimeSpan.FromSeconds(10));
        probeJson = metadata.Output;
        if (metadata.ExitCode == 0 &&
            expected != null)
        {
            int jsonStart = probeJson.IndexOf('{');
            if (jsonStart >= 0)
            {
                using JsonDocument document = JsonDocument.Parse(
                    probeJson[jsonStart..]);
                JsonElement stream = document.RootElement
                    .GetProperty("streams")[0];
                int actualWidth = stream.GetProperty("width").GetInt32();
                int actualHeight = stream.GetProperty("height").GetInt32();
                string[] rate = stream.GetProperty("r_frame_rate")
                    .GetString()!
                    .Split('/');
                double actualFps =
                    double.Parse(rate[0]) / double.Parse(rate[1]);
                profileMatched =
                    actualWidth == expected.Value.width &&
                    actualHeight == expected.Value.height &&
                    Math.Abs(actualFps - expected.Value.fps) < 0.01;
            }
        }
    }

    ProcessResult probe = await RunProcessAsync(
        ffmpegPath,
        $"-hide_banner -nostats -rw_timeout 3000000 " +
        $"-rtsp_transport tcp -i \"{endpoint}\" -t 3 -f null -",
        timeout: TimeSpan.FromSeconds(15));
    await FileWriteAsync(
        output,
        JsonSerializer.Serialize(
            new
            {
                testedAtUtc = DateTime.UtcNow,
                kind = "B-local-rtsp",
                endpoint,
                profile,
                expected,
                profileMatched,
                exitCode = probe.ExitCode,
                cpuSeconds = probe.CpuSeconds,
                peakWorkingSetMb = probe.PeakWorkingSetMb,
                ffprobe = probeJson,
                output = probe.Output.Split(Environment.NewLine).TakeLast(30)
            },
            new JsonSerializerOptions { WriteIndented = true }),
        "video.json");
    return probe.ExitCode == 0 &&
        !probe.TimedOut &&
        profileMatched
            ? 0
            : 1;
}

static async Task<EnvironmentCheck> CheckAndroidAsync(
    string androidHome,
    string agentRoot)
{
    bool platform35 = File.Exists(
        Path.Combine(androidHome, "platforms", "android-35", "android.jar"));
    bool tools35 = File.Exists(
        Path.Combine(androidHome, "build-tools", "35.0.0", "aapt2.exe"));
    bool localProperties = File.Exists(
        Path.Combine(agentRoot, "local.properties"));
    bool success = platform35 && tools35;
    await Task.CompletedTask;
    return new EnvironmentCheck(
        "Android SDK 35 / Build Tools 35.0.0",
        success ? "OK" : "MISSING",
        "required",
        $"platform={platform35}, buildTools={tools35}, local.properties={localProperties}",
        androidHome);
}

static async Task<EnvironmentCheck> CheckGradleAsync(
    string agentRoot,
    string javaPath,
    string androidHome)
{
    string wrapper = Path.Combine(agentRoot, "gradlew.bat");
    if (!File.Exists(wrapper))
        return new EnvironmentCheck(
            "Gradle Wrapper",
            "MISSING",
            "required",
            "gradlew.bat가 없습니다.",
            agentRoot);

    if (string.IsNullOrWhiteSpace(javaPath) ||
        !Directory.Exists(androidHome))
    {
        return new EnvironmentCheck(
            "Gradle Wrapper",
            "BLOCKED",
            "required",
            "Java 또는 Android SDK가 없습니다.",
            agentRoot);
    }

    ProcessResult result = await RunProcessAsync(
        wrapper,
        "--version",
        agentRoot,
        new Dictionary<string, string>
        {
            ["JAVA_HOME"] = Directory.GetParent(javaPath)!.Parent!.FullName,
            ["ANDROID_HOME"] = androidHome,
            ["ANDROID_SDK_ROOT"] = androidHome
        });
    return new EnvironmentCheck(
        "Gradle Wrapper",
        result.ExitCode == 0 ? "OK" : "FAIL",
        "required",
        FirstOutputLine(result.Output),
        wrapper);
}

static async Task<EnvironmentCheck> CheckCommandAsync(
    string command,
    string importance)
{
    bool found = TryResolveCommand(command, out string path);
    if (!found)
        return new EnvironmentCheck(command, "MISSING", importance, string.Empty);
    ProcessResult result = await RunProcessAsync(command, "--version");
    return new EnvironmentCheck(
        command,
        result.ExitCode == 0 || result.Output.Length > 0 ? "OK" : "FAIL",
        importance,
        FirstOutputLine(result.Output),
        path);
}

static async Task<EnvironmentCheck> CheckMediaCommandAsync(
    string command,
    string managerRoot,
    string importance)
{
    bool found = TryResolveMediaCommand(
        command,
        out string path,
        managerRoot);
    if (!found)
    {
        return new EnvironmentCheck(
            command,
            "MISSING",
            importance,
            $"PATH 또는 {Path.Combine(managerRoot, "TestTools", "LocalTools", command + ".exe")}를 찾지 못했습니다.");
    }

    ProcessResult result = await RunProcessAsync(path, "-version");
    return new EnvironmentCheck(
        command,
        result.ExitCode == 0 || result.Output.Length > 0
            ? "OK"
            : "FAIL",
        importance,
        FirstOutputLine(result.Output),
        path);
}

static async Task<EnvironmentCheck> CheckLocalRtspAsync(
    string managerRoot)
{
    bool server = TryResolveMediaCommand(
        "mediamtx",
        out string serverPath,
        managerRoot);
    string endpoint =
        Environment.GetEnvironmentVariable(
            "MQ_RTSP_TEST_ENDPOINT") ?? string.Empty;
    bool endpointSet =
        Uri.TryCreate(
            endpoint,
            UriKind.Absolute,
            out Uri? uri) &&
        string.Equals(
            uri?.Scheme,
            "rtsp",
            StringComparison.OrdinalIgnoreCase);
    bool live = false;
    string detail = $"MediaMTX={server}, endpoint={endpointSet}";
    if (server &&
        endpointSet &&
        TryResolveMediaCommand(
            "ffmpeg",
            out string ffmpegPath,
            managerRoot))
    {
        ProcessResult probe = await RunProcessAsync(
            ffmpegPath,
            $"-hide_banner -nostats -rw_timeout 3000000 " +
            $"-rtsp_transport tcp -i \"{endpoint}\" " +
            $"-frames:v 1 -f null -",
            timeout: TimeSpan.FromSeconds(10));
        live = probe.ExitCode == 0 &&
            !probe.TimedOut;
        detail += live
            ? ", liveStream=True"
            : ", liveStream=False";
    }

    return new EnvironmentCheck(
        "Local RTSP 송출 준비",
        server && endpointSet && live
            ? "OK"
            : "PREPARE",
        "optional",
        detail,
        serverPath);
}

static bool TryFindJava17(out string javaPath, out string version)
{
    javaPath = string.Empty;
    version = string.Empty;
    string[] candidates =
    [
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Eclipse Adoptium", "jdk-17.0.21.10002-hotspot", "bin", "java.exe"),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Android", "Android Studio", "jbr", "bin", "java.exe")
    ];
    string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
    if (!string.IsNullOrWhiteSpace(javaHome))
        candidates = [Path.Combine(javaHome, "bin", "java.exe"), .. candidates];

    foreach (string candidate in candidates.Where(File.Exists))
    {
        ProcessResult result = RunProcessAsync(candidate, "-version").GetAwaiter().GetResult();
        string first = FirstOutputLine(result.Output);
        if (first.Contains("17", StringComparison.OrdinalIgnoreCase) ||
            first.Contains("openjdk version \"2", StringComparison.OrdinalIgnoreCase))
        {
            javaPath = candidate;
            version = first;
            return true;
        }
    }

    return false;
}

static string ResolveAndroidHome(string agentRoot)
{
    string? environment = Environment.GetEnvironmentVariable("ANDROID_HOME") ??
        Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
    if (!string.IsNullOrWhiteSpace(environment))
        return environment;
    string localProperties = Path.Combine(agentRoot, "local.properties");
    if (File.Exists(localProperties))
    {
        foreach (string line in File.ReadAllLines(localProperties))
        {
            if (!line.StartsWith("sdk.dir=", StringComparison.OrdinalIgnoreCase))
                continue;
            return line[8..].Replace("\\\\", "\\").Replace("\\:", ":");
        }
    }
    return Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Android", "Sdk");
}

static async Task<ProcessResult> RunProcessAsync(
    string fileName,
    string arguments,
    string? workingDirectory = null,
    IReadOnlyDictionary<string, string>? environment = null,
    TimeSpan? timeout = null)
{
    using var process = new Process
    {
        StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory ?? Directory.GetCurrentDirectory(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        }
    };
    if (environment != null)
    {
        foreach ((string key, string value) in environment)
            process.StartInfo.Environment[key] = value;
    }
    process.Start();
    Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
    Task<string> errorTask = process.StandardError.ReadToEndAsync();
    TimeSpan deadline = timeout ?? TimeSpan.FromSeconds(120);
    bool timedOut = false;
    try
    {
        await process.WaitForExitAsync()
            .WaitAsync(deadline);
    }
    catch (TimeoutException)
    {
        timedOut = true;
        try
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync()
                .WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (InvalidOperationException)
        {
        }
        catch (TimeoutException)
        {
        }
    }
    string output = await outputTask;
    string error = await errorTask;
    double cpuSeconds = 0;
    double peakWorkingSetMb = 0;
    try
    {
        process.Refresh();
        cpuSeconds = process.TotalProcessorTime.TotalSeconds;
        peakWorkingSetMb = process.PeakWorkingSet64 / (1024d * 1024d);
    }
    catch (InvalidOperationException)
    {
    }
    return new ProcessResult(
        process.ExitCode,
        output + Environment.NewLine + error +
        (timedOut ? Environment.NewLine + "PROCESS_TIMEOUT" : string.Empty),
        cpuSeconds,
        peakWorkingSetMb,
        timedOut);
}

static bool TryResolveCommand(string command, out string path)
{
    if (Path.IsPathRooted(command))
    {
        path = command;
        return File.Exists(command);
    }
    string executable = OperatingSystem.IsWindows() && !command.EndsWith(".exe")
        ? command + ".exe"
        : command;
    foreach (string entry in
             (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
             .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
    {
        string candidate = Path.Combine(entry.Trim('"'), executable);
        if (File.Exists(candidate))
        {
            path = candidate;
            return true;
        }
    }
    path = string.Empty;
    return false;
}

static bool TryResolveMediaCommand(
    string command,
    out string path,
    string? managerRoot = null)
{
    return MediaToolResolver.TryResolve(
        command,
        out path,
        managerRoot);
}

static string FindParent(string[] args, string marker)
{
    DirectoryInfo? current = new(Directory.GetCurrentDirectory());
    while (current != null)
    {
        if (Directory.Exists(Path.Combine(current.FullName, marker)))
            return current.FullName;
        current = current.Parent;
    }
    return Option(args, "--manager-root") ??
        Directory.GetCurrentDirectory();
}

static string? Option(string[] args, string name)
{
    for (int index = 0; index < args.Length - 1; index++)
    {
        if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
            return args[index + 1];
    }
    return null;
}

static bool HasOption(string[] args, string name) =>
    args.Any(value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));

static void ParseEndpoint(string endpoint, out string host, out int port)
{
    string value = endpoint.Trim();
    string[] parts = value.Split(':', StringSplitOptions.RemoveEmptyEntries);
    host = parts[0];
    port = parts.Length > 1 && int.TryParse(parts[1], out int parsed)
        ? parsed
        : 18080;
}

static async Task FileWriteAsync(
    string directory,
    string content,
    string fileName = "summary.txt")
{
    Directory.CreateDirectory(directory);
    await File.WriteAllTextAsync(Path.Combine(directory, fileName), content);
}

static (string Path, string Body) BuildStateChangeRequest(
    string command,
    string[] args)
{
    string packageName = Option(args, "--package") ??
        "com.unity3d.player.UnityPlayerActivity";
    return command.ToLowerInvariant() switch
    {
        "restartcapture" => ("/command/restartCapture", "{}"),
        "startcaptureui" => ("/command/startCaptureUi", "{}"),
        "wake" => (
            "/command/wake",
            JsonSerializer.Serialize(new { showActivity = true })),
        "launch" => (
            "/command/launch",
            JsonSerializer.Serialize(
                new
                {
                    packageName,
                    activityName =
                        "com.unity3d.player.UnityPlayerActivity",
                    forceRestart = true
                })),
        "stop" => (
            "/command/stop",
            JsonSerializer.Serialize(new { packageName, goHome = false })),
        "setname" => (
            "/command/setDeviceName",
            JsonSerializer.Serialize(
                new
                {
                    deviceName = Option(args, "--name") ??
                        throw new ArgumentException(
                            "setname에는 --name이 필요합니다.")
                })),
        "clearname" => (
            "/command/setDeviceName",
            JsonSerializer.Serialize(
                new { deviceName = string.Empty, explicitClear = true })),
        _ => throw new ArgumentException(
            $"지원하지 않는 상태 변경 명령: {command}")
    };
}

static string FirstOutputLine(string output) =>
    output.Split(
            Environment.NewLine,
            StringSplitOptions.RemoveEmptyEntries |
            StringSplitOptions.TrimEntries)
        .FirstOrDefault() ?? string.Empty;

sealed record EnvironmentCheck(
    string Name,
    string Status,
    string Importance,
    string Detail,
    string Path = "");

sealed record ProcessResult(
    int ExitCode,
    string Output,
    double CpuSeconds = 0,
    double PeakWorkingSetMb = 0,
    bool TimedOut = false);
