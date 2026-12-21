using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MultiQuest.EmulatorTools;

internal static class EmulatorHost
{
    public static string AndroidHome
    {
        get
        {
            string home =
                Environment.GetEnvironmentVariable("ANDROID_HOME") ??
                Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") ??
                Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                    "Android",
                    "Sdk");
            return Path.GetFullPath(home);
        }
    }

    public static string AvdHome =>
        Environment.GetEnvironmentVariable(
            "ANDROID_AVD_HOME") ??
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile),
            ".android",
            "avd");

    public static string Adb =>
        Path.Combine(AndroidHome, "platform-tools", "adb.exe");

    public static string Emulator =>
        Path.Combine(AndroidHome, "emulator", "emulator.exe");

    public static string AvdManager =>
        Path.Combine(
            AndroidHome,
            "cmdline-tools",
            "latest",
            "bin",
            "avdmanager.bat");

    public static string SdkManager =>
        Path.Combine(
            AndroidHome,
            "cmdline-tools",
            "latest",
            "bin",
            "sdkmanager.bat");

    public static async Task<ProcessResult> RunAsync(
        string executable,
        string arguments,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        TimeSpan? timeout = null,
        bool redirect = true)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                WorkingDirectory =
                    workingDirectory ??
                    Directory.GetCurrentDirectory(),
                UseShellExecute = false,
                RedirectStandardOutput = redirect,
                RedirectStandardError = redirect,
                CreateNoWindow = true
            }
        };
        if (environment != null)
        {
            foreach ((string key, string? value) in environment)
            {
                if (value == null)
                    process.StartInfo.Environment.Remove(key);
                else
                    process.StartInfo.Environment[key] = value;
            }
        }

        process.Start();
        Task<string> outputTask =
            redirect
                ? process.StandardOutput.ReadToEndAsync()
                : Task.FromResult(string.Empty);
        Task<string> errorTask =
            redirect
                ? process.StandardError.ReadToEndAsync()
                : Task.FromResult(string.Empty);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync()
                .WaitAsync(timeout ?? TimeSpan.FromMinutes(2));
        }
        catch (TimeoutException)
        {
            timedOut = true;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            await process.WaitForExitAsync();
        }

        return new ProcessResult(
            timedOut ? -1 : process.ExitCode,
            await outputTask + Environment.NewLine + await errorTask,
            timedOut);
    }

    public static int FindFreePort(int preferred)
    {
        for (int port = preferred; port < 65500; port += 2)
        {
            var listener =
                new System.Net.Sockets.TcpListener(
                    IPAddress.Loopback,
                    port);
            try
            {
                listener.Start();
                return port;
            }
            catch (System.Net.Sockets.SocketException)
            {
            }
            finally
            {
                listener.Stop();
            }
        }
        throw new IOException(
            $"사용 가능한 포트가 없습니다: {preferred}");
    }

    public static async Task<bool> WaitForHttpAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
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
                        $"http://{host}:{port}/status",
                        cancellationToken);
                if (response.IsSuccessStatusCode)
                    return true;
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

    public static async Task<bool> WaitForBootAsync(
        string serial,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProcessResult result = await RunAsync(
                Adb,
                $"-s {Quote(serial)} shell getprop sys.boot_completed",
                timeout: TimeSpan.FromSeconds(20));
            if (!result.TimedOut &&
                result.Output.Trim().EndsWith(
                    "1",
                    StringComparison.Ordinal))
            {
                return true;
            }
            await Task.Delay(
                1_000,
                cancellationToken);
        }
        return false;
    }

    public static async Task<string?> GetAndroidIdAsync(
        string serial)
    {
        ProcessResult result = await RunAsync(
            Adb,
            $"-s {Quote(serial)} shell settings get secure android_id",
            timeout: TimeSpan.FromSeconds(20));
        string value = result.Output.Trim();
        return result.ExitCode == 0 &&
            !result.TimedOut &&
            value.Length > 0 &&
            !value.Equals(
                "null",
                StringComparison.OrdinalIgnoreCase)
                ? value
                : null;
    }

    public static async Task<string[]> ListAdbDevicesAsync()
    {
        ProcessResult result = await RunAsync(
            Adb,
            "devices",
            timeout: TimeSpan.FromSeconds(20));
        return result.Output
            .Split(
                ['\r', '\n'],
                StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line =>
                line.Split(
                    '\t',
                    StringSplitOptions.RemoveEmptyEntries))
            .Where(parts =>
                parts.Length >= 2 &&
                parts[1] == "device")
            .Select(parts => parts[0])
            .ToArray();
    }

    public static EmulatorResourceSample SampleResources(
        IEnumerable<EmulatorInstanceState> instances)
    {
        long total = GetTotalPhysicalMemory();
        long available = GetAvailablePhysicalMemory();
        long[] commit = GetCommitMemory();
        var sample = new EmulatorResourceSample
        {
            CpuName = QueryCpuName(),
            LogicalProcessors =
                Environment.ProcessorCount,
            TotalMemoryBytes = total,
            AvailableMemoryBytes = available,
            MemoryUsedPercent = total > 0
                ? (total - available) * 100d / total
                : 0,
            CpuUsedPercent = SampleTotalCpuPercent(),
            DiskFreeGigabytes =
                new DriveInfo(
                    Path.GetPathRoot(
                        AvdHome)!
                ).AvailableFreeSpace /
                1024d / 1024d / 1024d,
            CommitUsedBytes = commit[0],
            CommitLimitBytes = commit[1]
        };
        foreach (EmulatorInstanceState instance in instances)
        {
            try
            {
                using Process process =
                    Process.GetProcessById(
                        instance.ProcessId);
                process.Refresh();
                sample.Processes.Add(
                    new EmulatorProcessResource
                    {
                        ProcessId = instance.ProcessId,
                        WorkingSetMb =
                            process.WorkingSet64 /
                            1024d / 1024d,
                        PrivateMemoryMb =
                            process.PrivateMemorySize64 /
                            1024d / 1024d,
                        CpuPercent =
                            SampleProcessCpuPercent(process)
                    });
            }
            catch (ArgumentException)
            {
            }
        }
        return sample;
    }

    public static string Quote(string value) =>
        $"\"{value.Replace("\"", "\\\"")}\"";

    private static double SampleProcessCpuPercent(
        Process process)
    {
        double elapsed = Math.Max(
            0.001,
            (DateTime.UtcNow -
             process.StartTime.ToUniversalTime())
            .TotalSeconds);
        return process.TotalProcessorTime.TotalSeconds /
            (Environment.ProcessorCount * elapsed) *
            100d;
    }

    private static double SampleTotalCpuPercent()
    {
        try
        {
            ProcessResult result = RunAsync(
                "powershell.exe",
                "-NoProfile -Command " +
                "\"(Get-Counter '\\\\Processor(_Total)\\\\% Processor Time').CounterSamples[0].CookedValue\"",
                timeout: TimeSpan.FromSeconds(15))
                .GetAwaiter()
                .GetResult();
            return double.TryParse(
                    result.Output.Trim(),
                    out double value)
                ? value
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static string QueryCpuName()
    {
        try
        {
            ProcessResult result = RunAsync(
                "powershell.exe",
                "-NoProfile -Command " +
                "\"(Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name)\"",
                timeout: TimeSpan.FromSeconds(15))
                .GetAwaiter()
                .GetResult();
            return result.Output.Trim();
        }
        catch
        {
            return "Unknown";
        }
    }

    private static long GetTotalPhysicalMemory()
    {
        var status = new MEMORYSTATUSEX
        {
            dwLength = (uint)
                Marshal.SizeOf<MEMORYSTATUSEX>()
        };
        return GlobalMemoryStatusEx(ref status)
            ? (long)status.ullTotalPhys
            : 0;
    }

    private static long GetAvailablePhysicalMemory()
    {
        var status = new MEMORYSTATUSEX
        {
            dwLength = (uint)
                Marshal.SizeOf<MEMORYSTATUSEX>()
        };
        return GlobalMemoryStatusEx(ref status)
            ? (long)status.ullAvailPhys
            : 0;
    }

    private static long[] GetCommitMemory()
    {
        var status = new MEMORYSTATUSEX
        {
            dwLength = (uint)
                Marshal.SizeOf<MEMORYSTATUSEX>()
        };
        return GlobalMemoryStatusEx(ref status)
            ?
            [
                (long)status.ullTotalPageFile -
                (long)status.ullAvailPageFile,
                (long)status.ullTotalPageFile
            ]
            : [0, 0];
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(
        ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}

internal sealed record ProcessResult(
    int ExitCode,
    string Output,
    bool TimedOut);
