using MQ.Diagnostics;
using MultiQuest_Management;
using System.Text.Json;
using System.IO.Compression;

int passed=0;
void Verify(bool ok,string key)
{
    if(!ok)throw new InvalidDataException(key);
    passed++;
}
var w=new MQXrWindow();
foreach(int hz in new[]{72,80,90,120})
{
    w.Clear();
    for(int i=0;i<hz*2;i++)w.Add(1000d/hz,hz);
    w.Sort();
    Verify(w.Over==0 && Math.Abs(w.Duration-2000)<.001 && Math.Abs(w.Rank(95)-1000d/hz)<.001,"cadence");
}
w.Clear();
for(int i=100;i>=1;i--)w.Add(i,90);
w.Sort();
Verify(w.Rank(50)==50 && w.Rank(95)==95 && w.Rank(99)==99,"ranks");
Verify(!w.Add(1001,90) && !w.Add(double.NaN,90),"discontinuity");
var packet=new FrameStats(hz:90,fps:90,gpuPct:-1,frames:180,slow:1,stamp:9000,schema:3,
    seq:1,windowMs:2000,p50Ms:11,p95Ms:12,p99Ms:16,scene:1,marker:"12");
FrameStats? Parse(FrameStats f)=>PerfProbe.ParseWindow(JsonSerializer.Serialize(f),10000);
Verify(Parse(packet) is {gpuPct:null,p99Ms:16},"packet");
Verify(Parse(packet with{seqGap=9}) is {seqGap:null},"seq gap trust");
Verify(Parse(packet with{schema=4})==null && Parse(packet with{slow=181})==null,"guard");
Verify(Parse(packet with{p99Ms=1})==null && Parse(packet with{fps=120})==null,"counter mismatch");
Verify(Parse(packet with{stamp=25000})==null && PerfProbe.ParseWindow("{}",1000)==null,"age");
Verify(Parse(new FrameStats(stamp:9999,fps:72)) is {schema:0,p99Ms:null},"legacy");
var trial=new Trial("demo",DateTimeOffset.UnixEpoch,1,"OPT1","route","50","same",null,true,15);
Reading Row(int n)=>new(n*15000,DateTimeOffset.UnixEpoch.AddSeconds(n*15),"demo.space","1.0 (121)",
    80-n,32,true,"discharge",0,true,true,new(Xr:packet with{seq=n+1,stamp=9000+n*15000}),null,1,1,"960");
var second=Row(1) with{Probe=new(Xr:packet with{seq=3,stamp=24000,seqGap=1})};
var duplicate=second with{Ms=30000,Utc=DateTimeOffset.UnixEpoch.AddSeconds(30)};
trial.Tracks["PRIVATE_KEY"]=[Row(0),second,duplicate];
var complete=Row(0) with{Probe=new(Cpu:1,Pss:2,Xr:packet with{cpuMs=1,gpuMs=1,mainMs=1,renderMs=1,
    gcBytes=1,batches=1,draws=1,scale=1})};
Verify(PerfReport.Metrics.Length==18 && Enumerable.Range(0,18).All(i=>PerfMath.Metric(complete,i)!=null)
    ,"18 metric mapping");
string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
try
{
    PerfReport.Write(path,trial,null,[],["PRIVATE_KEY"],"Loop_p99_ms");
    PerfReport.Validate(path,trial,null);
    using var z=ZipFile.OpenRead(path);
    using var group=z.GetEntry("current/xr-windows.json")!.Open();
    using var doc=JsonDocument.Parse(group);
    Verify(doc.RootElement.GetArrayLength()==1 && doc.RootElement[0].GetProperty("windows").GetInt32()==2
        && doc.RootElement[0].GetProperty("duplicates").GetInt32()==1
        && doc.RootElement[0].GetProperty("sequenceGaps").GetInt32()==1
        && doc.RootElement[0].GetProperty("comparable").GetBoolean()
        && doc.RootElement[0].GetProperty("meanLoopFps").GetDouble()==90,"XR groups");
    using var reader=new StreamReader(z.GetEntry("current/samples.csv")!.Open());
    var csv=reader.ReadToEnd();
    var lines=csv.Split('\n',StringSplitOptions.RemoveEmptyEntries);
    const string legacy="Device,UTC,App,Version,Power,Active,Mirror,Thermal,Gap,ProbeError,Battery_pct,Battery_C,CPU_pct,GPU_pct,Unity_fps,PSS_MiB,OverPeriod_count,CpuFrame_ms,GpuFrame_ms,Hz,Period_ms,Scene,Frames";
    Verify(lines.Length==4 && lines[0].StartsWith(legacy,StringComparison.Ordinal) &&
        lines[0].Split(',').Length==36 && lines[0].Contains("Loop_p99_ms") && !csv.Contains("PRIVATE_KEY") &&
        lines.All(l=>l.Split(',').Length==lines[0].Split(',').Length),"csv");
Verify(PerfMath.XrDifferences([Row(0),Row(1)],[Row(0),Row(1)]).Length==0,"XR compare");
Verify(PerfMath.XrDifferences([Row(0) with{Version="1.0 (120)"},Row(1) with{Version="1.0 (120)"}],
    [Row(0),Row(1)]).Length==0,"XR version compare");
Verify(PerfMath.XrDifferences([Row(0),Row(1)],[Row(0),Row(1) with{Probe=new(Xr:packet with{seq=2,marker="20"})}])
    .Contains("기준 XR 구간 혼합"),"XR group compare");
}
finally{File.Delete(path);}
Console.WriteLine($"XR03 PASS {passed}");
namespace MultiQuest_Management
{
    internal static class PerfHub
    {
        internal static string Root=>throw new InvalidOperationException("offline");
    }
}
