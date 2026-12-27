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

public sealed record AgentRtspRecoveryTarget(
    string? DeviceId,
    string? Host,
    int Port,
    string? RtspUrl,
    int PlayerGeneration,
    long? NetworkRevision);

public sealed record AgentRtspStaggeredStartTarget(
    long StatusSequence,
    long RecoveryEpoch,
    DateTimeOffset RegisteredAtUtc,
    AgentRtspRecoveryTarget RecoveryTarget);

public static class AgentFleetStopPolicy
{
    public static async Task RunFencedAsync<T>(
        IReadOnlyList<T> targets,
        Action<IReadOnlyList<T>> fenceRecovery,
        Func<T, Task> sendAsync,
        int maximumConcurrency)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(fenceRecovery);
        ArgumentNullException.ThrowIfNull(sendAsync);
        if (maximumConcurrency <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumConcurrency));
        }

        T[] targetSnapshot = targets.ToArray();
        if (targetSnapshot.Length == 0)
            return;

        fenceRecovery(targetSnapshot);

        using var sendGate =
            new SemaphoreSlim(
                maximumConcurrency,
                maximumConcurrency);
        Task[] tasks = targetSnapshot
            .Select(async target =>
            {
                await sendGate
                    .WaitAsync()
                    .ConfigureAwait(false);

                try
                {
                    await sendAsync(target)
                        .ConfigureAwait(false);
                }
                finally
                {
                    sendGate.Release();
                }
            })
            .ToArray();

        await Task
            .WhenAll(tasks)
            .ConfigureAwait(false);
    }
}

public sealed class RtspRecoveryEpochTracker
{
    private readonly object _lock = new();
    private sealed class Epoch
    {
        public long Value;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Device, Epoch> _epochs = new();
    private readonly Dictionary<Device, CancellationTokenSource>
        _activeManualRecoveries =
            new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<
            Device,
            HashSet<CancellationTokenSource>>
        _pendingStaggeredStarts =
            new(ReferenceEqualityComparer.Instance);

    public long Capture(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);

        lock (_lock)
        {
            return _epochs.TryGetValue(device, out var epoch)
                ? epoch.Value
                : 0;
        }
    }

    public long Invalidate(Device device)
    {
        long next =
            Invalidate(
                device,
                out CancellationTokenSource? activeRecovery);
        activeRecovery?.Cancel();
        return next;
    }

    public long Invalidate(
        Device device,
        out CancellationTokenSource? activeRecovery)
    {
        ArgumentNullException.ThrowIfNull(device);

        CancellationTokenSource[] staggeredStarts;
        long next;
        lock (_lock)
        {
            next = ++_epochs.GetOrCreateValue(device).Value;
            _activeManualRecoveries.Remove(
                device,
                out activeRecovery);
            staggeredStarts =
                _pendingStaggeredStarts.Remove(
                    device,
                    out HashSet<CancellationTokenSource>?
                        pending)
                    ? pending.ToArray()
                    : [];
        }

        foreach (CancellationTokenSource cancellation
                 in staggeredStarts)
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        return next;
    }

    public bool IsCurrent(
        Device device,
        long expectedEpoch)
    {
        ArgumentNullException.ThrowIfNull(device);

        lock (_lock)
        {
            return Capture(device) == expectedEpoch;
        }
    }

    public bool TryRegisterManualRecovery(
        Device device,
        CancellationTokenSource cancellation,
        out long epoch)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(cancellation);

        lock (_lock)
        {
            if (_activeManualRecoveries.ContainsKey(device))
            {
                epoch = 0;
                return false;
            }

            epoch = Capture(device);
            _activeManualRecoveries[device] = cancellation;
            return true;
        }
    }

    public bool TryRegisterStaggeredStart(
        Device device,
        CancellationTokenSource cancellation,
        long expectedEpoch)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(cancellation);

        lock (_lock)
        {
            long currentEpoch = Capture(device);
            if (cancellation.IsCancellationRequested ||
                currentEpoch != expectedEpoch)
            {
                return false;
            }

            if (!_pendingStaggeredStarts.TryGetValue(
                    device,
                    out HashSet<CancellationTokenSource>?
                        pending))
            {
                pending = [];
                _pendingStaggeredStarts.Add(
                    device,
                    pending);
            }

            pending.Add(cancellation);
            return true;
        }
    }

    public bool TryAcceptStatusSequence(
        Device device,
        long expectedEpoch,
        long candidateSequence)
    {
        ArgumentNullException.ThrowIfNull(device);

        lock (_lock)
        {
            long currentEpoch = Capture(device);
            return currentEpoch == expectedEpoch &&
                AgentStatusSequencePolicy.TryAdvance(
                    ref device.LastAgentStatusSequence,
                    candidateSequence);
        }
    }

    public bool ReleaseManualRecovery(
        Device device,
        CancellationTokenSource cancellation)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(cancellation);

        lock (_lock)
        {
            if (!_activeManualRecoveries.TryGetValue(
                    device,
                    out CancellationTokenSource? active) ||
                !ReferenceEquals(active, cancellation))
            {
                return false;
            }

            return _activeManualRecoveries.Remove(device);
        }
    }

    public bool ReleaseStaggeredStart(
        Device device,
        CancellationTokenSource cancellation)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(cancellation);

        lock (_lock)
        {
            if (!_pendingStaggeredStarts.TryGetValue(
                    device,
                    out HashSet<CancellationTokenSource>?
                        pending) ||
                !pending.Remove(cancellation))
            {
                return false;
            }

            if (pending.Count == 0)
            {
                _pendingStaggeredStarts.Remove(device);
            }

            return true;
        }
    }

    public bool IsStaggeredStartCurrent(
        Device device,
        CancellationTokenSource cancellation,
        long expectedEpoch)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(cancellation);

        lock (_lock)
        {
            if (cancellation.IsCancellationRequested)
                return false;

            long currentEpoch = Capture(device);
            return currentEpoch == expectedEpoch &&
                _pendingStaggeredStarts.TryGetValue(
                    device,
                    out HashSet<CancellationTokenSource>?
                        pending) &&
                pending.Contains(cancellation);
        }
    }

    public bool TryRunStaggeredStart(
        Device device,
        CancellationTokenSource cancellation,
        long expectedEpoch,
        Func<bool> isTargetCurrent,
        Action start)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(cancellation);
        ArgumentNullException.ThrowIfNull(isTargetCurrent);
        ArgumentNullException.ThrowIfNull(start);

        lock (_lock)
        {
            long currentEpoch = Capture(device);
            if (cancellation.IsCancellationRequested ||
                currentEpoch != expectedEpoch ||
                !_pendingStaggeredStarts.TryGetValue(
                    device,
                    out HashSet<CancellationTokenSource>?
                        pending) ||
                !pending.Contains(cancellation) ||
                !isTargetCurrent())
            {
                return false;
            }

            pending.Remove(cancellation);
            if (pending.Count == 0)
            {
                _pendingStaggeredStarts.Remove(device);
            }

            start();
            return true;
        }
    }

    public bool IsManualRecoveryCurrent(
        Device device,
        CancellationToken cancellationToken,
        long expectedEpoch)
    {
        ArgumentNullException.ThrowIfNull(device);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_lock)
        {
            if (Capture(device) != expectedEpoch)
            {
                return false;
            }

            return _activeManualRecoveries.TryGetValue(
                    device,
                    out CancellationTokenSource? active) &&
                active.Token == cancellationToken;
        }
    }

    public void ThrowIfManualRecoveryInvalid(
        Device device,
        CancellationToken cancellationToken,
        long expectedEpoch)
    {
        if (IsManualRecoveryCurrent(
                device,
                cancellationToken,
                expectedEpoch))
        {
            return;
        }

        throw new OperationCanceledException(
            "수동 미러링 복구 세션이 중지 또는 무효화되었습니다.",
            cancellationToken);
    }
}

public sealed class RtspRecoveryPendingSlot<TRequest>
    where TRequest : class
{
    private readonly object _lock = new();
    private readonly Dictionary<string, TRequest> _active =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TRequest> _pending =
        new(StringComparer.OrdinalIgnoreCase);

    public int PendingCount
    {
        get
        {
            lock (_lock)
                return _pending.Count;
        }
    }

    public bool IsActive(string operationKey)
    {
        if (string.IsNullOrWhiteSpace(operationKey))
            return false;

        lock (_lock)
            return _active.ContainsKey(operationKey);
    }

    public bool TrySubmitOrReplace(
        string operationKey,
        TRequest request,
        out TRequest? superseded)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationKey);
        ArgumentNullException.ThrowIfNull(request);

        lock (_lock)
        {
            if (!_active.ContainsKey(operationKey))
            {
                _active.Add(operationKey, request);
                superseded = null;
                return true;
            }

            _pending.TryGetValue(operationKey, out superseded);
            _pending[operationKey] = request;
            return false;
        }
    }

    public bool Complete(
        string operationKey,
        out TRequest? next)
    {
        next = null;
        if (string.IsNullOrWhiteSpace(operationKey))
        {
            return false;
        }

        lock (_lock)
        {
            if (!_active.ContainsKey(operationKey))
            {
                return false;
            }

            if (_pending.Remove(operationKey, out next))
            {
                _active[operationKey] = next!;
                return true;
            }

            _active.Remove(operationKey);
            return true;
        }
    }

    public bool Complete(
        string operationKey,
        TRequest completed,
        out TRequest? next)
    {
        ArgumentNullException.ThrowIfNull(completed);

        next = null;
        if (string.IsNullOrWhiteSpace(operationKey))
        {
            return false;
        }

        lock (_lock)
        {
            if (!_active.TryGetValue(
                    operationKey,
                    out TRequest? active) ||
                !ReferenceEquals(active, completed))
            {
                return false;
            }

            if (_pending.Remove(operationKey, out next))
            {
                _active[operationKey] = next!;
                return true;
            }

            _active.Remove(operationKey);
            return true;
        }
    }

    public TRequest? Invalidate(
        string operationKey)
    {
        if (string.IsNullOrWhiteSpace(operationKey))
            return null;

        lock (_lock)
        {
            _pending.TryGetValue(
                operationKey,
                out TRequest? pending);
            _pending.Remove(operationKey);
            _active.Remove(operationKey);
            return pending;
        }
    }

    public IReadOnlyList<TRequest> InvalidateWhere(
        Predicate<TRequest> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        lock (_lock)
        {
            string[] keys = _active
                .Where(pair => predicate(pair.Value))
                .Select(pair => pair.Key)
                .Concat(
                    _pending
                        .Where(pair => predicate(pair.Value))
                        .Select(pair => pair.Key))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var invalidated = new List<TRequest>(keys.Length * 2);

            foreach (string key in keys)
            {
                if (_active.Remove(
                        key,
                        out TRequest? active) &&
                    active != null)
                {
                    invalidated.Add(active);
                }

                if (_pending.Remove(
                        key,
                        out TRequest? pending) &&
                    pending != null)
                {
                    invalidated.Add(pending);
                }
            }

            return invalidated;
        }
    }
}

internal sealed class RtspReceiveGuard
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Sequence, bool Removed)> _blocked =
        new(StringComparer.OrdinalIgnoreCase);

    public void Block(string id, long sequence, bool removed)
    {
        if (AgentIdentity.IsValidDeviceId(id))
            _blocked[id.Trim()] = (sequence, removed);
    }

    public bool IsBlocked(string? id) =>
        id != null && _blocked.ContainsKey(id.Trim());

    public bool CanDiscover(string? id, long sequence, bool manual, bool conflict)
    {
        if (id == null || !_blocked.TryGetValue(id.Trim(), out var state))
            return true;

        return sequence > state.Sequence && !conflict && (manual || !state.Removed);
    }

    public bool AcceptIdentity(string id, string? responseId, long sequence, bool manual)
    {
        if (string.IsNullOrEmpty(id) || !_blocked.TryGetValue(id, out var state))
            return true;
        return manual && sequence > state.Sequence &&
            string.Equals(id, responseId?.Trim(), StringComparison.OrdinalIgnoreCase) &&
            _blocked.TryRemove(id, out _);
    }
}

internal sealed class RtspRestartWindow
{
    private readonly Queue<long> _attempts = new();

    public bool TryReserve(long now)
    {
        // 기존 20초 간격 3회 예산을 endpoint 전환과 짧은 영상 복귀에도 공유한다.
        while (_attempts.TryPeek(out long first) && now - first >= 60_000)
            _attempts.Dequeue();
        if (_attempts.Count >= 3)
            return false;
        _attempts.Enqueue(now);
        return true;
    }
}

public static class AgentRtspRecoveryPolicy
{
    internal static bool IsCurrentPlayer(
        object? current, object source, int currentGeneration, int eventGeneration) =>
        ReferenceEquals(current, source) && currentGeneration == eventGeneration;

    internal static bool HasRecentVideo(bool ready, double ageMs) =>
        ready && ageMs >= 0 && ageMs < 3_000;

    public static bool DidRtspEndpointBecomeReachable(
        bool hadPreviousObservation,
        bool previousReachable,
        bool currentReachable)
    {
        return currentReachable &&
            (!hadPreviousObservation || !previousReachable);
    }

    public static bool ShouldReconnectMissingClient(
        string? streamState,
        int? agentRtspClientCount,
        bool statusCurrent,
        bool manualStop,
        bool receivingSuppressed,
        double playerAgeMilliseconds,
        double videoEvidenceAgeMilliseconds)
    {
        if (!statusCurrent ||
            manualStop ||
            receivingSuppressed ||
            agentRtspClientCount != 0 ||
            !string.Equals(
                streamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        const double MinimumEvidenceAgeMilliseconds =
            3_000;
        return playerAgeMilliseconds >=
                   MinimumEvidenceAgeMilliseconds &&
            videoEvidenceAgeMilliseconds >=
                   MinimumEvidenceAgeMilliseconds;
    }

    public static bool IsRequestContextCurrent(
        long expectedRecoveryEpoch,
        long currentRecoveryEpoch,
        long expectedDiscoveryGeneration,
        long currentDiscoveryGeneration,
        bool isCancellationRequested)
    {
        return !isCancellationRequested &&
            expectedRecoveryEpoch ==
                currentRecoveryEpoch &&
            expectedDiscoveryGeneration ==
                currentDiscoveryGeneration;
    }

    public static bool IsEpochCurrent(
        long expectedEpoch,
        long currentEpoch) =>
        expectedEpoch == currentEpoch;

    public static bool ShouldConsumeDownMarker(
        bool cooldownPassed,
        bool restartCompleted) =>
        cooldownPassed && restartCompleted;

    public static bool IsStaggeredStartCurrent(
        AgentRtspStaggeredStartTarget expected,
        long currentStatusSequence,
        long currentRecoveryEpoch,
        DateTimeOffset currentRegisteredAtUtc,
        AgentRtspRecoveryTarget currentRecoveryTarget,
        string? currentStreamState,
        bool? managementNetworkAvailable,
        string? managementIpv4,
        bool statusCurrent = true,
        bool manualStop = false,
        bool initialStart = false)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(
            currentRecoveryTarget);

        return expected.StatusSequence ==
                   currentStatusSequence &&
            IsEpochCurrent(
                expected.RecoveryEpoch,
                currentRecoveryEpoch) &&
            expected.RegisteredAtUtc ==
                currentRegisteredAtUtc &&
            IsTargetCurrent(
                expected.RecoveryTarget,
                currentRecoveryTarget) &&
            (statusCurrent || initialStart) &&
            IsStartAllowed(
                currentStreamState,
                managementNetworkAvailable,
                managementIpv4,
                currentRecoveryTarget.RtspUrl,
                requireRunning: true,
                manualStop: manualStop);
    }

    public static bool IsTargetCurrent(
        AgentRtspRecoveryTarget expected,
        AgentRtspRecoveryTarget current)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(current);

        return IsTargetCurrent(
            expected.DeviceId,
            expected.Host,
            expected.Port,
            expected.RtspUrl,
            expected.PlayerGeneration,
            expected.NetworkRevision,
            current.DeviceId,
            current.Host,
            current.Port,
            current.RtspUrl,
            current.PlayerGeneration,
            current.NetworkRevision);
    }

    public static bool IsTargetCurrent(
        string? expectedDeviceId,
        string? expectedHost,
        int expectedPort,
        string? expectedRtspUrl,
        int expectedPlayerGeneration,
        long? expectedNetworkRevision,
        string? currentDeviceId,
        string? currentHost,
        int currentPort,
        string? currentRtspUrl,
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

    public static bool IsStartAllowed(
        string? streamState,
        bool? managementNetworkAvailable,
        string? managementIpv4,
        string? rtspUrl,
        bool requireRunning,
        bool manualStop = false)
    {
        if (manualStop)
        {
            return false;
        }

        string state =
            streamState?.Trim() ?? string.Empty;
        if (requireRunning &&
            !string.Equals(
                state,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (state.Equals(
                "STOPPED",
                StringComparison.OrdinalIgnoreCase) ||
            state.Equals(
                "STOPPING",
                StringComparison.OrdinalIgnoreCase) ||
            state.Equals(
                "IDLE",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (managementNetworkAvailable == false)
            return false;

        if (string.IsNullOrWhiteSpace(rtspUrl) ||
            !AgentRtspEndpointPolicy.TryParse(
                rtspUrl,
                out string rtspHost,
                out _))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(managementIpv4) ||
            string.Equals(
                managementIpv4,
                rtspHost,
                StringComparison.OrdinalIgnoreCase);
    }
}

public static class AgentStatusSequencePolicy
{
    public static bool TryAdvance(
        ref long lastAppliedSequence,
        long candidateSequence)
    {
        while (true)
        {
            long current =
                Interlocked.Read(ref lastAppliedSequence);
            if (candidateSequence <= current)
                return false;

            if (Interlocked.CompareExchange(
                    ref lastAppliedSequence,
                    candidateSequence,
                    current) == current)
            {
                return true;
            }
        }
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
