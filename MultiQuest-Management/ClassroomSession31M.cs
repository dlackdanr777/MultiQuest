using System;
using System.Collections.Generic;
using System.Linq;

namespace MultiQuest_Management;

internal enum ClassroomSessionPhase31M
{
    Idle,
    Preparing,
    Active,
    Ended
}

internal readonly record struct ClassroomSessionWakeToken31M(
    Guid SessionId,
    long SessionSequence,
    string TargetKey,
    long RequestSequence,
    long ReservedAtMs);

internal static class ClassroomSessionPolicy31M
{
    internal static bool CanWake(
        bool validIdentity,
        bool endpointAvailable,
        bool commandGuardSupported,
        bool manualStop,
        bool ready,
        bool deviceOffline,
        bool hot,
        int attempts,
        long nowMs,
        long nextWakeAtMs) =>
        validIdentity &&
        endpointAvailable &&
        commandGuardSupported &&
        !manualStop &&
        !ready &&
        !deviceOffline &&
        !hot &&
        attempts < 2 &&
        nowMs >= nextWakeAtMs;

    internal static bool ShouldResumePreparing(
        long elapsedMs,
        int ready,
        int total) =>
        elapsedMs < 30_000 && (total == 0 || ready < total);
}

internal sealed class ClassroomSession31M
{
    private readonly Dictionary<string, Target> targets;
    private long requestSequence;

    internal ClassroomSession31M(
        IEnumerable<string> targetKeys,
        long nowMs)
    {
        SessionId = Guid.NewGuid();
        StartedAtUtc = DateTime.UtcNow;
        StartedAtMs = nowMs;
        LeaseExpiresAtMs = nowMs + 90_000;
        Sequence = 1;
        Phase = ClassroomSessionPhase31M.Preparing;
        targets = targetKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                key => key,
                key => new Target(key, nowMs),
                StringComparer.OrdinalIgnoreCase);
    }

    internal Guid SessionId { get; }
    internal long Sequence { get; private set; }
    internal long StartedAtMs { get; }
    internal DateTime StartedAtUtc { get; }
    internal DateTime? EndedAtUtc { get; private set; }
    internal string? EndReason { get; private set; }
    internal long LeaseExpiresAtMs { get; private set; }
    internal ClassroomSessionPhase31M Phase { get; private set; }
    internal int TargetCount => targets.Count;
    internal int ReadyCount => targets.Count(item => item.Value.Ready);
    internal int WakeRequests => targets.Sum(item => item.Value.WakeAttempts);
    internal bool IsOpen =>
        Phase is ClassroomSessionPhase31M.Preparing or
            ClassroomSessionPhase31M.Active;

    internal bool TryReserveWake(
        string key,
        long nowMs,
        bool canWake,
        out ClassroomSessionWakeToken31M token)
    {
        token = default;
        if (!IsOpen || nowMs > LeaseExpiresAtMs ||
            !targets.TryGetValue(key, out Target? target) ||
            target.WakeInFlight ||
            !CanObserve(key, nowMs) ||
            !ClassroomSessionPolicy31M.CanWake(
                target.ValidIdentity,
                target.EndpointAvailable,
                target.CommandGuardSupported,
                target.ManualStop,
                target.Ready,
                target.Offline,
                target.Hot,
                target.WakeAttempts,
                nowMs,
                target.NextWakeAtMs) ||
            !canWake)
            return false;

        target.WakeInFlight = true;
        target.WakeAttempts++;
        target.LastWakeRequestAtMs = nowMs;
        target.NextWakeAtMs = nowMs + 10_000;
        token = new(
            SessionId,
            Sequence,
            key,
            target.RequestId = ++requestSequence,
            nowMs);
        return true;
    }

    internal bool RecordWakeResponse(
        ClassroomSessionWakeToken31M token,
        bool accepted,
        string result)
    {
        if (!IsOpen ||
            token.SessionId != SessionId ||
            token.SessionSequence != Sequence ||
            !targets.TryGetValue(token.TargetKey, out Target? target) ||
            token.RequestSequence != target.RequestId || !target.WakeInFlight ||
            token.ReservedAtMs != target.LastWakeRequestAtMs)
            return false;
        target.WakeInFlight = false;
        target.LastWakeAccepted = accepted;
        if (accepted) target.AcceptCount++;
        target.LastWakeResult = result;
        return true;
    }

    internal void Observe(
        string key,
        long nowMs,
        bool validIdentity,
        bool endpointAvailable,
        bool commandGuardSupported,
        bool ready,
        bool manualStop,
        bool offline,
        bool hot)
    {
        if (!targets.TryGetValue(key, out Target? target))
            return;
        target.ValidIdentity = validIdentity;
        target.EndpointAvailable = endpointAvailable;
        target.CommandGuardSupported = commandGuardSupported;
        target.Ready = ready;
        target.ManualStop = manualStop;
        target.Offline = offline;
        target.Hot = hot;
        target.LastObservedAtMs = nowMs;
        if (Phase == ClassroomSessionPhase31M.Preparing &&
            !ClassroomSessionPolicy31M.ShouldResumePreparing(
                nowMs - StartedAtMs,
                ReadyCount,
                TargetCount))
            Phase = ClassroomSessionPhase31M.Active;
    }

    internal bool Renew(long nowMs)
    {
        if (!IsOpen)
            return false;
        if (nowMs > LeaseExpiresAtMs)
        {
            End("expired", nowMs);
            return false;
        }
        if (Phase == ClassroomSessionPhase31M.Preparing &&
            !ClassroomSessionPolicy31M.ShouldResumePreparing(
                nowMs - StartedAtMs,
                ReadyCount,
                TargetCount))
            Phase = ClassroomSessionPhase31M.Active;
        LeaseExpiresAtMs = nowMs + 90_000;
        return true;
    }

    internal void End(string reason, long nowMs)
    {
        if (!IsOpen)
            return;
        Sequence++;
        Phase = ClassroomSessionPhase31M.Ended;
        EndReason = reason;
        EndedAtUtc = DateTime.UtcNow;
        LeaseExpiresAtMs = nowMs;
        foreach (Target target in targets.Values)
            target.WakeInFlight = false;
    }

    internal object Snapshot() =>
        new
        {
            sessionId = SessionId,
            sequence = Sequence,
            phase = Phase.ToString(),
            startedUtc = StartedAtUtc,
            endedUtc = EndedAtUtc,
            endReason = EndReason,
            leaseUntilMs = LeaseExpiresAtMs,
            total = TargetCount,
            ready = ReadyCount,
            needsAttention = TargetCount - ReadyCount,
            wakeRequests = WakeRequests,
            acceptedRequests31N = targets.Sum(x => x.Value.AcceptCount),
            wakeAccepted = targets.Count(item =>
                item.Value.LastWakeAccepted == true),
            targets = targets.Values
                .OrderBy(item => item.Key, StringComparer.Ordinal)
                .Select((item, index) => new
                {
                    key = "T" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ready = item.Ready,
                    offline = item.Offline,
                    manualStop = item.ManualStop,
                    hot = item.Hot,
                    wakeAttempts = item.WakeAttempts,
                    wakeInFlight = item.WakeInFlight,
                    lastWakeAtMs = item.LastWakeRequestAtMs,
                    lastWakeAccepted = item.LastWakeAccepted,
                    lastWakeResult = item.LastWakeResult
                })
                .ToArray()
        };

    internal bool CanObserve(string key, long nowMs) =>
        IsOpen &&
        targets.TryGetValue(key, out Target? target) &&
        nowMs <= LeaseExpiresAtMs;

    private sealed class Target
    {
        internal Target(string key, long nowMs)
        {
            Key = key;
            NextWakeAtMs = nowMs;
        }

        internal string Key { get; }
        internal bool Ready { get; set; }
        internal bool ValidIdentity { get; set; }
        internal bool EndpointAvailable { get; set; }
        internal bool CommandGuardSupported { get; set; }
        internal bool ManualStop { get; set; }
        internal bool Offline { get; set; } = true;
        internal bool Hot { get; set; }
        internal long RequestId { get; set; }
        internal int AcceptCount { get; set; }
        internal int WakeAttempts { get; set; }
        internal bool WakeInFlight { get; set; }
        internal long NextWakeAtMs { get; set; }
        internal long? LastWakeRequestAtMs { get; set; }
        internal long? LastObservedAtMs { get; set; }
        internal bool? LastWakeAccepted { get; set; }
        internal string? LastWakeResult { get; set; }
    }
}
