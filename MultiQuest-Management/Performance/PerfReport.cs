using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using static MultiQuest_Management.PerfMath;
namespace MultiQuest_Management;

internal static class PerfReport
{
    internal static readonly string[] Metrics=["Battery_pct","Battery_C","CPU_pct","GPU_pct","Unity_fps","PSS_MiB","OverPeriod_count","CpuFrame_ms","GpuFrame_ms",
        "Main_ms","Render_ms","GC_bytes","Batches","DrawCalls","ViewportScale","Loop_p50_ms","Loop_p95_ms","Loop_p99_ms"];
    private static object Summary(Trial t,string key,string alias)
    {
        var l=t.Tracks[key];
        var a=l[0];var b=l[^1];
        return new {device=alias,a.App,a.Version,StartPct=a.Battery,EndPct=b.Battery,Drop=a.Battery-b.Battery,
            StartC=a.Temp,EndC=b.Temp,rate=Analyze(l,t.Interval),
            metrics=Metrics.Select((name,i)=>(name,values:Stats(l.Select(s=>Metric(s,i))))).ToDictionary(x=>x.name,x=>x.values)};
    }
    private static object Rollup(Trial trial)
    {
        var rows=trial.Tracks.Select(x=>Assess(trial,x.Key)).ToArray();
        var excluded=rows.Where(x=>!x.Valid)
            .SelectMany(x=>x.Reasons)
            .GroupBy(x=>x,StringComparer.Ordinal)
            .ToDictionary(x=>x.Key,x=>x.Count(),StringComparer.Ordinal);
        return new
        {
            validSegments=rows.Count(x=>x.Valid),
            excludedSegments=rows.Count(x=>!x.Valid),
            totalSegments=rows.Length,
            validMinutes=rows.Where(x=>x.Valid).Sum(x=>x.Info.Seconds)/60d,
            exclusions=excluded
        };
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
                rollup=Rollup(trial),
                notes="Rate %p/h; Remaining and Full minutes. CPU from cpuinfo, PSS MiB. XR sampled windows, not compositor frames. Loop quantiles refer to sampled windows only. Counters are snapshots; seq gaps describe collected windows, not missed frames."});
            // A repeated ADB sample is one observation. Unknown or interrupted data is not attributed.
            var groups=trial.Tracks.SelectMany(pair=>{
                var candidates=pair.Value.Where(r=>r.Active && r.Gap==null &&
                    r.Probe?.Xr is {schema:3,seq:>0,windowMs:>0,frames:>0}).ToArray();
                var unique=XrWindows(pair.Value);
                static (string App,string? Version,long? Start,bool Mirror,string Stream,long? Generation,
                    int? Scene,string? Marker,double? Hz,int? Width,int? Height,double? Scale) GroupKey(Reading r)
                {
                    var f=r.Probe!.Xr!;
                    return (r.App,r.Version,r.AppStart,r.Mirror,r.Stream,r.Generation,
                        f.scene,f.marker,f.hz,f.width,f.height,f.scale);
                }
                return unique.GroupBy(GroupKey)
                .Select(g=>new {
                    device=keys[pair.Key], g.Key.App,g.Key.Version,g.Key.Mirror,g.Key.Stream,
                    scene=g.Key.Scene,marker=g.Key.Marker,hz=g.Key.Hz,width=g.Key.Width,height=g.Key.Height,scale=g.Key.Scale,
                    firstUtc=g.Min(r=>r.Utc),lastUtc=g.Max(r=>r.Utc), windows=g.Count(),
                    duplicates=candidates.Count(r=>GroupKey(r)==g.Key)-g.Count(),
                    sequenceGaps=g.Sum(r=>r.Probe!.Xr!.seqGap??0),
                    firstSequence=g.Min(r=>r.Probe!.Xr!.seq),lastSequence=g.Max(r=>r.Probe!.Xr!.seq),
                    observedSeconds=g.Sum(r=>r.Probe!.Xr!.windowMs)/1000d,
                    sampledMs=g.Sum(r=>r.Probe!.Xr!.windowMs),
                    observedFrames=g.Sum(r=>(long?)r.Probe!.Xr!.frames),
                    meanLoopFps=1000d*g.Sum(r=>(long?)r.Probe!.Xr!.frames)/g.Sum(r=>r.Probe!.Xr!.windowMs),
                    worstWindowP95Ms=g.Max(r=>r.Probe!.Xr!.p95Ms),
                    peakPssMiB=g.Max(r=>r.Probe!.Pss),comparable=g.Count()>=2
                });
            }).ToArray();
            Json(dir+"xr-windows.json",groups);
            Json(dir+"summary.json",trial.Tracks.Keys.Select(k=>Summary(trial,k,keys[k])).ToArray());
            foreach(var (k,list) in trial.Tracks)
                Json(dir+keys[k]+".json",list);

            using var csv=new StreamWriter(zip.CreateEntry(dir+"samples.csv").Open(),new UTF8Encoding(true));
            csv.WriteLine("Device,UTC,App,Version,Power,Active,Mirror,Thermal,Gap,ProbeError,"+string.Join(",",Metrics.Take(9))+",Hz,Period_ms,Scene,Frames,"+string.Join(",",Metrics.Skip(9))+",EventCode,XRSeq,Window_ms,XRStamp_ms");
            foreach(var (k,list) in trial.Tracks)
            {
                foreach(var s in list)
                {
                    var f=s.Probe?.Xr;
                    csv.WriteLine(string.Join(",",new[]{keys[k],s.Utc.UtcDateTime.ToString("O"),Csv(s.App),Csv(s.Version??""),
                        Csv(s.Power),s.Active.ToString(),s.Mirror.ToString(),N(s.Thermal),Csv(s.Gap??""),Csv(s.Probe?.Error??"")}
                        .Concat(Metrics.Take(9).Select((_,i)=>N(Metric(s,i))))
                        .Concat(new[]{N(f?.hz),N(1000d/f?.hz),N(f?.scene),N(f?.frames)})
                        .Concat(Metrics.Skip(9).Select((_,i)=>N(Metric(s,i+9))))
                        .Concat(new[]{Csv(f?.marker??""),N(f?.seq),N(f?.windowMs),
                            f==null?"N/A":f.stamp.ToString(System.Globalization.CultureInfo.InvariantCulture)})));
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
                var xrWarnings=match?XrDifferences(before.Tracks[k],now.Tracks[k]):new[]{"동일 기기 없음"};
                return new {device=keys[k],baselineBuild=before.Build,currentBuild=now.Build,warnings,
                    baseline=before.Tracks.ContainsKey(k)?Summary(before,k,keys[k]):null,
                    current=now.Tracks.ContainsKey(k)?Summary(now,k,keys[k]):null,
                    xrWarnings,xrComparable=xrWarnings.Length==0,
                    apkDeltaBytes=now.ApkBytes-before.ApkBytes,deltaPph=warnings.Length==0?
                    Analyze(now.Tracks[k],now.Interval).Rate-Analyze(before.Tracks[k],before.Interval).Rate:null};
            }).ToArray());
        }
        Json("chart.json",new {metric,legend=chartKeys.Select(k=>keys[k]).ToArray(),baselineOverlay=chartKeys.Length==1 && before?.Tracks.ContainsKey(chartKeys[0])==true});
        using var graph=zip.CreateEntry("graph.png").Open();
        graph.Write(png);
    }
    internal static void Validate(string path,Trial now,Trial? before)
    {
        using var zip=ZipFile.OpenRead(path);
        static void TrialEntries(ZipArchive archive,Trial trial,string dir)
        {
            if(archive.GetEntry(dir+"conditions.json")==null || archive.GetEntry(dir+"summary.json")==null ||
                archive.GetEntry(dir+"samples.csv")==null) throw new InvalidDataException("Missing ZIP files.");
            using(var groups=archive.GetEntry(dir+"xr-windows.json")?.Open()
                ?? throw new InvalidDataException("Missing XR windows"))
            using(var json=JsonDocument.Parse(groups))
                if(json.RootElement.ValueKind!=JsonValueKind.Array)
                    throw new InvalidDataException("Bad XR windows");
            int aliases=0;
            foreach(var entry in archive.Entries.Where(x=>x.FullName.StartsWith(dir+"D",StringComparison.Ordinal) &&
                         x.FullName.EndsWith(".json",StringComparison.Ordinal)))
            {
                using var stream=entry.Open();
                using var data=JsonDocument.Parse(stream);
                if(data.RootElement.ValueKind!=JsonValueKind.Array || data.RootElement.GetArrayLength()<1)
                    throw new InvalidDataException("Invalid device JSON.");
                aliases++;
            }
            if(aliases!=trial.Tracks.Count) throw new InvalidDataException("Missing device JSON.");
            using var summary=archive.GetEntry(dir+"summary.json")!.Open();
            using var summaryJson=JsonDocument.Parse(summary);
            if(summaryJson.RootElement.GetArrayLength()!=trial.Tracks.Count)
                throw new InvalidDataException("Invalid summary JSON.");
            using var csv=archive.GetEntry(dir+"samples.csv")!.Open();
            using var reader=new StreamReader(csv);
            int rows=-1;
            while(reader.ReadLine()!=null) rows++;
            if(rows!=trial.Tracks.Values.Sum(x=>x.Count)) throw new InvalidDataException("Invalid CSV rows.");
        }
        TrialEntries(zip,now,"current/");
        if(before!=null)
        {
            TrialEntries(zip,before,"baseline/");
            if(zip.GetEntry("comparison.json")==null) throw new InvalidDataException("Missing comparison.");
        }
        if(zip.GetEntry("chart.json")==null || zip.GetEntry("graph.png")==null)
            throw new InvalidDataException("Missing chart.");
        foreach(var entry in zip.Entries)
        {
            using var stream=entry.Open();
            stream.CopyTo(Stream.Null);
        }
    }
}
