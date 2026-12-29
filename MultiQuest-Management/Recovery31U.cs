using System;
using System.IO;
using System.Text.Json;

namespace MultiQuest_Management;

internal static class StartupPolicy31U
{
    internal static bool WaitForPoll(string source,int failures,double ageMs) =>
        source is ("ConnectionTimeout" or "ResponseBodyTimeout" or "ConnectionInterrupted") &&
        failures is 1 or 2 && ageMs is >=0 and <7000;

    internal static bool FreshTelemetry(bool identified,bool connected,int failures,double? ageMs) =>
        identified && connected && failures==0 && ageMs is >=0 and <=9000;

    internal static long? TrendValue(JsonElement? value,string key) =>
        value is JsonElement trend && trend.ValueKind==JsonValueKind.Object &&
        trend.TryGetProperty(key,out var n) && n.ValueKind==JsonValueKind.Number &&
        n.TryGetInt64(out long result) && result>=0 ? result : null;

    internal static int PollOffsetMs(int index) => Math.Clamp(index,0,Hf31T.MaxDevices-1)*10;

    internal static bool PredatesLaunch(JsonElement pause, long uptime)
    {
        if (uptime < 0 || pause.ValueKind != JsonValueKind.Object) return false;
        // Legacy Agent and pre-upgrade records have no stop timestamp.
        if (!pause.TryGetProperty("pauseAgeMs31U", out var age)) return uptime <= 90000;
        return age.ValueKind == JsonValueKind.Number && age.TryGetInt64(out long ms) && ms > uptime;
    }
}

// Secondary, best-effort live copy. The external watcher owns a separate folder.
// Only complete lines are published. Never replace the primary recorder ZIP.
internal sealed class LiveBackup31U
{
    private readonly string source, dest;
    private readonly byte[] buffer = new byte[65536];
    private long changed = -10000;
    internal LiveBackup31U(string folder, string downloads)
    {
        source = folder;
        dest = Path.Combine(downloads,"MultiQuest-LIVE-"+Path.GetFileName(folder)+"-local");
    }

    internal bool Sync(long elapsed)
    {
        Directory.CreateDirectory(dest);
        bool current = true;
        foreach (var name in new[] { "samples.jsonl", "pc.jsonl" })
        {
            using var input = new FileStream(Path.Combine(source,name), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var output = new FileStream(Path.Combine(dest,name), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.Read);
            long limit = input.Length;
            if (output.Length > limit) throw new IOException("Source shortened");
            if (output.Length > 0)
            {
                output.Position=output.Length-1;
                if (output.ReadByte()!=10) throw new IOException("Incomplete backup");
            }
            input.Position=output.Length;
            long begin=input.Position, complete=begin;
            try
            {
                for (int i=0; i<64 && input.Position<limit; i++)
                {
                    int n=input.Read(buffer,0,(int)Math.Min(buffer.Length,limit-input.Position));
                    if(n==0)break;
                    output.Write(buffer,0,n);
                    int last=Array.LastIndexOf(buffer,(byte)10,n-1,n);
                    if(last>=0)complete=input.Position-n+last+1;
                }
                output.SetLength(complete);
                output.Flush();
            }
            catch { output.SetLength(begin); throw; }
            if(name=="samples.jsonl" && complete>begin) changed=elapsed;
            current &= complete>0 && input.Position==limit && complete==limit;
        }
        return current && elapsed-changed is >=0 and <8000;
    }
}
