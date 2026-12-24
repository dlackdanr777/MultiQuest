using MultiQuest_Management;

namespace MultiQuest.EmulatorTools;

internal static class CaptureProbe
{
    internal static bool IsSession(Uri status, string? operationUrl, long generation, int port, bool forwarded) =>
        generation > 0 && status.Scheme == "rtsp" && status.AbsolutePath == $"/live/{generation}" &&
        Uri.TryCreate(operationUrl, UriKind.Absolute, out var original) && original.Scheme == "rtsp" &&
        original.PathAndQuery == status.PathAndQuery &&
        (forwarded ? status.IsLoopback && status.Port == port : original == status);

    internal static bool IsFrameAdvance(string deviceId, long generation, QuestAgentInfo first, QuestAgentInfo? next) =>
        AgentIdentity.IsValidDeviceId(deviceId) && generation > 0 && next != null &&
        string.Equals(first.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(next.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
        first.StreamGeneration == generation && next.StreamGeneration == generation &&
        !string.IsNullOrWhiteSpace(first.RtspUrl) && first.RtspUrl == next.RtspUrl &&
        MirroringReadinessPolicy.IsCaptureHealthy(first) && MirroringReadinessPolicy.IsCaptureHealthy(next) &&
        first.EncodedFrameCount > 0 && next.EncodedFrameCount > first.EncodedFrameCount;

    internal static bool IsVideo(ReadOnlySpan<byte> packet)
    {
        // Agent sends PT 96, single NAL or FU-A, without extensions or padding.
        if (packet.Length < 14 || packet[0] != 0x80 || (packet[1] & 127) != 96 ||
            (packet[12] & 0x80) != 0)
            return false;
        int type = packet[12] & 31;
        return type is 1 or 5 ||
            (type == 28 && packet.Length > 14 && (packet[13] & 0xe0) == 0x80 &&
             (packet[13] & 31) is 1 or 5);
    }
}
