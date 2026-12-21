using System.Text.Json;

namespace MultiQuest.TestTools;

public sealed class TestRunReport
{
    public string StartedAtUtc { get; init; } = DateTime.UtcNow.ToString("O");
    public DateTimeOffset FinishedAtUtc { get; set; }
    public string Kind { get; init; } = string.Empty;
    public string ManagerSha { get; init; } = string.Empty;
    public string AgentSha { get; init; } = string.Empty;
    public EnvironmentSnapshot Environment { get; init; } = new();
    public int VirtualDeviceCount { get; init; }
    public List<ScenarioResult> Scenarios { get; } = [];
    public TestMetrics Metrics { get; init; } = new();
    public List<string> Warnings { get; } = [];
}

public sealed class EnvironmentSnapshot
{
    public string Os { get; init; } = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
    public string Architecture { get; init; } =
        System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString();
    public string DotNetSdk { get; init; } = string.Empty;
    public string JavaHome { get; init; } = string.Empty;
    public string AndroidHome { get; init; } = string.Empty;
    public bool FfmpegAvailable { get; init; }
}

public sealed class ScenarioResult
{
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = "PASS";
    public string Detail { get; init; } = string.Empty;
    public double ElapsedMilliseconds { get; init; }
}

public sealed class TestMetrics
{
    public int ConnectionSuccesses { get; set; }
    public int DuplicateRegistrations { get; set; }
    public double HttpMedianMs { get; set; }
    public double HttpP95Ms { get; set; }
    public double FirstDiscoveryMs { get; set; }
    public double AllDiscoveryMs { get; set; }
    public double ReconnectMs { get; set; }
    public int RetryCount { get; set; }
    public double ManagerCpuPercent { get; set; }
    public double ManagerWorkingSetMb { get; set; }
    public double SimulatorCpuPercent { get; set; }
    public double SimulatorWorkingSetMb { get; set; }
    public List<string> RemainingTestProcesses { get; } = [];
    public List<int> RemainingPorts { get; } = [];
}

public static class TestRunReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions =
        new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Write(TestRunReport report, string? outputDirectory)
    {
        string root = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(
                Directory.GetCurrentDirectory(),
                "TestResults",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"))
            : Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(root);
        report.FinishedAtUtc = DateTimeOffset.UtcNow;

        string jsonPath = Path.Combine(root, "result.json");
        File.WriteAllText(
            jsonPath,
            JsonSerializer.Serialize(report, JsonOptions));

        var lines = new List<string>
        {
            $"MultiQuest {report.Kind} 결과",
            $"시각: {report.StartedAtUtc} ~ {report.FinishedAtUtc:O}",
            $"기기: {report.VirtualDeviceCount}",
            $"HTTP median/p95: {report.Metrics.HttpMedianMs:F1} / {report.Metrics.HttpP95Ms:F1} ms",
            $"발견 최초/전체: {report.Metrics.FirstDiscoveryMs:F1} / {report.Metrics.AllDiscoveryMs:F1} ms",
            $"재연결: {report.Metrics.ReconnectMs:F1} ms",
            $"잔여 프로세스/포트: {report.Metrics.RemainingTestProcesses.Count} / {report.Metrics.RemainingPorts.Count}",
            string.Empty
        };
        lines.AddRange(report.Scenarios.Select(scenario =>
            $"{scenario.Status} {scenario.Name}" +
            (string.IsNullOrWhiteSpace(scenario.Detail)
                ? string.Empty
                : $" - {scenario.Detail}")));
        if (report.Warnings.Count > 0)
        {
            lines.Add(string.Empty);
            lines.AddRange(report.Warnings.Select(warning => $"WARN {warning}"));
        }

        File.WriteAllLines(Path.Combine(root, "summary.txt"), lines);
        return root;
    }
}
