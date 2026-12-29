using System;
using System.Text.Json;

namespace MultiQuest_Management;

public enum AgentPowerObservation
{
    Unknown,
    Awake,
    IdleEstimate,
    Stale
}

public static class AgentHealthObservationPolicy
{
    private static readonly TimeSpan PowerFreshness =
        TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MinimumBatteryTrendDuration =
        TimeSpan.FromMinutes(10);
    private static readonly TimeSpan BatteryStatusFreshness =
        TimeSpan.FromSeconds(30);
    private const int MinimumBatterySamples = 10;
    private static readonly TimeSpan BatteryWarningHorizon =
        TimeSpan.FromMinutes(100);

    public static bool HasRecentIdleEvidence(
        QuestAgentInfo? sample,
        string deviceId,
        TimeSpan elapsedSincePoll,
        bool historical)
    {
        if (
            sample == null ||
            !AgentIdentity.IsValidDeviceId(
                deviceId) ||
            !string.Equals(
                deviceId,
                sample.DeviceId,
                StringComparison.OrdinalIgnoreCase) ||
            elapsedSincePoll <
                TimeSpan.Zero ||
            sample.PowerSampleValid != true ||
            sample.PowerSampleAgeMs is not
                long sampleAge ||
            sampleAge < 0 ||
            sampleAge >
                PowerFreshness
                    .TotalMilliseconds ||
            !sample.ReportedFields.Contains(
                "powerSampleValid",
                StringComparer.OrdinalIgnoreCase) ||
            !sample.ReportedFields.Contains(
                "powerSampleAgeMs",
                StringComparer.OrdinalIgnoreCase) ||
            !sample.ReportedFields.Contains(
                "interactive",
                StringComparer.OrdinalIgnoreCase) ||
            !sample.ReportedFields.Contains(
                "deviceIdle",
                StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        TimeSpan evidenceLimit =
            historical
                ? TimeSpan.FromSeconds(60)
                : PowerFreshness;
        return
            elapsedSincePoll
                .TotalMilliseconds +
                sampleAge <=
                evidenceLimit
                    .TotalMilliseconds &&
            EvaluatePower(sample) ==
                AgentPowerObservation
                    .IdleEstimate;
    }

    public static AgentPowerObservation EvaluatePower(
        QuestAgentInfo? status)
    {
        if (status == null)
            return AgentPowerObservation.Unknown;

        bool hasValidity =
            status.ReportedFields.Contains(
                "powerSampleValid",
                StringComparer.OrdinalIgnoreCase);
        if (!hasValidity)
        {
            return EvaluateLegacyPower(status);
        }

        if (status.PowerSampleValid != true)
            return AgentPowerObservation.Unknown;

        if (status.PowerSampleAgeMs is null or < 0 ||
            status.PowerSampleAgeMs.Value >
                PowerFreshness.TotalMilliseconds)
        {
            return AgentPowerObservation.Stale;
        }

        return status.Interactive &&
            !status.DeviceIdle
                ? AgentPowerObservation.Awake
                : AgentPowerObservation.IdleEstimate;
    }

    public static bool TryGetBatteryWarning(
        QuestAgentInfo? status,
        out string message)
    {
        DateTimeOffset now =
            DateTimeOffset.UtcNow;
        return TryGetBatteryWarning(
            status,
            statusSuccessful: true,
            statusReceivedAtUtc: now,
            now,
            out message);
    }

    public static bool TryGetBatteryWarning(
        QuestAgentInfo? status,
        bool statusSuccessful,
        DateTimeOffset? statusReceivedAtUtc,
        DateTimeOffset nowUtc,
        out string message)
    {
        message = string.Empty;
        TimeSpan statusAge =
            statusReceivedAtUtc.HasValue
                ? nowUtc - statusReceivedAtUtc.Value
                : TimeSpan.Zero;
        if (!statusSuccessful ||
            !statusReceivedAtUtc.HasValue ||
            statusReceivedAtUtc.Value > nowUtc ||
            statusAge >
                BatteryStatusFreshness ||
            status?.BatterySampleValid != true ||
            status.BatterySampleAgeMs is null or < 0 ||
            statusAge.TotalMilliseconds +
                status.BatterySampleAgeMs.Value >
                BatteryStatusFreshness.TotalMilliseconds ||
            status.Battery is <0 or >100 || !status.ReportedFields.Contains("battery",StringComparer.OrdinalIgnoreCase))
            return false;
        if(status.Battery<20 && status.ExternalPower!=true){
            message=(status.Battery<10?"충전 필요":"배터리 부족")+$" · 잔량 {status.Battery}%";
            return true;
        }
        if(status.BatteryTrend is not { ValueKind: JsonValueKind.Object }
                trend)
        {
            return false;
        }

        if (!TryGetString(trend, "state", out string? state) ||
            !string.Equals(
                state,
                "UNCHARGING",
                StringComparison.OrdinalIgnoreCase) ||
            !TryGetInt32(
                trend,
                "sampleCount",
                out int sampleCount) ||
            sampleCount < MinimumBatterySamples ||
            !TryGetInt64(
                trend,
                "durationMs",
                out long durationMs) ||
            durationMs <
                MinimumBatteryTrendDuration.TotalMilliseconds ||
            !TryGetInt64(
                trend,
                "estimatedTimeToBoundaryMs",
                out long remainingMs) ||
            remainingMs < 0 ||
            remainingMs >
                BatteryWarningHorizon.TotalMilliseconds)
        {
            return false;
        }

        int remainingMinutes =
            Math.Max(
                1,
                (int)Math.Ceiling(
                    TimeSpan
                        .FromMilliseconds(remainingMs)
                        .TotalMinutes));
        message =
            $"배터리 소모 빠름 · 잔량 {status.Battery}% · 예상 약 {remainingMinutes}분";
        return true;
    }

    public static bool IsBatterySampleUsable(
        QuestAgentInfo? status)
    {
        if (status == null ||
            status.Battery < 0)
        {
            return false;
        }

        return !status.ReportedFields.Contains(
                   "batterySampleValid",
                   StringComparer.OrdinalIgnoreCase) ||
            status.BatterySampleValid == true;
    }

    private static AgentPowerObservation EvaluateLegacyPower(
        QuestAgentInfo status)
    {
        bool hasInteractive =
            status.ReportedFields.Contains(
                "interactive",
                StringComparer.OrdinalIgnoreCase);
        bool hasDeviceIdle =
            status.ReportedFields.Contains(
                "deviceIdle",
                StringComparer.OrdinalIgnoreCase);
        if (!hasInteractive && !hasDeviceIdle)
            return AgentPowerObservation.Unknown;

        return hasInteractive && !status.Interactive ||
               hasDeviceIdle && status.DeviceIdle
            ? AgentPowerObservation.IdleEstimate
            : AgentPowerObservation.Awake;
    }

    private static bool TryGetString(
        JsonElement element,
        string property,
        out string? value)
    {
        value = null;
        if (!element.TryGetProperty(
                property,
                out JsonElement propertyElement) ||
            propertyElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = propertyElement.GetString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryGetInt32(
        JsonElement element,
        string property,
        out int value)
    {
        value = 0;
        return element.TryGetProperty(
                   property,
                   out JsonElement propertyElement) &&
            propertyElement.TryGetInt32(out value);
    }

    private static bool TryGetInt64(
        JsonElement element,
        string property,
        out long value)
    {
        value = 0;
        return element.TryGetProperty(
                   property,
                   out JsonElement propertyElement) &&
            propertyElement.TryGetInt64(out value);
    }
}
