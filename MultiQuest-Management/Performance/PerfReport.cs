using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using static MultiQuest_Management.PerfMath;
namespace MultiQuest_Management;

internal static class PerfReport
{
    internal static readonly string[] Metrics=["Battery_pct","Battery_C","CPU_pct","GPU_pct","Unity_fps","PSS_MiB","OverPeriod_count","CpuFrame_ms","GpuFrame_ms"];
    private static object Summary(Trial t,string key,string alias)
    {
        var l=t.Tracks[key];
        var a=l[0];var b=l[^1];
        return new {device=alias,a.App,a.Version,StartPct=a.Battery,EndPct=b.Battery,Drop=a.Battery-b.Battery,
            StartC=a.Temp,EndC=b.Temp,rate=Analyze(l,t.Interval),
            metrics=Metrics.Select((name,i)=>(name,values:Stats(l.Select(s=>Metric(s,i))))).ToDictionary(x=>x.name,x=>x.values)};
    }
    internal static string Csv(string value)
    {
        if(value.TrimStart().Length>0 && "=+-@".Contains(value.TrimStart()[0])) value="'"+value;
        return "\""+value.Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ")+"\"";
    }
    internal static void Write(string path,Trial now,Trial? before,byte[] png,string[] chartKeys,string metric)
    {
        var keys=now.Tracks.Keys.Concat(before?.Tracks.Keys.AsEnumerable()??Enumerable.Empty<string>()).Distinct()
            .Select((k,i)=>(k,id:$"D{i+1:00}")).ToDictionary(x=>x.k,x=>x.id);
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Create);
        void Json(string name,object obj)
        {
            using var file=zip.CreateEntry(name).Open();
            JsonSerializer.Serialize(file,obj);
        }
        void TrialFiles(Trial trial,string dir)
        {
            Json(dir+"conditions.json",new {trial.Start,trial.Minutes,trial.Build,trial.Route,trial.Render,
                trial.Brightness,trial.ApkBytes,trial.Adb,trial.Interval,trial.State,
                notes="Rate %p/h; Remaining and Full minutes. CPU from cpuinfo, PSS MiB. XR sampled windows, not compositor frames."});
            Json(dir+"summary.json",trial.Tracks.Keys.Select(k=>Summary(trial,k,keys[k])).ToArray());
            foreach(var (k,list) in trial.Tracks)
                Json(dir+keys[k]+".json",list);

            using var csv=new StreamWriter(zip.CreateEntry(dir+"samples.csv").Open(),new UTF8Encoding(true));
            csv.WriteLine("Device,UTC,App,Version,Power,Active,Mirror,Thermal,Gap,ProbeError,"+string.Join(",",Metrics)+",Hz,Period_ms,Scene,Frames");
            foreach(var (k,list) in trial.Tracks)
            {
                foreach(var s in list)
                {
                    var f=s.Probe?.Xr;
                    csv.WriteLine(string.Join(",",new[]{keys[k],s.Utc.UtcDateTime.ToString("O"),Csv(s.App),Csv(s.Version??""),
                        Csv(s.Power),s.Active.ToString(),s.Mirror.ToString(),N(s.Thermal),Csv(s.Gap??""),Csv(s.Probe?.Error??"")}
                        .Concat(Metrics.Select((_,i)=>N(Metric(s,i)))).Concat(new[]{N(f?.hz),N(1000d/f?.hz),N(f?.scene),N(f?.frames)})));
                }
            }
        }
        TrialFiles(now,"current/");
        if(before!=null)
        {
            TrialFiles(before,"baseline/");
            Json("comparison.json",keys.Keys.Select(k=>{
                bool match=now.Tracks.ContainsKey(k)&&before.Tracks.ContainsKey(k);
                var warnings=match?Differences(before,k,now,k):new[]{"동일 기기 없음"};
                return new {device=keys[k],warnings,baseline=before.Tracks.ContainsKey(k)?Summary(before,k,keys[k]):null,
                    current=now.Tracks.ContainsKey(k)?Summary(now,k,keys[k]):null,
                    apkDeltaBytes=now.ApkBytes-before.ApkBytes,deltaPph=warnings.Length==0?
                    Analyze(now.Tracks[k],now.Interval).Rate-Analyze(before.Tracks[k],before.Interval).Rate:null};
            }).ToArray());
        }
        Json("chart.json",new {metric,legend=chartKeys.Select(k=>keys[k]).ToArray(),baselineOverlay=chartKeys.Length==1 && before?.Tracks.ContainsKey(chartKeys[0])==true});
        using var graph=zip.CreateEntry("graph.png").Open();
        graph.Write(png);
    }
}
