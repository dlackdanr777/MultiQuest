using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace MultiQuest_Management;

public static class IntegrationTestRuntime
{
    public const string VideoModeProbe = "Probe";
    public const string VideoModeProductTile = "ProductTile";
    public const string ProductTileStageTileOnly = "TileOnly";
    public const string ProductTileStageDiagnostic = "Diagnostic";
    public const string ProductTileStageVideo = "Video";
    public static bool IsEnabled { get; private set; }
    public static bool DeskUiEnabled { get; private set; }
    public static string UiCulture { get; private set; } = string.Empty;
    public static string DataRoot { get; private set; } = string.Empty;
    public static string ManifestPath { get; private set; } = string.Empty;
    public static string VideoMode { get; private set; } =
        VideoModeProbe;
    public static string ProductTileStage { get; private set; } =
        ProductTileStageVideo;
    public static bool UsesProductTile =>
        IsEnabled &&
        string.Equals(
            VideoMode,
            VideoModeProductTile,
            StringComparison.OrdinalIgnoreCase);
    internal static bool UsesLocalVideoTargets
    {
        get
        {
            if (
                !IsEnabled ||
                string.IsNullOrWhiteSpace(
                    ManifestPath))
            {
                return false;
            }

            IReadOnlyList<RegisteredAgentTarget> targets =
                LoadInjectedTargets();
            return targets.Count > 0 &&
                targets.All(
                    target =>
                        string.Equals(
                            target.Source,
                            "local-rtsp",
                            StringComparison.OrdinalIgnoreCase));
        }
    }
    public static int ExitAfterMilliseconds { get; private set; }
    public static string NightTestTitle { get; private set; } = string.Empty;
    private static int _expectedTestClose;
    internal static bool ReceiveIsolation { get; private set; }
    internal static bool LongReceiveIsolation { get; private set; }
    private static IReadOnlyList<RegisteredAgentTarget>? _pinnedTargets;
    private static readonly Guid InstanceId = Guid.NewGuid();

    internal static void TraceIsolation(string detail)
    {
        if (ReceiveIsolation)
            Console.Error.WriteLine($"{DateTime.UtcNow:O} run={Path.GetFileName(DataRoot)} " +
                $"instance={InstanceId:N} pid={Environment.ProcessId} {detail}");
    }

    internal static bool MatchesTarget(string host, int port, string? id) =>
        !ReceiveIsolation || LoadInjectedTargets().Any(t => t.Host == host && t.Port == port &&
            string.Equals(t.DeviceId, id, StringComparison.OrdinalIgnoreCase));

    internal static bool IsScenarioInterference(string path) =>
        path is "/command/launch" or "/command/appCommand" or "/command/retryFailedLaunch"
            or "/command/retryRejectedLesson";

    internal static void RecordDeskDispatch(
        string eventName,
        object choice,
        IReadOnlyList<string> deviceIds)
    {
        if (!DeskUiEnabled || string.IsNullOrWhiteSpace(DataRoot))
            return;
        string path = Path.Combine(DataRoot, "UI", "desk-dispatch.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string line = System.Text.Json.JsonSerializer.Serialize(new
        {
            utc = DateTime.UtcNow,
            eventName,
            choice,
            deviceIds
        });
        lock (_deskUiLogGate)
            File.AppendAllText(path, line + Environment.NewLine);
    }

    private static readonly object _deskUiLogGate = new();

    internal static bool IsIsolatedPair(IReadOnlyList<RegisteredAgentTarget> targets) =>
        targets.Count == 2 &&
        targets.All(t => t.Host == "127.0.0.1" && t.RtspHost == t.Host &&
            AgentIdentity.IsValidDeviceId(t.DeviceId) && t.DeviceId == t.DeviceId.Trim() &&
            (t.Source == "android-emulator" ||
             t.Source == "local-rtsp") &&
            t.Port is > 0 and <= 65535 &&
            t.RtspPort is > 0 and <= 65535) &&
        !string.Equals(targets[0].DeviceId, targets[1].DeviceId, StringComparison.OrdinalIgnoreCase) &&
        targets.SelectMany(t => new[] { t.Port, t.RtspPort }).Distinct().Count() == 4;
    public static bool IsDiscoveryInjectionEnabled =>
        IsEnabled && !string.IsNullOrWhiteSpace(ManifestPath);

    internal static void ApplyUiCulture()
    {
        if (!DeskUiEnabled || string.IsNullOrWhiteSpace(UiCulture))
            return;
        var culture = CultureInfo.GetCultureInfo(UiCulture);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }

    public static void Configure(IEnumerable<string> args)
    {
        string[] values = args is null ? Array.Empty<string>() : [.. args];
        bool enabled = HasArgument(values, "--mq-test-mode") ||
            IsTrue(Environment.GetEnvironmentVariable("MULTIQUEST_TEST_MODE"));
        if (!enabled)
            return;

        _pinnedTargets = null;
        string dataRoot = ArgumentValue(values, "--mq-test-data-root") ??
            Environment.GetEnvironmentVariable("MULTIQUEST_TEST_DATA_ROOT") ??
            Path.Combine(
                Path.GetTempPath(),
                "MultiQuest-IntegrationTests",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        string fullDataRoot = Path.GetFullPath(dataRoot);
        string? manifestPath =
            ArgumentValue(values, "--mq-test-manifest") ??
            Environment.GetEnvironmentVariable("MULTIQUEST_TEST_MANIFEST");
        int exitAfterMilliseconds = 0;
        string? exitValue =
            ArgumentValue(values, "--mq-test-exit-after-ms");
        if (!string.IsNullOrWhiteSpace(exitValue))
            int.TryParse(exitValue, out exitAfterMilliseconds);

        Directory.CreateDirectory(fullDataRoot);
        IsEnabled = true;
        DeskUiEnabled = HasArgument(values, "--mq-test-ui-desk");
        UiCulture = ArgumentValue(values, "--mq-test-ui-culture") ?? string.Empty;
        DataRoot = fullDataRoot;
        ManifestPath = string.IsNullOrWhiteSpace(manifestPath)
            ? string.Empty
            : Path.GetFullPath(manifestPath);
        ExitAfterMilliseconds = Math.Max(0, exitAfterMilliseconds);
        NightTestTitle =
            ArgumentValue(values, "--mq-test-night-title") ?? string.Empty;
        LongReceiveIsolation = HasArgument(values, "--mq-test-long-receive-isolation");
        ReceiveIsolation = LongReceiveIsolation || HasArgument(values, "--mq-test-receive-isolation");
        string? requestedVideoMode =
            ArgumentValue(
                values,
                "--mq-test-video-mode");
        VideoMode =
            string.Equals(
                requestedVideoMode,
                VideoModeProductTile,
                StringComparison.OrdinalIgnoreCase)
                ? VideoModeProductTile
                : VideoModeProbe;
        string? requestedStage =
            ArgumentValue(
                values,
                "--mq-test-product-tile-stage");
        ProductTileStage =
            requestedStage?.ToLowerInvariant() switch
            {
                "tileonly" => ProductTileStageTileOnly,
                "diagnostic" => ProductTileStageDiagnostic,
                _ => ProductTileStageVideo
            };
        if (ReceiveIsolation)
        {
            var targets = LoadInjectedTargets();
            if (!UsesProductTile || ProductTileStage != ProductTileStageVideo || !IsIsolatedPair(targets))
                throw new InvalidDataException("Receive isolation requires two distinct loopback emulator video targets.");
            _pinnedTargets = targets;
            TraceIsolation("scenario=receive-isolation");
        }
    }

    public static void MarkExpectedTestClose() =>
        Interlocked.Exchange(ref _expectedTestClose, 1);

    public static bool ConsumeExpectedTestClose() =>
        Interlocked.Exchange(ref _expectedTestClose, 0) != 0;

    public static string SingleInstanceMutexName
    {
        get
        {
            if (!IsEnabled)
                return "MultiQuest_Management_SingleInstance_Mutex_v1";

            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(DataRoot));
            return "MultiQuest_Management_Test_" + Convert.ToHexString(hash);
        }
    }

    public static IReadOnlyList<RegisteredAgentTarget> LoadInjectedTargets()
    {
        if (_pinnedTargets != null)
            return _pinnedTargets;
        if (!IsEnabled || string.IsNullOrWhiteSpace(ManifestPath))
            return Array.Empty<RegisteredAgentTarget>();
        if (!File.Exists(ManifestPath))
            throw new FileNotFoundException(
                "테스트 Agent 매니페스트를 찾지 못했습니다.",
                ManifestPath);

        using JsonDocument document = JsonDocument.Parse(
            File.ReadAllText(ManifestPath));
        JsonElement agents = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement
            : document.RootElement.GetProperty("agents");
        var targets = new List<RegisteredAgentTarget>();

        foreach (JsonElement agent in agents.EnumerateArray())
        {
            string host = ReadString(agent, "host");
            int port = ReadInt32(agent, "port");
            if (!IPAddress.TryParse(host, out IPAddress? address) ||
                !IPAddress.IsLoopback(address) ||
                port is <= 0 or > 65535)
            {
                throw new InvalidDataException(
                    "테스트 매니페스트는 유효한 루프백 주소와 포트만 허용합니다.");
            }

            targets.Add(
                new RegisteredAgentTarget
                {
                    DeviceId = ReadString(agent, "deviceId"),
                    Host = host,
                    Port = port,
                    RtspHost = ReadString(agent, "rtspHost"),
                    RtspPort = ReadInt32(agent, "rtspPort"),
                    Source = ReadString(agent, "source")
                });
        }

        return targets;
    }

    public static bool IsVideoTarget(
        string host,
        int port)
    {
        if (!UsesProductTile)
            return true;
        RegisteredAgentTarget? target =
            LoadInjectedTargets().FirstOrDefault(
                candidate =>
                    string.Equals(
                        candidate.Host,
                        host,
                        StringComparison.OrdinalIgnoreCase) &&
                    candidate.Port == port);
        return target != null &&
            (string.Equals(
                target.Source,
                "android-emulator",
                StringComparison.OrdinalIgnoreCase) ||
             string.Equals(
                target.Source,
                "local-rtsp",
                StringComparison.OrdinalIgnoreCase));
    }

    public static void ApplyEndpointOverrides(
        QuestAgentInfo info,
        string host,
        int port)
    {
        if (!IsEnabled || info == null)
            return;

        RegisteredAgentTarget? target =
            LoadInjectedTargets().FirstOrDefault(candidate =>
                string.Equals(
                    candidate.Host,
                    host,
                    StringComparison.OrdinalIgnoreCase) &&
                candidate.Port == port);
        if (target == null)
        {
            return;
        }
        info.StatusPort = target.Port;
        if (string.IsNullOrWhiteSpace(target.RtspHost) ||
            target.RtspPort <= 0)
        {
            return;
        }

        string path = string.Empty;
        if (Uri.TryCreate(
                info.RtspUrl,
                UriKind.Absolute,
                out Uri? current))
        {
            path = current.PathAndQuery;
        }
        info.RtspPort = target.RtspPort;
        info.RtspUrl =
            $"rtsp://{target.RtspHost}:{target.RtspPort}{path}";
        info.ManagementIpv4 =
            target.RtspHost;
        info.ManagementNetworkAvailable =
            true;
    }

    private static bool IsTrue(string? value) =>
        string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static bool HasArgument(string[] values, string name)
    {
        foreach (string value in values)
        {
            if (string.Equals(value, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string? ArgumentValue(string[] values, string name)
    {
        for (int index = 0; index < values.Length - 1; index++)
        {
            if (string.Equals(values[index], name, StringComparison.OrdinalIgnoreCase))
                return values[index + 1];
        }

        return null;
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int ReadInt32(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt32(out int result)
            ? result
            : 0;
}
