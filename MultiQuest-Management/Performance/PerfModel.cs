using System.Globalization;
using System.Text.RegularExpressions;
using ReuseKit;
namespace MultiQuest_Management;

internal record FrameStats(double? hz=null,double? fps=null,double? cpuMs=null,double? gpuMs=null,
    double? mainMs=null,double? renderMs=null,double? gcBytes=null,double? batches=null,
    double? draws=null,double? gpuPct=null,double? scale=null,int? width=null,int? height=null,
    int? slow=null,int? frames=null,int? scene=null,string? marker=null,long stamp=0);
internal record ProbeStats(double? Cpu=null,double? Pss=null,FrameStats? Xr=null,string? Error=null);
internal record Reading(long Ms,DateTimeOffset Utc,string App,string? Version,int? Battery,double? Temp,
    bool? Discharge,string Power,int? Thermal,bool Mirror,bool Active,ProbeStats? Probe,string? Gap,
    long? AppStart,long? Generation,string Stream);
internal record Trial(string Id,DateTimeOffset Start,int Minutes,string Build,string Route,string Brightness,
    string Render,long? ApkBytes,bool Adb,int Interval)
{
    public Dictionary<string,List<Reading>> Tracks {get;init;}=new();
    public string State {get;set;}="진행";
    public long? EndMs {get;set;}
    public long StartMs {get;init;}
    public Trial Copy()=>this with {Tracks=Tracks.ToDictionary(t=>t.Key,t=>t.Value.ToList())};
}
internal record RateInfo(double? Rate,double? Preview,double? Remaining,double? Full,string[] Reasons,double Seconds);
internal sealed record SegmentAssessment(RateInfo Info,bool Valid,string[] Reasons);
internal static class PerfMath
{
    internal static string Sort(string s)=>string.IsNullOrWhiteSpace(s)?"\uffff":
        Regex.Replace(s.ToUpperInvariant(),"[0-9]+",m=>m.Value.TrimStart('0').PadLeft(32,'0'));
    internal static string N(double? value,string unit="")=>value.HasValue && double.IsFinite(value.Value)
        ? value.Value.ToString("0.##",CultureInfo.InvariantCulture)+unit : "N/A";
    internal static RateInfo Analyze(IReadOnlyList<Reading> list,int interval)
    {
        if (list.Count<2) return new(null,null,null,null,["too_few_samples"],0);
        var first=list[0]; var last=list[^1];
        var d=new DischargeSeries(interval);
        var reasons=new HashSet<string>();
        foreach (var s in list)
        {
            if (s.Gap!=null) reasons.Add(s.Gap);
            if (!s.Active || s.App.Length==0) reasons.Add("inactive_or_unknown");
            if (s.App!=first.App || s.Version!=first.Version || s.AppStart!=first.AppStart)
                reasons.Add("app_change");
            if (s.Mirror!=first.Mirror || s.Generation!=first.Generation || s.Stream!=first.Stream)
                reasons.Add("stream_change");
            if (s.Battery is not int level) {reasons.Add("missing_level");continue;}
            d.Add((s.Ms-first.Ms)/1000d,level,s.Discharge);
        }
        if (d.Count>=2) reasons.UnionWith(d.Reasons()); else reasons.Add("too_few_samples");
        double seconds=(last.Ms-first.Ms)/1000d;
        double? rate=reasons.Count==0 ? d.Rate() : null;
        double? preview=seconds>=300 && reasons.All(x=>x=="shorter_than_20min")?d.Rate(true):null;
        return new(rate,preview,preview>0?last.Battery*60/preview:null,preview>0?6000/preview:null,
            reasons.Order().ToArray(),seconds);
    }
    internal static SegmentAssessment Assess(Trial trial,string key)
    {
        var list=trial.Tracks[key];
        var info=Analyze(list,trial.Interval);
        var reasons=new HashSet<string>(info.Reasons,StringComparer.Ordinal);
        bool complete=trial.State=="완료" || trial.State=="복구";
        bool consistent=list.Count>0 && list.All(x=>x.App==list[0].App && x.Version==list[0].Version);
        bool known=list.Count>0 && !string.IsNullOrWhiteSpace(list[0].Version);
        if(!complete) reasons.Add("session_incomplete");
        if(!consistent) reasons.Add("app_or_version_change");
        if(!known) reasons.Add("version_unknown");
        return new(info,complete && consistent && known && info.Rate.HasValue,
            reasons.Order(StringComparer.Ordinal).ToArray());
    }

    internal static string[] Differences(Trial a,string id,Trial b,string other)
    {
        var r=new List<string>();
        void Same(string name,object? left,object? right)
        {
            if (left==null || string.IsNullOrWhiteSpace(left.ToString()) || !Equals(left,right)) r.Add(name);
        }
        var x=a.Tracks[id];var y=b.Tracks[other];
        var ax=Analyze(x,a.Interval);var by=Analyze(y,b.Interval);
        if (a.State!="완료" || b.State!="완료" || ax.Rate==null || by.Rate==null) r.Add("유효 구간 부족");
        Same("기기",id,other);Same("앱",x[0].App,y[0].App);
        Same("경로",a.Route,b.Route);Same("밝기",a.Brightness,b.Brightness);
        Same("렌더 조건",a.Render,b.Render);Same("미러링",x[0].Mirror,y[0].Mirror);
        Same("송출 설정",x[0].Stream,y[0].Stream);Same("시작 온도",x[0].Temp,y[0].Temp);
        Same("계측",a.Adb,b.Adb);Same("주기",a.Interval,b.Interval);
        Same("측정 시간",Math.Round(ax.Seconds),Math.Round(by.Seconds));
        if (x[0].Version==null || y[0].Version==null) r.Add("버전 미확인");
        string? Config(List<Reading> track)
        {
            var set=track.Select(s=>s.Probe?.Xr).Where(f=>f?.hz>0 && f.width>0 && f.height>0)
                .Select(f=>$"{f!.hz}/{f.width}x{f.height}/{f.scale}").Distinct().ToArray();
            return set.Length==1?set[0]:null;
        }
        Same("XR 주사율·해상도",Config(x),Config(y));
        return r.ToArray();
    }
    internal static double? Metric(Reading s,int i)=>i switch {
        0=>s.Battery,1=>s.Temp,2=>s.Probe?.Cpu,3=>s.Probe?.Xr?.gpuPct,4=>s.Probe?.Xr?.fps,
        5=>s.Probe?.Pss,6=>s.Probe?.Xr?.slow,7=>s.Probe?.Xr?.cpuMs,8=>s.Probe?.Xr?.gpuMs,_=>null};
    internal static object? Stats(IEnumerable<double?> input)
    {
        var v=input.OfType<double>().Where(double.IsFinite).ToArray();
        if (v.Length==0) return null;
        return new {n=v.Length,min=v.Min(),avg=v.Average(),max=v.Max(),
            p50=DischargeSeries.NearestRank(v,50),p95=DischargeSeries.NearestRank(v,95),
            p99=DischargeSeries.NearestRank(v,99)};
    }
}
