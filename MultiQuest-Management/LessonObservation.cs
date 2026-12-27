using System.Text.Json;

namespace MultiQuest_Management;

internal static class LessonObservation
{
    private static string Display(string? text) =>
        text is { Length: >0 and <=64 } && !text.Any(char.IsControl) ? text.Trim() : "";

    internal static LessonPoint? Read(QuestAgentInfo s, long now)
    {
        if (!s.DeviceIdAvailable || !AgentIdentity.IsValidDeviceId(s.DeviceId) ||
            s.LastApp is not { ValueKind: JsonValueKind.Object } app ||
            !app.TryGetProperty("appOpen",out var open) || open.ValueKind != JsonValueKind.True ||
            !app.TryGetProperty("packageName",out var name) || name.ValueKind != JsonValueKind.String ||
            s.LessonActiveSinceMs is not { ValueKind: JsonValueKind.Number } since ||
            !since.TryGetInt64(out long start) || start < 0 ||
            s.AutoCapturePause is not { ValueKind: JsonValueKind.Object } pause ||
            !pause.TryGetProperty("paused",out var paused) || paused.ValueKind != JsonValueKind.False ||
            !s.ReportedFields.Contains("battery") || !s.ReportedFields.Contains("deviceIdle") ||
            !s.ReportedFields.Contains("isCharging") || s.IsCharging ||
            s.ChargingStatus != "Discharging" || !s.Interactive || s.DeviceIdle ||
            s.PowerSampleValid != true || s.PowerSampleAgeMs is not (>=0 and <=30000) ||
            s.BatterySampleValid != true || s.BatterySampleAgeMs is not (>=0 and <=30000) ||
            s.BatterySampleAtElapsedMs is not long tick || tick < start || tick > s.DeviceUptimeMs ||
            s.DeviceUptimeMs - tick > 30000 || s.Battery is <0 or >100 ||
            s.StreamState != "RUNNING" || s.StreamGeneration is not >=0 ||
            s.EncodedFrameCount is not >0 || s.RtspClientCount is not >0 ||
            s.FrameAgeMs is not (>=0 and <=3000)) return null;
        // Legacy T/VW lacks the final dimensions. Never combine settings across generations.
        int width=s.StreamWidth, height=s.StreamHeight, fps=s.StreamFps, bitrate=s.StreamBitrate;
        if (s.EncoderCadence is { ClassroomMode: "unknown" }) return null;
        if (s.EncoderCadence is { Classroom: true } c)
        {
            if (c.Generation != s.StreamGeneration.Value ||
                !((c.Width is >= 480 and <= 960 && c.Width.Value % 2 == 0 &&
                   c.Height is >= 270 and <= 540 && c.Height.Value % 2 == 0) ||
                  (c.Width == 1280 && c.Height == 720 && c.TargetFps == 12 && c.Bitrate == 2_500_000)) ||
                c.TargetFps is not (>= 5 and <= 15) ||
                c.Bitrate is not (>= 300000 and <= 2500000)) return null;
            width = c.Width.Value;
            height = c.Height.Value;
            fps = c.TargetFps.Value;
            bitrate = c.Bitrate.Value;
        }
        string id = s.DeviceId.Trim().ToUpperInvariant();
        string label = !s.DeviceNameExplicitlyCleared && s.DeviceNameSource == "custom"
            ? Display(s.DeviceName) : "";
        string serial = AgentIdentity.IsTrustedSerial(s.Serial) ? Display(s.Serial) : "";
        return new(id,name.GetString()!,start,s.StreamGeneration.Value,s.DeviceUptimeMs,tick,
            s.Battery,s.EncodedFrameCount.Value,now,label,
            string.Equals(id,serial,StringComparison.OrdinalIgnoreCase) ? "" : serial,
            width,height,fps,bitrate);
    }

}
