using System;

namespace MultiQuest_Management;

public static class MirroringReadinessPolicy
{
    public static bool IsInteractiveReady(
        QuestAgentInfo? status,
        bool legacyWakeCompleted)
    {
        if (status == null)
            return false;
        if (status.ApiVersion < 7)
            return legacyWakeCompleted;
        bool interactive =
            !status.ReportedFields.Contains(
                "interactive",
                StringComparer.OrdinalIgnoreCase) ||
            status.Interactive;
        bool idle =
            status.ReportedFields.Contains(
                "deviceIdle",
                StringComparer.OrdinalIgnoreCase) &&
            status.DeviceIdle;
        return interactive && !idle;
    }

    public static bool IsCaptureHealthy(QuestAgentInfo? status)
    {
        if (!string.Equals(
                status?.StreamState,
                "RUNNING",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (status!.ApiVersion < 7)
            return true;
        bool serviceHealthy =
            !status.ReportedFields.Contains(
                "captureServiceAlive",
                StringComparer.OrdinalIgnoreCase) ||
            status.CaptureServiceAlive;
        bool cleanupIdle =
            status.ReportedFields.Contains(
                "captureCleanupInProgress",
                StringComparer.OrdinalIgnoreCase) &&
            status.CaptureCleanupInProgress;
        bool hasFrames =
            !status.ReportedFields.Contains(
                "encodedFrameCount",
                StringComparer.OrdinalIgnoreCase) ||
            status.EncodedFrameCount > 0;
        bool frameFresh =
            !status.ReportedFields.Contains(
                "frameAgeMs",
                StringComparer.OrdinalIgnoreCase) ||
            status.FrameAgeMs is >= 0 and <= 8_000;
        return serviceHealthy &&
            !cleanupIdle &&
            hasFrames &&
            frameFresh;
    }

    public static bool IsNewCaptureReady(
        QuestAgentInfo? status,
        QuestAgentInfo? baseline,
        long? operationGeneration)
    {
        if (!IsCaptureHealthy(status))
            return false;
        if (status!.ApiVersion < 7)
            return true;
        if (operationGeneration.HasValue &&
            (!status.StreamGeneration.HasValue ||
             status.StreamGeneration.Value != operationGeneration.Value))
        {
            return false;
        }
        if (baseline?.StreamGeneration.HasValue == true &&
            status.StreamGeneration.HasValue)
        {
            return status.StreamGeneration.Value >
                baseline.StreamGeneration.Value;
        }
        if (baseline?.LastFrameAtMs.HasValue == true &&
            status.LastFrameAtMs.HasValue)
        {
            return status.LastFrameAtMs.Value >
                baseline.LastFrameAtMs.Value;
        }
        return false;
    }
}
