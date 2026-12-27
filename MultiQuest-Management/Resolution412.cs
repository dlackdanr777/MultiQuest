using System;
using System.Text.Json;

namespace MultiQuest_Management;

internal sealed class Resolution412
{
    internal const int Base=960;
    private int candidate, votes, bad, clean;
    private long last;
    internal static bool Read(JsonElement? value, out int width)
    {
        width=0;
        return value is JsonElement j && j.ValueKind==JsonValueKind.Object &&
            j.TryGetProperty("resize412",out var cap) && cap.ValueKind==JsonValueKind.True &&
            j.TryGetProperty("width412",out var w) && w.ValueKind==JsonValueKind.Number &&
            w.TryGetInt32(out width) && width is 800 or 960 or 1280;
    }

    // Only displayable video pixels count. Ignore letterbox and monitor scaling.
    internal int Next(long now,int current,int count,bool viewer,double widthPx,double heightPx,
        double cpu,bool valid,bool pressure)
    {
        if (last==0 || now-last is <2000 or >8500) { votes=bad=clean=0; }
        last=now;
        double usable=Math.Min(widthPx,heightPx*16/9);
        if (!valid || !double.IsFinite(usable) || usable<1 || !(cpu>=0 && cpu<=100) ||
            count is <1 or >32) { votes=bad=clean=0; return 0; }
        bool congested=pressure || cpu>=78;
        bad=congested ? Math.Min(bad+1,3) : 0;
        clean=congested ? 0 : Math.Min(clean+1,6);
        if (congested) {
            votes=0;
            if (current==1280) return Base;
            return bad>=2 ? 800 : current;
        }
        if (clean<3) return current;
        bool large=usable>=(current==1280 ? 960 : 1120);
        bool room=viewer ? count<=8 && cpu<(current==1280?65:55)
                         : count<=2 && cpu<(current==1280?60:50);
        bool small=!viewer && (count>=17 || (count>=9 && usable<(current==800?560:460))
            || (count>=5 && usable<(current==800?400:320)));
        int proposal=large && room ? 1280 : small ? 800 : Base;
        if (proposal!=candidate) { candidate=proposal; votes=0; }
        votes=Math.Min(3,votes+1);
        return votes>=2 ? proposal : current;
    }
}
