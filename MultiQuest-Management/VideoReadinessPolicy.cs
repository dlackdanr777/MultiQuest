namespace MultiQuest_Management;

public readonly record struct VideoReadinessInput(
    bool IsPlaying,
    bool IsFrozen,
    int VoutCount,
    long DecodedVideoBlocks,
    long DisplayedPictures,
    long DemuxReadBytes,
    int TimeChangedCount,
    bool SnapshotSupported,
    int OutputSnapshotCount,
    int CurrentSessionGeneration,
    int EvidenceSessionGeneration);

public readonly record struct RtspVideoReadiness(
    bool IsReady,
    string Evidence,
    int SessionGeneration,
    long DecodedVideoBlocks,
    long DisplayedPictures,
    long DemuxReadBytes,
    int TimeChangedCount,
    int OutputSnapshotCount);

public static class VideoReadinessPolicy
{
    public static RtspVideoReadiness Evaluate(
        VideoReadinessInput input)
    {
        if (input.CurrentSessionGeneration !=
            input.EvidenceSessionGeneration)
        {
            return Create(
                input,
                false,
                "StaleSessionEvidence");
        }

        bool nativeFrames =
            input.IsPlaying &&
            !input.IsFrozen &&
            input.DecodedVideoBlocks > 0 &&
            input.DisplayedPictures > 0;
        bool decodedVideoOutput =
            input.IsPlaying &&
            !input.IsFrozen &&
            input.VoutCount > 0 &&
            input.DecodedVideoBlocks > 0;
        bool playbackProgress =
            input.IsPlaying &&
            !input.IsFrozen &&
            input.VoutCount > 0 &&
            input.TimeChangedCount >= 1;
        bool verifiedSamples =
            input.IsPlaying &&
            !input.IsFrozen &&
            input.VoutCount > 0 &&
            input.SnapshotSupported &&
            input.OutputSnapshotCount >= 1;

        if (nativeFrames)
        {
            return Create(
                input,
                true,
                "NativeDecodedAndDisplayed");
        }
        if (decodedVideoOutput)
        {
            return Create(
                input,
                true,
                "DecodedWithVideoOutput");
        }
        if (playbackProgress)
        {
            return Create(
                input,
                true,
                "DemuxVoutAndPlaybackProgress");
        }
        if (verifiedSamples)
        {
            return Create(
                input,
                true,
                "VerifiedOutputSamples");
        }
        if (input.DemuxReadBytes > 0)
        {
            return Create(
                input,
                false,
                "TransportOnly");
        }
        return Create(
            input,
            false,
            "WaitingForEvidence");
    }

    private static RtspVideoReadiness Create(
        VideoReadinessInput input,
        bool ready,
        string evidence) =>
        new(
            ready,
            evidence,
            input.CurrentSessionGeneration,
            input.DecodedVideoBlocks,
            input.DisplayedPictures,
            input.DemuxReadBytes,
            input.TimeChangedCount,
            input.OutputSnapshotCount);
}
