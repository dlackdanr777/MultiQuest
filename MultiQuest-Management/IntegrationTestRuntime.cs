using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MultiQuest_Management;

public static class IntegrationTestRuntime
{
    public const string VideoModeProbe = "Probe";
    public const string VideoModeProductTile = "ProductTile";
    public const string ProductTileStageTileOnly = "TileOnly";
    public const string ProductTileStageDiagnostic = "Diagnostic";
    public const string ProductTileStageVideo = "Video";
    public static bool IsEnabled { get; private set; }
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
    public static int ExitAfterMilliseconds { get; private set; }
    internal static bool ReceiveIsolation { get; private set; }
    internal static bool LongReceiveIsolation { get; private set; }
    public static bool IsDiscoveryInjectionEnabled =>
        IsEnabled && !string.IsNullOrWhiteSpace(ManifestPath);

    public static void Configure(IEnumerable<string> args)
    {
        string[] values = args is null ? Array.Empty<string>() : [.. args];
        bool enabled = HasArgument(values, "--mq-test-mode") ||
            IsTrue(Environment.GetEnvironmentVariable("MULTIQUEST_TEST_MODE"));
        if (!enabled)
            return;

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
        DataRoot = fullDataRoot;
        ManifestPath = string.IsNullOrWhiteSpace(manifestPath)
            ? string.Empty
            : Path.GetFullPath(manifestPath);
        ExitAfterMilliseconds = Math.Max(0, exitAfterMilliseconds);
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
    }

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
            string.Equals(
                target.Source,
                "android-emulator",
                StringComparison.OrdinalIgnoreCase);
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
