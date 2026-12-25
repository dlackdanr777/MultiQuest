namespace MultiQuest.TestTools;

public static class MediaToolResolver
{
    public static bool TryResolve(
        string command,
        out string path,
        string? managerRoot = null)
    {
        string executable = command.EndsWith(
            ".exe",
            StringComparison.OrdinalIgnoreCase)
                ? command
                : OperatingSystem.IsWindows()
                    ? command + ".exe"
                    : command;
        string envName = command.Equals(
            "mediamtx",
            StringComparison.OrdinalIgnoreCase)
                ? "MQ_MEDIAMTX_PATH"
                : $"MQ_{command.ToUpperInvariant()}_PATH";
        string? explicitPath =
            Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrWhiteSpace(explicitPath) &&
            File.Exists(explicitPath))
        {
            path = Path.GetFullPath(explicitPath);
            return true;
        }

        string root = managerRoot ??
            FindParent(
                Directory.GetCurrentDirectory(),
                "MultiQuest-Management");
        var candidates = new List<string>
        {
            Path.Combine(
                root,
                "TestTools",
                "LocalTools",
                executable),
            Path.Combine(
                root,
                "tools",
                executable),
            Path.Combine(
                AppContext.BaseDirectory,
                "LocalTools",
                executable)
        };
        if (OperatingSystem.IsWindows() &&
            command.Equals(
                "ffmpeg",
                StringComparison.OrdinalIgnoreCase))
        {
            string programFiles =
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFiles);
            candidates.Add(
                Path.Combine(
                    programFiles,
                    "GOM",
                    "GOMMixMax",
                    "ffmpeg.exe"));
        }

        string? candidate =
            candidates.FirstOrDefault(File.Exists);
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            path = Path.GetFullPath(candidate);
            return true;
        }

        foreach (string entry in
                 (Environment.GetEnvironmentVariable("PATH") ??
                    string.Empty)
                 .Split(
                     Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            string local =
                Path.Combine(
                    entry.Trim('"'),
                    executable);
            if (File.Exists(local))
            {
                path = Path.GetFullPath(local);
                return true;
            }
        }

        path = string.Empty;
        return false;
    }

    private static string FindParent(
        string start,
        string marker)
    {
        DirectoryInfo? current =
            new(Path.GetFullPath(start));
        while (current != null)
        {
            if (Directory.Exists(
                    Path.Combine(
                        current.FullName,
                        marker)))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return Path.GetFullPath(start);
    }
}
