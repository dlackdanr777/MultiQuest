using MultiQuest_Management;
using System.IO.Compression;
using System.Text.Json;
DischargeChecks.Run();
int passed=14;
void Check(bool condition,string label)
{
    if(!condition) throw new Exception(label);
    Console.WriteLine("PASS "+label);passed++;
}
Reading Sample(int i)=>new(i*15000,DateTimeOffset.UnixEpoch.AddSeconds(15*i),"demo.app","1.0",
    80-i/12,31.0+i/120d,true,"방전",0,true,true,new(9,512,new(hz:90,fps:88,width:1400,height:1500)),null,1,2,"960x540");
Trial Session()=>new(Guid.NewGuid().ToString("N"),DateTimeOffset.UnixEpoch,30,"test","route","50","fixed",500,true,15){State="완료"};
foreach(int n in new[]{1,4,8,16})
{
    var t=Session();
    for(int j=0;j<n;j++)t.Tracks["PRIVATEKEY"+j]=Enumerable.Range(0,121).Select(Sample).ToList();
    Check(t.Tracks.Count==n && t.Tracks.Values.All(l=>PerfMath.Analyze(l,15).Rate==20),"fleet "+n);
    var copy=JsonSerializer.Deserialize<Trial>(JsonSerializer.Serialize(t))!;
    Check(PerfMath.Differences(t,"PRIVATEKEY0",copy,"PRIVATEKEY0").Length==0,"same conditions");
    Check(PerfMath.Differences(t,"PRIVATEKEY0",copy with {Route="other"},"PRIVATEKEY0").Length>0,"different route");
    var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
    try
    {
        // Same visible version, different Android build codes.
        foreach(var list in t.Tracks.Values)
            for(int i=0;i<list.Count;i++)list[i]=list[i] with {Version="1.0 (121)"};
        foreach(var list in copy.Tracks.Values)
            for(int i=0;i<list.Count;i++)list[i]=list[i] with {Version="1.0 (120)"};
        PerfReport.Write(file,t,copy,Array.Empty<byte>(),["PRIVATEKEY0"],"Battery_pct");
        using var zip=ZipFile.OpenRead(file);
        Check(zip.GetEntry("current/samples.csv")!=null && zip.GetEntry("comparison.json")!=null,"zip entries");
        foreach(var entry in zip.Entries)
        {
            using var r=new StreamReader(entry.Open());
            if(r.ReadToEnd().Contains("PRIVATEKEY"))throw new Exception("raw id");
        }
        Check(true,"anonymous");
        string ReadEntry(string name)
        {
            using var reader=new StreamReader(zip.Entries.Single(e=>e.FullName==name).Open());
            return reader.ReadToEnd();
        }
        foreach(var (dir,version) in new[]{("current/","1.0 (121)"),("baseline/","1.0 (120)")})
        {
            var lines=ReadEntry(dir+"samples.csv").Split('\n',StringSplitOptions.RemoveEmptyEntries);
            if(lines.Length!=1+n*121 || !lines[0].StartsWith("Device,UTC,App,Version,") ||
                lines.Skip(1).Any(line=>!line.Contains(PerfReport.Csv(version))))
                throw new Exception("CSV rows or version: "+dir);
            using var summaries=JsonDocument.Parse(ReadEntry(dir+"summary.json"));
            if(summaries.RootElement.GetArrayLength()!=n)throw new Exception("summary count");
            for(int device=1;device<=n;device++)
            {
                string alias=$"D{device:00}";
                using var data=JsonDocument.Parse(ReadEntry(dir+alias+".json"));
                if(data.RootElement.GetArrayLength()!=121 ||
                   data.RootElement.EnumerateArray().Any(x=>x.GetProperty("Version").GetString()!=version) ||
                   lines.Count(line=>line.StartsWith(alias+",",StringComparison.Ordinal))!=121)
                    throw new Exception("track roundtrip: "+dir+alias);
            }
        }
        using var comparison=JsonDocument.Parse(ReadEntry("comparison.json"));
        Check(comparison.RootElement.GetArrayLength()==n && comparison.RootElement.EnumerateArray().All(x=>
            x.GetProperty("baseline").GetProperty("Version").GetString()=="1.0 (120)" &&
            x.GetProperty("current").GetProperty("Version").GetString()=="1.0 (121)" &&
            x.GetProperty("deltaPph").GetDouble()==0),"zip roundtrip "+n);
    }
    finally {if(File.Exists(file))File.Delete(file);}
}
var rows=Enumerable.Range(0,121).Select(Sample).ToList();
var plain=Session();
plain.Tracks["PLAIN"]=rows.Select(x=>x with{Probe=null}).ToList();
Check(PerfMath.Differences(plain,"PLAIN",plain,"PLAIN").Length==0,"battery without XR");
foreach(var s in new[]{Sample(4) with{Battery=100},Sample(4) with{Battery=null},
    Sample(4) with{Discharge=null},Sample(4) with{Discharge=false},Sample(4) with{Active=false},
    Sample(4) with{Gap="disconnect"},Sample(4) with{Mirror=false},Sample(4) with{App="other"},
    Sample(4) with{Version="1.0 (121)"},Sample(4) with{Generation=5},Sample(4) with{Ms=90000}})
{
    rows[4]=s;Check(PerfMath.Analyze(rows,15).Rate==null,"exclude");
}
rows[4]=Sample(4);
Check(PerfMath.Analyze(rows.Take(41).ToArray(),15).Rate==null,"quick");
Check(PerfMath.Analyze(rows.Take(41).ToArray(),15).Preview==18,"preview");
Check(PerfMath.Analyze(rows,15).Remaining==210,"remaining");
Check(PerfProbe.Pss(" TOTAL PSS: 524288     TOTAL RSS: 1")==512,"pss units");
Check(PerfProbe.Pss("permission denial")==null,"denied");
Check(PerfProbe.Cpu("  8.1% 123/demo.app: 3% user","123","demo.app")==8.1,"process");
Check(PerfProbe.Cpu("  8.1% 123/demo.app: 3% user","124","demo.app")==null,"pid mismatch");
Check(PerfReport.Csv(" =cmd").Contains("'"),"formula");
Check(PerfMath.Sort("A-2").CompareTo(PerfMath.Sort("A-10"))<0,"natural");
Console.WriteLine($"PERF PASS {passed}");

namespace MultiQuest_Management
{
    internal static class PerfHub
    {
        internal static string Root=>throw new InvalidOperationException("No ADB during test");
    }
}
