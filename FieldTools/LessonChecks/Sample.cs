using System.Text.Json;
namespace MultiQuest_Management;

// Only the properties read by the observation adapter. Production binds the WPF DTO.
internal sealed record QuestAgentInfo
{
    public string DeviceId="123456789ABCDEF0", DeviceName="01",DeviceNameSource="custom",Serial="DEMO01";
    public bool DeviceIdAvailable=true,DeviceNameExplicitlyCleared=false;
    public LiveEncoderSample? EncoderCadence;
    public JsonElement? LastApp=JsonSerializer.SerializeToElement(new {appOpen=true,packageName="com.StoryWing.Solar_System"});
    public JsonElement? LessonActiveSinceMs=JsonSerializer.SerializeToElement(1L);
    public JsonElement? AutoCapturePause=JsonSerializer.SerializeToElement(new {paused=false});
    public HashSet<string> ReportedFields = ["isCharging","battery","deviceIdle"];
    public bool IsCharging=false,Interactive=true,DeviceIdle=false;
    public string ChargingStatus="Discharging",StreamState="RUNNING";
    public bool? BatterySampleValid=true, PowerSampleValid=true;
    public long? PowerSampleAgeMs=0,BatterySampleAgeMs=100,BatterySampleAtElapsedMs=5000,StreamGeneration=1,
        EncodedFrameCount=1,FrameAgeMs=10;
    public long DeviceUptimeMs=5100;
    public int? RtspClientCount=1;
    public int Battery=90,StreamWidth=960,StreamHeight=540,StreamFps=10,StreamBitrate=700000;
}

public sealed class LiveEncoderSample
{
    public long? Generation;
    public int? Width, Height, TargetFps, Bitrate;
    public double? OutputFps;
    public long? SyncFrames, OutputBuffers;
    public bool Classroom;
    public string ClassroomMode = "absent";
}
