using System.Globalization;
using System.Text.RegularExpressions;
using ReuseKit;
namespace MultiQuest_Management;

internal record FrameStats(double? hz=null,double? fps=null,double? cpuMs=null,double? gpuMs=null,
    double? mainMs=null,double? renderMs=null,double? gcBytes=null,double? batches=null,
    double? draws=null,double? gpuPct=null,double? scale=null,int? width=null,int? height=null,
    int? slow=null,int? frames=null,int? scene=null,string? marker=null,long stamp=0,
    int schema=0,int? seq=null,double? windowMs=null,double? p50Ms=null,double? p95Ms=null,double? p99Ms=null,
    int? seqGap=null);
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
        return r.ToArray();
    }
    internal static bool RequiresXr(int i)=>i is 3 or 4 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17;
    internal static Reading[] XrWindows(IReadOnlyList<Reading> list)=>list
        .Where(r=>r.Active && r.Gap==null && r.Probe?.Xr is {schema:3,seq:>0,windowMs:>0,frames:>0})
        .DistinctBy(r=>(r.App,r.Version,r.AppStart,r.Probe!.Xr!.stamp,r.Probe.Xr.seq))
        .ToArray();
    internal static string[] XrDifferences(IReadOnlyList<Reading> left,IReadOnlyList<Reading> right)
    {
        var x=XrWindows(left);
        var y=XrWindows(right);
        var warnings=new List<string>();
        if(x.Length==0 || y.Length==0)
        {
            warnings.Add("XR 계측 없음");
            return warnings.ToArray();
        }
        if(x.Length<2 || y.Length<2)warnings.Add("XR 표본 부족");
        static (string App,int? Scene,string? Marker,double? Hz,int? Width,int? Height,double? Scale) Signature(Reading r)
        {
            var f=r.Probe!.Xr!;
            return (r.App,f.scene,f.marker,f.hz,f.width,f.height,f.scale);
        }
        var xs=x.Select(Signature).Distinct().ToArray();
        var ys=y.Select(Signature).Distinct().ToArray();
        if(xs.Length!=1)warnings.Add("현재 XR 구간 혼합");
        if(ys.Length!=1)warnings.Add("기준 XR 구간 혼합");
        if(xs.Length==1 && ys.Length==1 && xs[0]!=ys[0])warnings.Add("XR 앱·씬·이벤트·설정 불일치");
        if(x.Any(r=>r.Probe!.Xr!.scene==null) || y.Any(r=>r.Probe!.Xr!.scene==null))
            warnings.Add("XR 씬 태그 없음");
        if(x.Any(r=>string.IsNullOrWhiteSpace(r.Probe!.Xr!.marker)) ||
            y.Any(r=>string.IsNullOrWhiteSpace(r.Probe!.Xr!.marker)))
            warnings.Add("XR 이벤트 태그 없음");
        int gaps=x.Concat(y).Sum(r=>r.Probe!.Xr!.seqGap??0);
        if(gaps>0)warnings.Add($"XR seq 공백 {gaps}");
        return warnings.Distinct().ToArray();
    }
    internal static double? Metric(Reading s,int i)=>i switch {
        0=>s.Battery,1=>s.Temp,2=>s.Probe?.Cpu,3=>s.Probe?.Xr?.gpuPct,4=>s.Probe?.Xr?.fps,
        5=>s.Probe?.Pss,6=>s.Probe?.Xr?.slow,7=>s.Probe?.Xr?.cpuMs,8=>s.Probe?.Xr?.gpuMs,
        9=>s.Probe?.Xr?.mainMs,10=>s.Probe?.Xr?.renderMs,11=>s.Probe?.Xr?.gcBytes,
        12=>s.Probe?.Xr?.batches,13=>s.Probe?.Xr?.draws,14=>s.Probe?.Xr?.scale,
        15=>s.Probe?.Xr?.p50Ms,16=>s.Probe?.Xr?.p95Ms,17=>s.Probe?.Xr?.p99Ms,_=>null};
    internal static object? Stats(IEnumerable<double?> input)
    {
        var v=input.OfType<double>().Where(double.IsFinite).ToArray();
        if (v.Length==0) return null;
        return new {n=v.Length,min=v.Min(),avg=v.Average(),max=v.Max(),
            p50=DischargeSeries.NearestRank(v,50),p95=DischargeSeries.NearestRank(v,95),
            p99=DischargeSeries.NearestRank(v,99)};
    }
}
