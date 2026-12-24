using System;
using System.Collections.Generic;

namespace MultiQuest_Management;

public enum RtspMirroringControlPhase
{
    Normal,
    Limited,
    RecoveryProbe
}

public enum RtspMirroringControlAction
{
    None,
    SuspendReceive,
    StartProbe,
    ResumeNormal,
    KeepLimited,
    Cancel
}

public readonly record struct RtspMirroringControlInput(
    string DeviceKey,
    RtspQualityObservationState ObservationState,
    bool ObservationValid,
    bool AgentRunning,
    bool ManualStop,
    bool IdentityReady,
    bool VideoOutputReady,
    bool PcWidePressure,
    DateTimeOffset NowUtc,
    bool StatusCurrent = true);

public readonly record struct RtspMirroringControlState(
    RtspMirroringControlPhase Phase,
    DateTimeOffset PhaseStartedAtUtc,
    int LimitedCount,
    string Reason)
{
    public static RtspMirroringControlState Normal =>
        new(
            RtspMirroringControlPhase.Normal,
            default,
            0,
            "Normal");
}

public readonly record struct RtspMirroringControlDecision(
    RtspMirroringControlAction Action,
    RtspMirroringControlState State,
    string Reason,
    TimeSpan? NextProbeAfter = null);

public static class RtspMirroringControlPolicy
{
    private static readonly TimeSpan InitialLimitDuration =
        TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ProbeTimeout =
        TimeSpan.FromSeconds(20);
    private static readonly TimeSpan[] ReprobeBackoff =
    [
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(120),
        TimeSpan.FromSeconds(300)
    ];

    public static RtspMirroringControlDecision Evaluate(
        RtspMirroringControlState current,
        RtspMirroringControlInput input)
    {
        if (string.IsNullOrWhiteSpace(input.DeviceKey))
        {
            return new(
                RtspMirroringControlAction.Cancel,
                RtspMirroringControlState.Normal,
                "DeviceKeyUnavailable");
        }

        if (input.ManualStop ||
            !input.IdentityReady ||
            !input.AgentRunning)
        {
            return new(
                current.Phase ==
                    RtspMirroringControlPhase.Normal
                    ? RtspMirroringControlAction.None
                    : RtspMirroringControlAction.Cancel,
                RtspMirroringControlState.Normal,
                input.ManualStop
                    ? "ManualStop"
                    : !input.IdentityReady
                        ? "IdentityNotReady"
                        : "AgentNotRunning");
        }

        if (!input.StatusCurrent)
        {
            return current.Phase switch
            {
                RtspMirroringControlPhase.RecoveryProbe =>
                        new(
                            RtspMirroringControlAction.SuspendReceive,
                            new RtspMirroringControlState(
                                RtspMirroringControlPhase.Limited,
                                input.NowUtc,
                                current.LimitedCount,
                                "StatusEvidenceStale"),
                            "StatusEvidenceStale",
                            LimitedDuration(current.LimitedCount)),
                RtspMirroringControlPhase.Limited =>
                        new(
                            RtspMirroringControlAction.KeepLimited,
                            current,
                            "StatusEvidenceStale"),
                _ =>
                        new(
                            RtspMirroringControlAction.None,
                            current,
                            "StatusEvidenceStale")
            };
        }

        return current.Phase switch
        {
            RtspMirroringControlPhase.Limited =>
                EvaluateLimited(
                    current,
                    input),
            RtspMirroringControlPhase.RecoveryProbe =>
                EvaluateRecoveryProbe(
                    current,
                    input),
            _ =>
                EvaluateNormal(
                    current,
                    input)
        };
    }

    public static bool IsReceivingSuppressed(
        RtspMirroringControlState state)
    {
        return state.Phase ==
            RtspMirroringControlPhase.Limited;
    }

    private static RtspMirroringControlDecision EvaluateNormal(
        RtspMirroringControlState current,
        RtspMirroringControlInput input)
    {
        if (!input.ObservationValid ||
            input.ObservationState !=
                RtspQualityObservationState.DEGRADED ||
            input.PcWidePressure)
        {
            return new(
                RtspMirroringControlAction.None,
                current,
                input.PcWidePressure
                    ? "PcWidePressure"
                    : "ObservationInsufficient");
        }

        return new(
            RtspMirroringControlAction.SuspendReceive,
            new RtspMirroringControlState(
                RtspMirroringControlPhase.Limited,
                input.NowUtc,
                1,
                "SustainedQualityDegradation"),
            "SustainedQualityDegradation",
            InitialLimitDuration);
    }

    private static RtspMirroringControlDecision EvaluateLimited(
        RtspMirroringControlState current,
        RtspMirroringControlInput input)
    {
        TimeSpan delay =
            LimitedDuration(current.LimitedCount);
        DateTimeOffset nextProbeAt =
            current.PhaseStartedAtUtc + delay;
        if (input.NowUtc < nextProbeAt)
        {
            return new(
                RtspMirroringControlAction.KeepLimited,
                current,
                "LimitMinimumDuration",
                nextProbeAt - input.NowUtc);
        }

        return new(
            RtspMirroringControlAction.StartProbe,
            new RtspMirroringControlState(
                RtspMirroringControlPhase.RecoveryProbe,
                input.NowUtc,
                current.LimitedCount,
                "RecoveryProbe"),
            "RecoveryProbeDue",
            ProbeTimeout);
    }

    private static RtspMirroringControlDecision EvaluateRecoveryProbe(
        RtspMirroringControlState current,
        RtspMirroringControlInput input)
    {
        if (input.VideoOutputReady)
        {
            return new(
                RtspMirroringControlAction.ResumeNormal,
                RtspMirroringControlState.Normal,
                "VideoOutputConfirmed");
        }

        if (
            input.NowUtc - current.PhaseStartedAtUtc <
            ProbeTimeout)
        {
            return new(
                RtspMirroringControlAction.None,
                current,
                "RecoveryProbeWaiting");
        }

        int limitedCount =
            Math.Min(
                int.MaxValue - 1,
                current.LimitedCount + 1);
        return new(
            RtspMirroringControlAction.SuspendReceive,
            new RtspMirroringControlState(
                RtspMirroringControlPhase.Limited,
                input.NowUtc,
                limitedCount,
                "RecoveryProbeFailed"),
            "RecoveryProbeFailed",
            LimitedDuration(limitedCount));
    }

    private static TimeSpan LimitedDuration(int limitedCount)
    {
        if (limitedCount <= 1)
        {
            return InitialLimitDuration;
        }

        int index =
            Math.Min(
                limitedCount - 2,
                ReprobeBackoff.Length - 1);
        return ReprobeBackoff[index];
    }
}

public sealed class RtspMirroringControlTracker
{
    private readonly bool _continuousReceive;

    public RtspMirroringControlTracker() { }

    private RtspMirroringControlTracker(bool continuousReceive)
    {
        _continuousReceive = continuousReceive;
    }

    internal static RtspMirroringControlTracker CreateContinuous() =>
        new(continuousReceive: true);

    private readonly Dictionary<string, RtspMirroringControlState>
        _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public RtspMirroringControlDecision Evaluate(
        RtspMirroringControlInput input)
    {
        lock (_lock)
        {
            if (!_states.TryGetValue(
                    input.DeviceKey,
                    out RtspMirroringControlState current))
            {
                current = RtspMirroringControlState.Normal;
            }

            RtspMirroringControlDecision decision =
                RtspMirroringControlPolicy.Evaluate(
                    current,
                    input);
            // 품질은 관측하되 수신을 자동 중지하거나 복구를 제한하지 않는다.
            // 명시적 중지, 식별 충돌, 캡처 종료 처리는 기존 경로를 유지한다.
            if (_continuousReceive &&
                decision.Action == RtspMirroringControlAction.SuspendReceive)
            {
                decision = new RtspMirroringControlDecision(
                    RtspMirroringControlAction.None,
                    RtspMirroringControlState.Normal,
                    "ContinuousReceive");
            }

            if (decision.State.Phase ==
                RtspMirroringControlPhase.Normal)
            {
                _states.Remove(input.DeviceKey);
            }
            else
            {
                _states[input.DeviceKey] =
                    decision.State;
            }
            return decision;
        }
    }

    public bool IsReceivingSuppressed(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return false;
        }

        lock (_lock)
        {
            return _states.TryGetValue(
                    deviceKey,
                    out RtspMirroringControlState state) &&
                RtspMirroringControlPolicy
                    .IsReceivingSuppressed(state);
        }
    }

    public bool IsControlActive(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return false;
        }

        lock (_lock)
        {
            return _states.TryGetValue(
                    deviceKey,
                    out RtspMirroringControlState state) &&
                state.Phase !=
                    RtspMirroringControlPhase.Normal;
        }
    }

    public bool TryGetState(
        string deviceKey,
        out RtspMirroringControlState state)
    {
        lock (_lock)
        {
            return _states.TryGetValue(
                deviceKey,
                out state);
        }
    }

    public bool DeferRecoveryProbe(
        string deviceKey,
        DateTimeOffset nowUtc,
        string reason,
        bool probeFailed = false)
    {
        if (string.IsNullOrWhiteSpace(deviceKey) ||
            nowUtc == default)
        {
            return false;
        }

        lock (_lock)
        {
            if (!_states.TryGetValue(
                    deviceKey,
                    out RtspMirroringControlState current) ||
                current.Phase !=
                    RtspMirroringControlPhase.RecoveryProbe)
            {
                return false;
            }

            _states[deviceKey] =
                new RtspMirroringControlState(
                    RtspMirroringControlPhase.Limited,
                    nowUtc,
                    probeFailed
                        ? Math.Min(
                            int.MaxValue - 1,
                            current.LimitedCount + 1)
                        : current.LimitedCount,
                    string.IsNullOrWhiteSpace(reason)
                        ? "RecoveryProbeDeferred"
                        : reason);
            return true;
        }
    }

    public bool TryStartReachabilityRecoveryProbe(
        string deviceKey,
        DateTimeOffset nowUtc,
        string reason)
    {
        if (string.IsNullOrWhiteSpace(deviceKey) ||
            nowUtc == default)
        {
            return false;
        }

        lock (_lock)
        {
            if (!_states.TryGetValue(
                    deviceKey,
                    out RtspMirroringControlState current) ||
                current.Phase !=
                    RtspMirroringControlPhase.Limited)
            {
                return false;
            }

            _states[deviceKey] =
                new RtspMirroringControlState(
                    RtspMirroringControlPhase.RecoveryProbe,
                    nowUtc,
                    current.LimitedCount,
                    string.IsNullOrWhiteSpace(reason)
                        ? "EndpointBecameReachable"
                        : reason);
            return true;
        }
    }

    public void Cancel(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return;
        }

        lock (_lock)
        {
            _states.Remove(deviceKey);
        }
    }
}
