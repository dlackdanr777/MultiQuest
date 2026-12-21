using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace MultiQuest_Management;

internal sealed class StartupMilestone
{
    public string Name { get; init; } = string.Empty;
    public double ManagedElapsedMs { get; init; }
    public string TimestampUtc { get; init; } = string.Empty;
    public string? Detail { get; init; }
}

internal static class StartupTimeline
{
    private static readonly Stopwatch Stopwatch = Stopwatch.StartNew();
    private static readonly object Lock = new();
    private static readonly List<StartupMilestone> Milestones = new();
    private static DateTime? _processStartedUtc;
    private static string? _snapshotPath;
    private static bool _flushRunning;
    private static bool _flushRequested;

    [ModuleInitializer]
    public static void Initialize()
    {
        try
        {
            using Process process = Process.GetCurrentProcess();
            _processStartedUtc = process.StartTime.ToUniversalTime();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(
                $"[StartupTimeline] Process start time unavailable: " +
                $"{ex.GetType().Name}");
        }

        Record("managed-entry");
    }

    public static void Record(string name, string? detail = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;

        StartupMilestone milestone = new()
        {
            Name = name,
            ManagedElapsedMs = Stopwatch.Elapsed.TotalMilliseconds,
            TimestampUtc = DateTime.UtcNow.ToString("O"),
            Detail = string.IsNullOrWhiteSpace(detail)
                ? null
                : detail
        };

        lock (Lock)
            Milestones.Add(milestone);

        Debug.WriteLine(
            $"[StartupTimeline] {milestone.ManagedElapsedMs:F1}ms " +
            $"{name}" +
            (milestone.Detail == null ? string.Empty : $" ({milestone.Detail})"));
    }

    public static Task FlushAsync()
    {
        lock (Lock)
        {
            if (_flushRunning)
            {
                _flushRequested = true;
                return Task.CompletedTask;
            }

            _flushRunning = true;
        }

        return Task.Run(FlushLoopAsync);
    }

    private static async Task FlushLoopAsync()
    {
        while (true)
        {
            try
            {
                string directory = IntegrationTestRuntime.IsEnabled
                    ? Path.Combine(
                        IntegrationTestRuntime.DataRoot,
                        "StartupProfiles")
                    : Path.Combine(
                        Environment.GetFolderPath(
                            Environment.SpecialFolder.LocalApplicationData),
                        "MultiQuest Management",
                        "StartupProfiles");
                Directory.CreateDirectory(directory);

                string processId = Environment.ProcessId.ToString();
                string targetPath = Path.Combine(
                    directory,
                    $"startup-{processId}.json");
                string tempPath = targetPath + ".tmp";

                StartupMilestone[] milestones;
                DateTime? processStartedUtc;
                lock (Lock)
                {
                    milestones = Milestones.ToArray();
                    processStartedUtc = _processStartedUtc;
                    _snapshotPath = targetPath;
                }

                var snapshot = new
                {
                    processId = Environment.ProcessId,
                    processStartedUtc =
                        processStartedUtc?.ToString("O"),
                    managedElapsedSource =
                        "System.Diagnostics.Stopwatch",
                    capturedAtUtc = DateTime.UtcNow.ToString("O"),
                    milestones
                };

                string json = JsonSerializer.Serialize(
                    snapshot,
                    new JsonSerializerOptions
                    {
                        WriteIndented = true
                    });
                await File.WriteAllTextAsync(tempPath, json);
                File.Move(tempPath, targetPath, overwrite: true);
                TrimOldSnapshots(directory);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[StartupTimeline] Flush failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }

            bool repeat;
            lock (Lock)
            {
                repeat = _flushRequested;
                _flushRequested = false;
                if (!repeat)
                    _flushRunning = false;
            }

            if (!repeat)
                return;
        }
    }

    public static double MonotonicMilliseconds =>
        Stopwatch.Elapsed.TotalMilliseconds;

    public static string? SnapshotPath
    {
        get
        {
            lock (Lock)
                return _snapshotPath;
        }
    }

    private static void TrimOldSnapshots(string directory)
    {
        FileInfo[] snapshots = new DirectoryInfo(directory)
            .GetFiles("startup-*.json")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Skip(10)
            .ToArray();

        foreach (FileInfo snapshot in snapshots)
        {
            try
            {
                snapshot.Delete();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[StartupTimeline] Old snapshot delete failed: " +
                    $"{ex.GetType().Name}");
            }
        }
    }
}
