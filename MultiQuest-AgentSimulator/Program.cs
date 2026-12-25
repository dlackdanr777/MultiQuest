using MultiQuest.AgentSimulator;

const int defaultSeed = 303;
if (Has(args, "--help") || Has(args, "/?"))
{
    Console.WriteLine(
        "MultiQuest-AgentSimulator --count 1..128 --base-port 19080 " +
        "--address-mode same-ip|device-loopback --seed 303 " +
        "--manifest path [--duration-seconds 0] " +
        "[--local-video --video-profile 640x360-12 " +
        "--ffmpeg path --video-output path]");
    return 0;
}

int count = Int32Option(args, "--count", 1);
int seed = Int32Option(args, "--seed", defaultSeed);
int basePort = Int32Option(args, "--base-port", 19080);
int durationSeconds = Int32Option(args, "--duration-seconds", 0);
bool localVideo = Has(args, "--local-video");
bool sameIp = !string.Equals(
    Option(args, "--address-mode"),
    "device-loopback",
    StringComparison.OrdinalIgnoreCase);
string manifest = Option(args, "--manifest") ??
    Path.Combine("TestResults", "simulator-manifest.json");

await using var fleet = await AgentSimulatorFleet.StartAsync(
    new SimulatorOptions
    {
        Count = count,
        Seed = seed,
        BasePort = basePort,
        SameIp = sameIp,
        ManifestPath = manifest,
        LocalVideo = localVideo,
        VideoProfile =
            Option(args, "--video-profile") ??
            "640x360-12",
        FfmpegPath =
            Option(args, "--ffmpeg") ??
            string.Empty,
        VideoOutputRoot =
            Option(args, "--video-output") ??
            Path.Combine(
                Path.GetDirectoryName(
                    Path.GetFullPath(
                        manifest)) ??
                "TestResults",
                "local-video")
    });

Console.WriteLine(
    $"READY count={fleet.Agents.Count} seed={seed} " +
    $"localVideo={localVideo} manifest={manifest}");
foreach (SimulatedAgent agent in fleet.Agents)
    Console.WriteLine(
        $"  {agent.Index + 1:D2} {agent.Host}:{agent.Port} {agent.State.DeviceId}");

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    stop.Cancel();
};
try
{
    if (durationSeconds > 0)
    {
        await Task.Delay(
            TimeSpan.FromSeconds(durationSeconds),
            stop.Token);
    }
    else
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token);
    }
}
catch (OperationCanceledException)
{
}

Console.WriteLine("STOPPED");
return 0;

static string? Option(string[] values, string name)
{
    for (int index = values.Length - 2; index >= 0; index--)
    {
        if (string.Equals(values[index], name, StringComparison.OrdinalIgnoreCase))
            return values[index + 1];
    }
    return null;
}

static bool Has(string[] values, string name) =>
    values.Any(value =>
        string.Equals(value, name, StringComparison.OrdinalIgnoreCase));

static int Int32Option(string[] values, string name, int fallback) =>
    int.TryParse(Option(values, name), out int value) ? value : fallback;
