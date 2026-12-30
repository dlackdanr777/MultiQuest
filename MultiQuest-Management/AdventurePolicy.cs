using System;
using System.Text.Json;

namespace MultiQuest_Management;

internal static class AdventurePolicy
{
    internal static (int Columns,double Height) Layout(int count,double width,double height,int icon)
    {
        int columns=Math.Min(Math.Max(count,1),Math.Clamp((int)(width/(135+icon*.60)),1,5));
        int rows=Math.Max(1,(count+columns-1)/columns);
        double cell=Math.Clamp(Math.Floor(height/rows),148+icon*.4,Math.Max(190,width/columns+54));
        return (columns,rows*cell);
    }

    internal static int? Minutes(bool trusted,int level,JsonElement? trend)
    {
        if(!trusted || level is <1 or >100 || trend is not {ValueKind:JsonValueKind.Object} obj ||
           !obj.TryGetProperty("state",out var state) || state.ValueKind!=JsonValueKind.String ||
           state.GetString()!="UNCHARGING")return null;
        long Read(string key)=>obj.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number &&
            v.TryGetInt64(out long n)?n:-1;
        long ms=Read("estimatedTimeToBoundaryMs");
        if(Read("sampleCount")<10 || Read("durationMs")<600000 || ms is <=0 or >86400000)return null;
        return (int)Math.Ceiling(ms/60000d);
    }
}
