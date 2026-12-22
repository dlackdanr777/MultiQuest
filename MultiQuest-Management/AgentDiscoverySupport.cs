using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace MultiQuest_Management;

public sealed class AgentNetworkAdapterSnapshot
{
    public string Name { get; init; } = string.Empty;
    public bool IsUp { get; init; }
    public NetworkInterfaceType Type { get; init; }
    public string? IPv4Address { get; init; }
}

public static class AgentDiscoveryRetentionPolicy
{
    public static IReadOnlyList<string> SelectTilesToStop(
        IEnumerable<string> existingHosts,
        IEnumerable<string> activeHosts,
        bool stopMissingAgents = false)
    {
        if (!stopMissingAgents)
            return Array.Empty<string>();

        HashSet<string> active =
            new(
                activeHosts ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
        return (existingHosts ?? Array.Empty<string>())
            .Where(host =>
                !string.IsNullOrWhiteSpace(host) &&
                !active.Contains(host))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

}

public static class AgentDiscoveryRequestPolicy
{
    public static bool ShouldMarkManagerConnection(
        string source) =>
        string.Equals(
            source,
            "Registered",
            StringComparison.OrdinalIgnoreCase);
}

public static class AgentRtspEndpointPolicy
{
    public static bool TryParse(
        string rtspUrl,
        out string host,
        out int port)
    {
        host = string.Empty;
        port = 0;
        if (!Uri.TryCreate(
                rtspUrl,
                UriKind.Absolute,
                out Uri? uri) ||
            !string.Equals(
                uri.Scheme,
                "rtsp",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        host = uri.Host;
        if (uri.Port == 0)
            return false;
        port = uri.Port > 0 ? uri.Port : 8554;
        if (string.IsNullOrWhiteSpace(host) || port <= 0)
            return false;

        return !IPAddress.TryParse(host, out IPAddress? address) ||
            !IPAddress.Any.Equals(address) &&
            !IPAddress.IPv6Any.Equals(address);
    }
}

public static class AgentRtspRecoveryPolicy
{
    public static bool IsTargetCurrent(
        string expectedDeviceId,
        string expectedHost,
        int expectedPort,
        string expectedRtspUrl,
        int expectedPlayerGeneration,
        long? expectedNetworkRevision,
        string currentDeviceId,
        string currentHost,
        int currentPort,
        string currentRtspUrl,
        int currentPlayerGeneration,
        long? currentNetworkRevision)
    {
        if (AgentIdentity.IsValidDeviceId(expectedDeviceId) &&
            !string.Equals(
                expectedDeviceId,
                currentDeviceId,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return string.Equals(
                   expectedHost,
                   currentHost,
                   StringComparison.OrdinalIgnoreCase) &&
            expectedPort == currentPort &&
            string.Equals(
                expectedRtspUrl,
                currentRtspUrl,
                StringComparison.OrdinalIgnoreCase) &&
            expectedPlayerGeneration ==
                currentPlayerGeneration &&
            expectedNetworkRevision ==
                currentNetworkRevision;
    }
}

public static class AgentNetworkCandidateBuilder
{
    public static IReadOnlyList<string> Build(
        IEnumerable<AgentNetworkAdapterSnapshot> adapters)
    {
        var candidates = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        foreach (AgentNetworkAdapterSnapshot adapter in
                 adapters ?? Array.Empty<AgentNetworkAdapterSnapshot>())
        {
            if (adapter == null ||
                !adapter.IsUp ||
                IsVirtualAdapter(adapter.Name) ||
                adapter.Type is not (
                    NetworkInterfaceType.Ethernet or
                    NetworkInterfaceType.Wireless80211) ||
                !IPAddress.TryParse(
                    adapter.IPv4Address,
                    out IPAddress? ipAddress) ||
                ipAddress == null ||
                ipAddress.AddressFamily != AddressFamily.InterNetwork ||
                !IsPrivateIPv4(ipAddress))
            {
                continue;
            }

            byte[] bytes = ipAddress.GetAddressBytes();
            string prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
            for (int address = 2; address <= 254; address++)
            {
                string candidate = prefix + address;
                if (!string.Equals(
                        candidate,
                        ipAddress.ToString(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(candidate);
                }
            }
        }

        return candidates
            .OrderBy(address => address, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<AgentNetworkAdapterSnapshot>
        SnapshotActiveAdapters()
    {
        var snapshots = new List<AgentNetworkAdapterSnapshot>();

        try
        {
            foreach (NetworkInterface adapter in
                     NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                IPAddress? address = adapter
                    .GetIPProperties()
                    .UnicastAddresses
                    .Select(unicast => unicast.Address)
                    .FirstOrDefault(candidate =>
                        candidate.AddressFamily ==
                            AddressFamily.InterNetwork &&
                        IsPrivateIPv4(candidate));

                if (address != null)
                {
                    snapshots.Add(
                        new AgentNetworkAdapterSnapshot
                        {
                            Name =
                                $"{adapter.Name} {adapter.Description}",
                            IsUp = true,
                            Type = adapter.NetworkInterfaceType,
                            IPv4Address = address.ToString()
                        });
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(
                $"[Discovery] Adapter snapshot failed: " +
                $"{ex.GetType().Name}: {ex.Message}");
        }

        return snapshots;
    }

    private static bool IsVirtualAdapter(string name)
    {
        string normalized = name ?? string.Empty;
        string[] markers =
        {
            "virtual",
            "vethernet",
            "hyper-v",
            "vmware",
            "virtualbox",
            "vpn",
            "tap-",
            "tun ",
            "wireguard",
            "zerotier",
            "wsl",
            "docker",
            "npcap",
            "bluetooth",
            "pseudo"
        };

        return markers.Any(marker =>
            normalized.Contains(
                marker,
                StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPrivateIPv4(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
            bytes[0] == 172 &&
                bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 &&
                bytes[1] == 168;
    }
}

public sealed class AgentDiscoveryBackoff
{
    private readonly long[] _delayMilliseconds;
    private readonly Dictionary<string, BackoffEntry> _entries =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public AgentDiscoveryBackoff(
        IEnumerable<long>? delayMilliseconds = null)
    {
        _delayMilliseconds = (
            delayMilliseconds ?? new long[]
            {
                1_000,
                3_000,
                7_000,
                15_000,
                30_000
            })
            .Select(delay => Math.Max(0, delay))
            .ToArray();

        if (_delayMilliseconds.Length == 0)
            throw new ArgumentException(
                "At least one delay is required.",
                nameof(delayMilliseconds));
    }

    public bool ShouldAttempt(string key, long nowMilliseconds)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        lock (_lock)
        {
            return !_entries.TryGetValue(
                    key.Trim(),
                    out BackoffEntry? entry) ||
                nowMilliseconds >= entry.NextAttemptMilliseconds;
        }
    }

    public void RecordSuccess(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        lock (_lock)
            _entries.Remove(key.Trim());
    }

    public void RecordFailure(string key, long nowMilliseconds)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        string normalized = key.Trim();
        lock (_lock)
        {
            int failureCount =
                _entries.TryGetValue(normalized, out BackoffEntry? entry)
                    ? entry.FailureCount
                    : 0;
            int delayIndex = Math.Min(
                failureCount,
                _delayMilliseconds.Length - 1);

            _entries[normalized] = new BackoffEntry
            {
                FailureCount = Math.Min(failureCount + 1, int.MaxValue),
                NextAttemptMilliseconds =
                    nowMilliseconds + _delayMilliseconds[delayIndex]
            };
        }
    }

    public void Reset()
    {
        lock (_lock)
            _entries.Clear();
    }

    private sealed class BackoffEntry
    {
        public int FailureCount { get; init; }
        public long NextAttemptMilliseconds { get; init; }
    }
}

internal sealed class AgentDiscoveryMetrics
{
    private int _activeRequests;
    private int _maxConcurrentRequests;
    private int _totalRequests;
    private int _uniqueTargets;
    private int _duplicateTargets;

    public int MaxConcurrentRequests =>
        Volatile.Read(ref _maxConcurrentRequests);
    public int TotalRequests =>
        Volatile.Read(ref _totalRequests);
    public int UniqueTargets =>
        Volatile.Read(ref _uniqueTargets);
    public int DuplicateTargets =>
        Volatile.Read(ref _duplicateTargets);

    public int BeginTargetSet(IEnumerable<string> targets)
    {
        int total = targets.Count();
        int distinct = targets
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        Interlocked.Add(ref _uniqueTargets, distinct);
        Interlocked.Add(ref _duplicateTargets, total - distinct);
        return distinct;
    }

    public IDisposable RequestScope()
    {
        int active = Interlocked.Increment(ref _activeRequests);
        Interlocked.Increment(ref _totalRequests);

        int observed = Volatile.Read(ref _maxConcurrentRequests);
        while (active > observed)
        {
            int updated = Interlocked.CompareExchange(
                ref _maxConcurrentRequests,
                active,
                observed);
            if (updated == observed)
                break;

            observed = updated;
        }

        return new Scope(
            () => Interlocked.Decrement(ref _activeRequests));
    }

    public void Log(string operation)
    {
        Debug.WriteLine(
            $"[DiscoveryMetrics] operation={operation} " +
            $"unique={UniqueTargets} duplicate={DuplicateTargets} " +
            $"requests={TotalRequests} " +
            $"maxConcurrent={MaxConcurrentRequests}");
    }

    private sealed class Scope : IDisposable
    {
        private Action? _dispose;

        public Scope(Action dispose)
        {
            _dispose = dispose;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _dispose, null)?.Invoke();
        }
    }
}
