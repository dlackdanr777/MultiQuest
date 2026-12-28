using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace MultiQuest_Management;

internal static class TestExitDiagnostics
{
    private static readonly object Sync = new();

    internal static void Write(
        string kind,
        string? detail = null,
        string? stack = null,
        int? exitCode = null)
    {
        if (!IntegrationTestRuntime.IsEnabled)
            return;
        try
        {
            var row = new
            {
                utc = DateTime.UtcNow,
                pid = Environment.ProcessId,
                elapsedMs = Environment.TickCount64,
                kind,
                detail,
                stack,
                exitCode
            };
            lock (Sync)
            {
                Directory.CreateDirectory(IntegrationTestRuntime.DataRoot);
                File.AppendAllText(
                    Path.Combine(
                        IntegrationTestRuntime.DataRoot,
                        "exit-diagnostics.jsonl"),
                    JsonSerializer.Serialize(row) + Environment.NewLine);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[TestExitDiagnostics] {ex.GetType().Name}");
        }
    }

    internal static void WriteShutdownPlan()
    {
        Write(
            "test-exit-scheduled",
            $"exitAfterMs={IntegrationTestRuntime.ExitAfterMilliseconds};" +
            $"scheduledUtc={DateTime.UtcNow.AddMilliseconds(IntegrationTestRuntime.ExitAfterMilliseconds):O}");
    }
}
