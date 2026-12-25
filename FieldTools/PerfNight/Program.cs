using System.IO.Compression;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MultiQuest_Management;

// One isolated window per invocation. All input is synthetic.
if(args is ["--benchmark-versions"])
{
    BenchmarkVersions();
    return;
}
if (args.Length!=1) throw new ArgumentException("expected window.json");
var input=JsonSerializer.Deserialize<Window>(File.ReadAllText(args[0]))!;
if(input.Tracks.Count!=16)throw new InvalidDataException("fleet");
var trial=new Trial(Guid.NewGuid().ToString("N"),DateTimeOffset.UnixEpoch,30,
    "XRSpace-mock","orbit","50","fixed",null,false,15){State="완료",Tracks=input.Tracks};
var root=Path.Combine(Path.GetTempPath(),"MQPerfCheck-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
PerfHub.Root=root;
try
{
    foreach(var (key,rows) in trial.Tracks)
    {
        var rate=PerfMath.Analyze(rows,15).Rate;
        if(rate!=input.Expected[key])
            throw new Exception($"rate {key} expected={input.Expected[key]} actual={rate}");
    }
    PerfVersions.Append(trial);
    PerfVersions.Append(trial);
    var records=PerfVersions.Read();
    if(records.Sum(x=>x.Total)!=16 || records.Sum(x=>x.Valid)!=input.Expected.Values.Count(v=>v!=null))
        throw new Exception("SQLite duplicate or validity");
    foreach(var row in records.Where(x=>x.Valid>0))
    {
        var valid=trial.Tracks.Where(x=>x.Value[0].Version==row.Version && input.Expected[x.Key]!=null)
            .Select(x=>x.Value).ToArray();
        double slope=3600000d*valid.Sum(x=>x[0].Battery!.Value-x[^1].Battery!.Value)/
            valid.Sum(x=>x[^1].Ms-x[0].Ms);
        if(valid.Length!=row.Valid || row.Rate is not double value || Math.Abs(value-slope)>.00501)
            throw new Exception("version weighting");
    }
    var path=Path.Combine(root,"test.zip");
    PerfReport.Write(path,trial,null,[],[trial.Tracks.Keys.First()],"Battery_pct");
    PerfReport.Validate(path,trial,null);
    using var zip=ZipFile.OpenRead(path);
    int count=0;
    foreach(var entry in zip.Entries)
    {
        if(entry.Name.EndsWith(".png"))continue;
        using var reader=new StreamReader(entry.Open());
        var text=reader.ReadToEnd();
        if(text.Contains("PRIVATE_"))throw new Exception("raw device id");
        if(entry.Name.EndsWith(".json"))
        {
            using var data=JsonDocument.Parse(text);
            if(entry.Name.StartsWith("D"))count+=data.RootElement.GetArrayLength();
        }
        if(entry.FullName=="current/conditions.json")
        {
            using var data=JsonDocument.Parse(text);
            var rollup=data.RootElement.GetProperty("rollup");
            int valid=input.Expected.Values.Count(x=>x!=null);
            if(rollup.GetProperty("validSegments").GetInt32()!=valid ||
                rollup.GetProperty("excludedSegments").GetInt32()!=16-valid)
                throw new Exception("ZIP validity rollup");
        }
        if(entry.Name=="samples.csv" && text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length!=
            trial.Tracks.Values.Sum(x=>x.Count)+1) throw new Exception("CSV rows");
    }
    if(count!=trial.Tracks.Values.Sum(x=>x.Count) || zip.GetEntry("current/samples.csv")==null)
        throw new Exception("track rows");
    var legacyRoot=Path.Combine(root,"legacy");
    Directory.CreateDirectory(legacyRoot);
    using(var legacy=new SqliteConnection("Data Source="+Path.Combine(legacyRoot,"versions.db")))
    {
        legacy.Open();
        using var schema=legacy.CreateCommand();
        schema.CommandText="""
            CREATE TABLE v1(
            trial TEXT NOT NULL,device TEXT NOT NULL,package TEXT NOT NULL,version TEXT NOT NULL,
            tag TEXT,mode TEXT,stamp INTEGER,seconds REAL,dropPct INTEGER,hot REAL,fpsSum REAL,
            fpsN INTEGER,pss REAL,apk INTEGER,valid INTEGER,PRIMARY KEY(trial,device));
            INSERT INTO v1 VALUES('legacy','DEVICE','demo.space','1.0 (120)','','자동',1,1800,10,31,0,0,512,0,1);
            """;
        schema.ExecuteNonQuery();
    }
    PerfHub.Root=legacyRoot;
    var migrated=Task.WhenAll(Task.Run(PerfVersions.Read),Task.Run(PerfVersions.Read)).GetAwaiter().GetResult();
    if(migrated.Any(x=>x.Sum(y=>y.Total)!=1 || x.Sum(y=>y.Valid)!=1))
        throw new Exception("legacy migration");
    using(var legacy=new SqliteConnection("Data Source="+Path.Combine(legacyRoot,"versions.db")))
    {
        legacy.Open();
        using var clear=legacy.CreateCommand();
        clear.CommandText="DELETE FROM v2";
        clear.ExecuteNonQuery();
    }
    if(PerfVersions.Read().Length!=0) throw new Exception("legacy remigration");
    var checkpoint=trial with
    {
        Id=Guid.NewGuid().ToString("N"),
        State="부분 기록",
        StartMs=trial.Tracks.First().Value.First().Ms,
        EndMs=trial.Tracks.First().Value.Last().Ms,
        Tracks=new(){[trial.Tracks.First().Key]=trial.Tracks.First().Value.ToList()}
    };
    var checkpointRoot=Path.Combine(root,"checkpoint");
    PerfHub.Root=checkpointRoot;
    PerfCheckpoints.Write(checkpointRoot,checkpoint);
    var recovered=PerfCheckpoints.Read(checkpointRoot).Single();
    if(recovered.Trial.Tracks.Single().Value.Count!=trial.Tracks.First().Value.Count)
        throw new Exception("checkpoint rows");
    recovered.Trial.State="복구";
    PerfVersions.Append(recovered.Trial);
    PerfVersions.Append(recovered.Trial);
    var restored=PerfVersions.Read();
    bool restoredValid=PerfMath.Analyze(recovered.Trial.Tracks.Single().Value,15).Rate.HasValue;
    if(restored.Sum(x=>x.Total)!=1 || restored.Sum(x=>x.Valid)!=(restoredValid?1:0))
        throw new Exception("checkpoint recovery duplicate or validity");
    PerfCheckpoints.Complete(recovered);
    if(PerfCheckpoints.Read(checkpointRoot).Length!=0) throw new Exception("checkpoint cleanup");
    var shortCheckpoint=checkpoint with
    {
        Id=Guid.NewGuid().ToString("N"),
        EndMs=checkpoint.StartMs,
        Tracks=new(){[checkpoint.Tracks.First().Key]=checkpoint.Tracks.First().Value.Take(1).ToList()}
    };
    PerfCheckpoints.Write(checkpointRoot,shortCheckpoint);
    var shortPending=PerfCheckpoints.Read(checkpointRoot).Single();
    shortPending.Trial.State="복구";
    PerfVersions.Append(shortPending.Trial);
    PerfCheckpoints.Complete(shortPending);
    var singleRows=PerfVersions.Read();
    if(singleRows.Sum(x=>x.Total)!=2 || !singleRows.Any(x=>x.Reasons.Contains("too_few_samples")) ||
        singleRows.Sum(x=>x.Excluded)<1) throw new Exception("single sample exclusion");
    string damaged=PerfCheckpoints.PathFor(checkpointRoot,Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.GetDirectoryName(damaged)!);
    File.WriteAllText(damaged,"{");
    if(PerfCheckpoints.Read(checkpointRoot).Length!=0 ||
        !Directory.EnumerateFiles(PerfCheckpoints.DirectoryFor(checkpointRoot),"*.corrupt-*").Any())
        throw new Exception("damaged checkpoint preserve");
    Console.WriteLine($"WINDOW OK {count}");
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    Directory.Delete(root,true);
}

void BenchmarkVersions()
{
    string root=Path.Combine(Path.GetTempPath(),"MQPerfBenchmark-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    PerfHub.Root=root;
    try
    {
        var tracks=Enumerable.Range(0,16).ToDictionary(
            i=>"DEVICE_"+i,
            i=>Enumerable.Range(0,121).Select(j=>new Reading(j*15000,DateTimeOffset.UnixEpoch.AddSeconds(15*j),
                "demo.space","1.0 ("+(120+i%3)+")",80-j/12,31+i/100d+j/1200d,true,"방전",0,true,true,
                null,null,1,1,"960x540")).ToList());
        long allocatedBefore=GC.GetAllocatedBytesForCurrentThread();
        var append=Stopwatch.StartNew();
        for(int i=0;i<1250;i++)
        {
            var trial=new Trial(Guid.NewGuid().ToString("N"),DateTimeOffset.UnixEpoch,30,
                "benchmark-"+(i%2),"orbit","50","fixed",null,false,15)
                {State="완료",StartMs=0,EndMs=1800000,Tracks=tracks.ToDictionary(x=>x.Key,x=>x.Value.ToList())};
            PerfVersions.Append(trial);
        }
        append.Stop();
        long appendAllocated=GC.GetAllocatedBytesForCurrentThread()-allocatedBefore;
        static double[] Samples(Func<VersionRow[]> read)
        {
            return Enumerable.Range(0,3).Select(_=>
            {
                var timer=Stopwatch.StartNew();
                var rows=read();
                timer.Stop();
                if(rows.Sum(x=>x.Total)!=20000) throw new Exception("benchmark row count");
                return timer.Elapsed.TotalMilliseconds;
            }).ToArray();
        }
        var before=Samples(PerfVersions.Read);
        string dbPath=Path.Combine(root,"versions.db");
        string select="""
            SELECT package,version,tag,mode,SUM(valid),SUM(CASE WHEN valid=0 THEN 1 ELSE 0 END),COUNT(*),
            GROUP_CONCAT(CASE WHEN valid=0 AND reasons<>'' THEN reasons END,'|'),
            ROUND(SUM(valid*seconds)/60,1),
            ROUND(3600.0*SUM(valid*dropPct)/NULLIF(SUM(valid*seconds),0),2),
            MAX(CASE WHEN valid THEN hot END),
            ROUND(SUM(valid*fpsSum)/NULLIF(SUM(valid*fpsN),0),2),
            ROUND(MAX(CASE WHEN valid THEN pss END),1),ROUND(MAX(apk)/1048576.0,2),MAX(stamp)
            FROM v2 GROUP BY package,version,tag,mode ORDER BY package,MAX(stamp) DESC
            """;
        string[] Plan(SqliteConnection db)
        {
            using var command=db.CreateCommand();
            command.CommandText="EXPLAIN QUERY PLAN "+select;
            using var reader=command.ExecuteReader();
            var plan=new List<string>();
            while(reader.Read())plan.Add(reader.GetString(3));
            return plan.ToArray();
        }
        string[] planBefore;
        using(var db=new SqliteConnection("Data Source="+dbPath)){db.Open();planBefore=Plan(db);}
        using(var db=new SqliteConnection("Data Source="+dbPath))
        {
            db.Open();
            using var index=db.CreateCommand();
            index.CommandText="CREATE INDEX ix_v2_benchmark ON v2(package,version,tag,mode,stamp)";
            index.ExecuteNonQuery();
        }
        var after=Samples(PerfVersions.Read);
        string[] planAfter;
        using(var db=new SqliteConnection("Data Source="+dbPath)){db.Open();planAfter=Plan(db);}
        static double Median(double[] values)=>values.Order().ElementAt(values.Length/2);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            rows=20000,transactions=1250,appendMs=append.Elapsed.TotalMilliseconds,
            appendAllocatedBytes=appendAllocated,readMsBefore=before,readMsAfterIndex=after,
            readMedianBefore=Median(before),readMedianAfterIndex=Median(after),planBefore,planAfter
        }));
    }
    finally
    {
        SqliteConnection.ClearAllPools();
        if(Directory.Exists(root)) Directory.Delete(root,true);
    }
}

internal record Window(Dictionary<string,List<Reading>> Tracks,Dictionary<string,double?> Expected);
namespace MultiQuest_Management
{
    internal static class PerfHub { internal static string Root {get;set;}=null!; }
}
