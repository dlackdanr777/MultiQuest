using System.Text.Json.Serialization;

namespace MultiQuest.EmulatorTools;

public sealed class EmulatorRunState
{
    public string RunId { get; init; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset CreatedAtUtc { get; init; } =
        DateTimeOffset.UtcNow;
    public string ManagerRoot { get; init; } = string.Empty;
    public string AgentRoot { get; init; } = string.Empty;
    public bool OwnedByJobObject { get; init; }
    public List<EmulatorInstanceState> Instances { get; init; } = [];
    public List<string> Forwards { get; init; } = [];
    public List<string> CleanupFailures { get; init; } = [];
}

public sealed class EmulatorInstanceState
{
    public string AvdName { get; init; } = string.Empty;
    public string Serial { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public DateTimeOffset ProcessStartedUtc { get; init; }
    public int ConsolePort { get; init; }
    public int HttpHostPort { get; init; }
    public int RtspHostPort { get; init; }
    public string GpuMode { get; set; } = string.Empty;
    public long BootElapsedMilliseconds { get; set; }
    public long InstallElapsedMilliseconds { get; set; }
    public long InstalledVersionCode { get; set; }
    public string InstalledVersionName { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string AndroidId { get; set; } = string.Empty;
    public bool ApkInstalled { get; set; }
    public bool HttpConnected { get; set; }
    public bool RtspConnected { get; set; }
}

public sealed class EmulatorScenarioResult
{
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = "SKIP";
    public string Detail { get; init; } = string.Empty;
    public double ElapsedMilliseconds { get; init; }
}

public sealed class EmulatorTestReport
{
    public DateTimeOffset StartedAtUtc { get; init; } =
        DateTimeOffset.UtcNow;
    public DateTimeOffset FinishedAtUtc { get; set; }
    public string RunId { get; init; } = string.Empty;
    public string Mode { get; init; } = string.Empty;
    public string ManagerSha { get; init; } = string.Empty;
    public string AgentSha { get; init; } = string.Empty;
    public int RequestedEmulators { get; set; }
    public int RunningEmulators { get; set; }
    public int BootedEmulators { get; set; }
    public int InstalledApks { get; set; }
    public int ApkConnections { get; set; }
    public int ManagerRegisteredEmulators { get; set; }
    public int HybridConnections { get; set; }
    public int StableMaximumEmulators { get; set; }
    public List<EmulatorScenarioResult> Scenarios { get; } = [];
    public EmulatorResourceSample Resources { get; set; } = new();
    public List<string> Warnings { get; } = [];
    public List<string> MissingRequirements { get; } = [];
}

public sealed class EmulatorResourceSample
{
    public string CpuName { get; init; } = string.Empty;
    public int LogicalProcessors { get; init; }
    public long TotalMemoryBytes { get; init; }
    public long AvailableMemoryBytes { get; set; }
    public double MemoryUsedPercent { get; set; }
    public double CpuUsedPercent { get; set; }
    public double DiskFreeGigabytes { get; set; }
    public long CommitLimitBytes { get; set; }
    public long CommitUsedBytes { get; set; }
    public List<EmulatorProcessResource> Processes { get; } = [];
}

public sealed class EmulatorProcessResource
{
    public int ProcessId { get; init; }
    public double CpuPercent { get; init; }
    public double WorkingSetMb { get; init; }
    public double PrivateMemoryMb { get; init; }
}

public sealed class ManagerProcessMetrics
{
    public int ProcessId { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset FinishedAtUtc { get; set; }
    public long SampleCount { get; set; }
    public double CpuAveragePercent { get; set; }
    public double CpuP95Percent { get; set; }
    public double CpuMaxPercent { get; set; }
    public long WorkingSetStartBytes { get; set; }
    public long WorkingSetEndBytes { get; set; }
    public long WorkingSetMaxBytes { get; set; }
    public long PrivateBytesStart { get; set; }
    public long PrivateBytesEnd { get; set; }
    public long PrivateBytesMax { get; set; }
    public int HandleCountMax { get; set; }
    public int ThreadCountMax { get; set; }
    public double GpuVideoDecodeAveragePercent { get; set; }
    public double GpuVideoDecodeP95Percent { get; set; }
    public double GpuVideoDecodeMaxPercent { get; set; }
    public bool GpuVideoDecodeAvailable { get; set; }
    public List<string> Errors { get; } = [];
}

public static class EmulatorReportWriter
{
    private static readonly System.Text.Json.JsonSerializerOptions Options =
        new()
        {
            WriteIndented = true,
            PropertyNamingPolicy =
                System.Text.Json.JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition =
                JsonIgnoreCondition.WhenWritingNull
        };

    public static string Write(
        EmulatorTestReport report,
        string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        report.FinishedAtUtc = DateTimeOffset.UtcNow;
        string jsonPath = Path.Combine(
            outputDirectory,
            "emulator-result.json");
        File.WriteAllText(
            jsonPath,
            System.Text.Json.JsonSerializer.Serialize(
                report,
                Options));

        var summary = new List<string>
        {
            $"Mode: {report.Mode}",
            $"Emulators requested/running: " +
            $"{report.RequestedEmulators}/{report.RunningEmulators}",
            $"Emulators booted: {report.BootedEmulators}",
            $"APKs installed: {report.InstalledApks}",
            $"APK HTTP connections: {report.ApkConnections}",
            $"Manager registrations: {report.ManagerRegisteredEmulators}",
            $"Hybrid connections: {report.HybridConnections}",
            $"Stable maximum: {report.StableMaximumEmulators}",
            $"CPU/Memory: {report.Resources.CpuUsedPercent:F1}% / " +
            $"{report.Resources.MemoryUsedPercent:F1}%",
            $"Available RAM: " +
            $"{report.Resources.AvailableMemoryBytes / 1024d / 1024d:F0} MB",
            string.Empty
        };
        summary.AddRange(
            report.Scenarios.Select(scenario =>
                $"{scenario.Status} {scenario.Name}" +
                (string.IsNullOrWhiteSpace(scenario.Detail)
                    ? string.Empty
                    : $" - {scenario.Detail}")));
        if (report.MissingRequirements.Count > 0)
        {
            summary.Add(string.Empty);
            summary.AddRange(
                report.MissingRequirements.Select(value =>
                    $"MISSING {value}"));
        }
        File.WriteAllLines(
            Path.Combine(outputDirectory, "emulator-summary.txt"),
            summary);
        return outputDirectory;
    }
}
