using System.Text.Json;

namespace MultiQuest.AgentSimulator;

public sealed class AgentSimulatorFleet : IAsyncDisposable
{
    private AgentSimulatorFleet(
        SimulatorOptions options,
        SimulatedAgent[] agents)
    {
        Options = options;
        Agents = agents;
    }

    public SimulatorOptions Options { get; }
    public IReadOnlyList<SimulatedAgent> Agents { get; }

    public static async Task<AgentSimulatorFleet> StartAsync(
        SimulatorOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count is < 1 or > 128)
            throw new ArgumentOutOfRangeException(
                nameof(options.Count),
                "가상 Agent 수는 1~128입니다.");
        if (options.BasePort is < 1024 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(options.BasePort));

        SimulatedAgent[] agents = new SimulatedAgent[options.Count];
        try
        {
            for (int index = 0; index < agents.Length; index++)
            {
                string host = options.SameIp
                    ? "127.0.0.1"
                    : $"127.0.0.{Math.Min(254, index + 2)}";
                int port = options.SameIp
                    ? options.BasePort + index
                    : options.BasePort;
                agents[index] = new SimulatedAgent(
                    index,
                    host,
                    port,
                    options.Seed,
                    options);
                await agents[index].StartAsync(cancellationToken);
            }

            var fleet = new AgentSimulatorFleet(options, agents);
            if (!string.IsNullOrWhiteSpace(options.ManifestPath))
                await fleet.WriteManifestAsync(options.ManifestPath);
            return fleet;
        }
        catch
        {
            foreach (SimulatedAgent? agent in agents)
            {
                if (agent != null)
                    await agent.DisposeAsync();
            }
            throw;
        }
    }

    public async Task SwapEndpointsAsync(int left, int right)
    {
        SimulatedAgent first = Agents[left];
        SimulatedAgent second = Agents[right];
        string firstHost = first.Host;
        int firstPort = first.Port;
        string secondHost = second.Host;
        int secondPort = second.Port;

        await first.StopAsync();
        await second.StopAsync();
        await first.MoveToAsync(secondHost, secondPort);
        await second.MoveToAsync(firstHost, firstPort);
        await WriteManifestIfConfiguredAsync();
    }

    public async Task MoveAsync(
        int index,
        string host,
        int port)
    {
        await Agents[index].MoveToAsync(host, port);
        await WriteManifestIfConfiguredAsync();
    }

    public async Task WriteManifestAsync(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var manifest = new SimulatorManifest
        {
            Seed = Options.Seed,
            Count = Agents.Count,
            Agents = Agents.Select(agent => agent.ManifestEntry).ToList()
        };
        await File.WriteAllTextAsync(
            fullPath,
            JsonSerializer.Serialize(
                manifest,
                new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    public async Task DisconnectAsync(int index) =>
        await Agents[index].DisconnectAsync();

    public async Task ReconnectAsync(int index) =>
        await Agents[index].ReconnectAsync();

    public async ValueTask DisposeAsync()
    {
        foreach (SimulatedAgent agent in Agents.Reverse())
            await agent.DisposeAsync();
    }

    private Task WriteManifestIfConfiguredAsync() =>
        string.IsNullOrWhiteSpace(Options.ManifestPath)
            ? Task.CompletedTask
            : WriteManifestAsync(Options.ManifestPath);
}
