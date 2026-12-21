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
        return status.Interactive && !status.DeviceIdle;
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
        return status.CaptureServiceAlive &&
            !status.CaptureCleanupInProgress &&
            status.EncodedFrameCount > 0 &&
            status.FrameAgeMs is >= 0 and <= 8_000;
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
