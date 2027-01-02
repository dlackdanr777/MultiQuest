using System.Diagnostics;
using System.Windows.Automation;
using MultiQuest.TestTools;
using MultiQuest.AgentSimulator;

internal static partial class Program
{
    // Opt-in only. Never attach to an existing Manager or a physical agent.
    private static async Task StopUiAsync(int count, string[] args)
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive)
            throw new PlatformNotSupportedException("Interactive Windows desktop required");
        string exe = Path.Combine(AppContext.BaseDirectory, "MultiQuest-Management.exe");
        Require(File.Exists(exe), "Manager EXE missing");
        string root = Path.Combine(_output, "stop-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string manifest = Path.Combine(root, "agents.json");
        await using var fleet = await AgentSimulatorFleet.StartAsync(new SimulatorOptions
        {
            Count = count, BasePort = FindFreeLocalVideoBasePort(count), SameIp = true,
            Seed = 303, ManifestPath = manifest, LocalVideo = true, VideoProfile = "640x360-12",
            FfmpegPath = Option(args, "--ffmpeg") ?? string.Empty, VideoOutputRoot = Path.Combine(root, "sources")
        });
        Require(fleet.Agents.Count == count && fleet.Agents.All(a =>
            System.Net.IPAddress.TryParse(a.Host, out var ip) && System.Net.IPAddress.IsLoopback(ip)), "loopback only");
        using var job = new WindowsOwnedProcessJob();
        using var app = StartProcess(exe, ["--mq-test-mode", "--mq-test-ui-desk",
            "--mq-test-video-mode", "ProductTile", "--mq-test-product-tile-stage", "Video",
            "--mq-test-manifest", manifest, "--mq-test-data-root", root,
            "--mq-test-exit-after-ms", "120000"]);
        try
        {
            job.Assign(app);
            await Task.Run(Exercise).WaitAsync(TimeSpan.FromSeconds(95));
            await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Require(app.ExitCode == 0, "Manager exit");
            Require(fleet.Agents.All(a => a.StopAllExecuted == 2), "duplicate or missing stop");
        }
        finally
        {
            await StopOwnedProcessAsync(app);
        }

        void Exercise()
        {
            var clock = Stopwatch.StartNew();
            void Log(string action) => File.AppendAllText(Path.Combine(root,"stop-ui.log"),
                $"{clock.ElapsedMilliseconds}ms {action}{Environment.NewLine}");
            var owner = new PropertyCondition(AutomationElement.ProcessIdProperty, app.Id);
            PropertyCondition Key(string id) => new(AutomationElement.AutomationIdProperty, id);
            AutomationElement? Dialog() => AutomationElement.RootElement.FindFirst(
                TreeScope.Subtree, new AndCondition(owner, Key("StopResult37")));
            AutomationElement Wait(string label, Func<AutomationElement?> find)
            {
                long end = clock.ElapsedMilliseconds + 20000;
                do
                {
                    if (app.HasExited) throw new InvalidOperationException("Manager exited during " + label);
                    try
                    {
                        var element = find();
                        if (element != null && element.Current.ProcessId == app.Id &&
                            element.Current.IsEnabled && !element.Current.IsOffscreen)
                        {
                            Log(label);
                            return element;
                        }
                    }
                    catch (ElementNotAvailableException) { }
                    Thread.Sleep(40);
                } while (clock.ElapsedMilliseconds < end);
                throw new TimeoutException(label);
            }
            static void Click(AutomationElement e) =>
                ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            var main = Wait("main", () => {
                app.Refresh();
                return app.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(app.MainWindowHandle);
            });
            AutomationElement Ready() => Wait("stop enabled", () => Dialog() == null
                ? main.FindFirst(TreeScope.Descendants, Key("ClassroomStop")) : null);
            var players = new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
            void CheckVideo()
            {
                // Establish two fresh samples per phase. Reject player recreation and stale snapshots.
                var phaseStart = DateTime.UtcNow;
                var baseline = new Dictionary<string, (long Player, long Shown)>(StringComparer.OrdinalIgnoreCase);
                long end = clock.ElapsedMilliseconds + 30000;
                while (clock.ElapsedMilliseconds < end)
                {
                    if (app.HasExited) throw new InvalidOperationException("Manager exited while sampling");
                    Thread.Sleep(250);
                    if (!File.Exists(Path.Combine(root,"Video","manager-video.json"))) continue;
                    var snapshot = ReadManagerSnapshot(root);
                    Require(snapshot.GetProperty("ManagerPid").GetInt32() == app.Id, "foreign snapshot");
                    if (snapshot.GetProperty("CapturedAtUtc").GetDateTime() < phaseStart) continue;
                    var rows = ReadDeviceSnapshots(snapshot);
                    if (rows.Length != count) continue;
                    bool ready = true;
                    foreach (var agent in fleet.Agents)
                    {
                        var row = rows.Single(r => string.Equals(r.GetProperty("DeviceId").GetString(),
                            agent.State.DeviceId, StringComparison.OrdinalIgnoreCase));
                        long player = row.GetProperty("PlayerSessionGeneration").GetInt64();
                        long shown = row.GetProperty("DisplayedPictures").GetInt64();
                        if (player <= 0 || shown <= 0 || !row.GetProperty("IsPlaying").GetBoolean()
                            || row.GetProperty("VideoReadinessEvidence").GetString() != "NativeDecodedAndDisplayed")
                        {
                            ready = false;
                            continue;
                        }
                        Require(!row.GetProperty("IsFrozen").GetBoolean() &&
                            !row.GetProperty("NearBlackWarning").GetBoolean(), "frozen or near-black warning");
                        if (players.TryGetValue(agent.State.DeviceId, out var first))
                            Require(player == first, "player changed across stop");
                        if (baseline.TryAdd(agent.State.DeviceId, (player, shown))) ready = false;
                        var prior = baseline[agent.State.DeviceId];
                        if (prior.Player != player || shown <= prior.Shown) ready = false;
                    }
                    if (!ready) continue;
                    foreach (var pair in baseline) players[pair.Key] = pair.Value.Player;
                    Log($"display counters advancing agents={count}");
                    return;
                }
                throw new TimeoutException("video did not advance on all devices");
            }
            var stop = Ready();
            CheckVideo();
            int round = 0;
            foreach (string id in new[] { "StopOk37", "StopClose37" })
            {
                Require(fleet.Agents.All(a => a.StopAllExecuted == round), "unexpected prior stop");
                Click(stop);
                round++;
                var button = Wait(id, () => Dialog()?.FindFirst(TreeScope.Descendants, Key(id)));
                Click(button);
                Ready();
                long[] stopCounts = fleet.Agents.Select(a => a.StopAllExecuted).ToArray();
                Require(stopCounts.All(value => value == round),
                    $"stop count mismatch round={round} counts={string.Join(",", stopCounts)}");
                Log($"closed {id} round={round} agents={count}");
                CheckVideo();
                stop = Ready();
            }
            ((WindowPattern)main.GetCurrentPattern(WindowPattern.Pattern)).Close();
            Log("requested normal shutdown");
        }
    }
}
