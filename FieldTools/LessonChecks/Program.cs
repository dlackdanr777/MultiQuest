using MultiQuest_Management;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
int passed=0;
void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException(label);
    Console.WriteLine("PASS " + label);
    passed++;
}
var root=Path.Combine(Path.GetTempPath(),"mq-u-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
string FileFor(string name)=>Path.Combine(root,name+".db");
var good=new QuestAgentInfo();
var first=LessonObservation.Read(good,0)!;
LessonPoint P(int device,int t,int pace=100) => first with {
    Device=(device+1).ToString("X16"),Boot=5100L+t*1000L,Tick=5000L+t*1000L,
    Frames=1+10L*t,Received=t*1000L,Level=90-t/pace };
try
{
    Check(first.App.EndsWith("Solar_System") && first.Label=="01","app / label");
    QuestAgentInfo Profile(long generation, int width=800) => good with {
        EncoderCadence=JsonSerializer.SerializeToElement(new {
            generation, classroom="lesson", width, height=448, targetFps=8, bitrate=500000 }) };
    Check(LessonObservation.Read(Profile(1),0) is { Width:800,Height:448,Fps:8,Bitrate:500000 },
        "current encoder settings override saved settings");
    Check(LessonObservation.Read(Profile(2),0)==null,"stale encoder generation excluded");
    Check(LessonObservation.Read(Profile(1,801),0)==null,"invalid encoder size excluded");
    Check(LessonObservation.Read(good with {EncoderCadence=JsonSerializer.SerializeToElement(
        new {generation=1,classroom="lesson"})},0)==null,"incomplete settings excluded");
    Check(LessonObservation.Read(good with {EncoderCadence=JsonSerializer.SerializeToElement(
        new {generation=1,targetFps=10})},0)==first,"legacy T unchanged");
    var bad=new[] { good with {IsCharging=true}, good with {DeviceIdle=true}, good with {Interactive=false},
        good with {DeviceId="B2097CDCF576C50C"},good with {BatterySampleValid=false},good with {BatterySampleAgeMs=31000},
        good with {PowerSampleValid=false},good with {FrameAgeMs=3050},good with {RtspClientCount=0},
        good with {LessonActiveSinceMs=null},good with {LastApp=null},good with {StreamState="STOPPED"},
        good with {ReportedFields=[]}, good with {AutoCapturePause=JsonSerializer.SerializeToElement(new {paused=true})},
        good with {LessonActiveSinceMs=JsonSerializer.SerializeToElement("bad")},good with {BatterySampleAtElapsedMs=0} };
    foreach(var sample in bad)
        Check(LessonObservation.Read(sample,1)==null,"excluded invalid sample "+passed);
    Check(LessonObservation.Read(good with {DeviceNameExplicitlyCleared=true,Serial="unknown"},0)
        is {Label:"",Serial:""},"cleared label and unknown serial");
    using(var db=new LessonStore(FileFor("rollup")))
    {
        for(int t=0;t<=1200;t+=3)
        {
            db.Observe(P(0,t));
            db.Observe(P(0,t));
            if(t<=600) db.Observe(P(1,t,200));
        }
        db.Finish();
        db.Finish();
        var rows=db.Read("").Rows;
        Check(rows.Length==2 && rows.Sum(x=>x.Sessions)==2,"duplicate observations, idempotent final flush");
        var app=LessonStore.ByApp(rows).Single();
        Check(app.Seconds==1800 && app.Drop==15 && app.Rate==5,"20 min 12pp + 10 min 3pp = 5pp / 10min");
    }
    using(var db=new LessonStore(FileFor("rollup")))
    {
        Check(db.Read("").Rows.Sum(x=>x.Seconds)==1800,"restart");
        for(int t=0;t<=600;t+=3) db.Observe(P(0,t) with {App="other",Label="A-05"});
        db.Finish();
        var rows=db.Read("").Rows;
        Check(rows.Length==3 && rows.Where(r=>r.Device==P(0,0).Device).All(r=>r.Label=="A-05"),"renamed same device, app isolation");
    }
    using(var db=new LessonStore(FileFor("boundaries")))
    {
        for(int t=0;t<=60;t+=3) db.Observe(P(0,t));
        db.Expire(76000);
        Check(db.Active==0 && db.Read("").ShortCount==1,"timeout excludes 60 seconds");
        for(int t=100;t<=400;t+=3) db.Observe(P(0,t));
        db.End(P(0,0).Device);
        Check(db.Read("").Rows.Single().Rate==null,"5 minutes pending");
        for(int t=1000;t<=1300;t+=3) db.Observe(P(0,t));
        db.Finish();
        var result=db.Read("").Rows.Single();
        Check(result.Seconds==600 && result.Sessions==2 && result.Rate==6,"two short lessons combined, gap excluded");
        for(int t=0;t<=600;t+=3) db.Observe(P(1,t,10000));
        db.Finish();
        Check(db.Read("").Rows.Single(r=>r.Device==P(1,0).Device).Rate==null,"no divide by zero");
    }
    using(var db=new LessonStore(FileFor("split")))
    {
        for(int t=0;t<=300;t+=3)
            db.Observe(P(0,t) with {Generation=t>=150?2:1});
        db.Finish();
        Check(db.Read("").Rows.Single() is {Sessions:2,Seconds:297},"generation break");
    }
    using(var db=new LessonStore(FileFor("fleet")))
    {
        for(int t=0;t<=7200;t+=3)
            for(int i=0;i<16;i++) db.Observe(P(i,t,120));
        db.Finish();
        var rows=db.Read("").Rows;
        Check(rows.Length==16 && rows.All(x=>x.Seconds==7200 && x.Rate==5),"16 devices x 120 simulated minutes");
    }
    using(var db=new LessonStore(FileFor("checkpoint")))
    {
        for(int t=0;t<=143;t+=3) db.Observe(P(0,t));
        Check(db.Read("").Rows.Single().Seconds==120,"durable 30 second checkpoint");
        // Simulate a process exiting without the final in-memory flush.
    }
    using(var db=new LessonStore(FileFor("checkpoint")))
    {
        Check(db.Read("").Rows.Single().Seconds==120,"restart from checkpoint");
        for(int t=200;t<=350;t+=3) db.Observe(P(0,t));
        db.Finish();
        Check(db.Read("").Rows.Single().Seconds==270,"new lesson invalidates previous cache");
    }
    var ledger=new LessonLedger(FileFor("worker"));
    long tick=Environment.TickCount64;
    for(int t=0;t<=600;t+=3) ledger.Record(P(0,t) with {Received=tick+t*1000});
    await ledger.StopAsync();
    Check(ledger.View.Rows.Single().Seconds==600,"queue drain on close");
    var damaged=FileFor("damaged");
    File.WriteAllText(damaged,"synthetic damaged file for test only");
    var broken=new LessonLedger(damaged);
    for(int i=0;i<100 && !broken.View.Message.Contains("오류");i++) await Task.Delay(30);
    await broken.StopAsync();
    Check(broken.View.Message.Contains("오류") && File.ReadAllText(damaged).StartsWith("synthetic"),"damage reported, original preserved");
    if(args.Length!=0)
    {
        if(args.Length!=2 || args[0]!="--soak-minutes" || !int.TryParse(args[1],out int minutes) || minutes is <1 or >130)
            throw new ArgumentException("--soak-minutes 1..130");
        var soak=new LessonLedger(FileFor("soak"));
        var watch=Stopwatch.StartNew();
        try
        {
            for(int t=0;t<=minutes*60;t+=3)
            {
                var delay=TimeSpan.FromSeconds(t)-watch.Elapsed;
                if(delay>TimeSpan.Zero) await Task.Delay(delay);
                for(int i=0;i<16;i++) soak.Record(P(i,t,120) with {Received=Environment.TickCount64});
                if(t%300==0) Console.WriteLine($"elapsed={watch.Elapsed} active={soak.View.Active} rows={soak.View.Rows.Length} private={Process.GetCurrentProcess().PrivateMemorySize64}");
            }
        }
        finally { await soak.StopAsync(); }
        using var reopened=new LessonStore(FileFor("soak"));
        var rows=reopened.Read("").Rows;
        Check(minutes<2 ? reopened.Read("").ShortCount==16 :
            rows.Length==16 && rows.All(x=>x.Seconds==minutes*60 && x.Drop==minutes/2 && x.Sessions==1),"real time synthetic soak");
    }
    Console.WriteLine($"TOTAL PASS {passed}");
}
finally { Directory.Delete(root,true); }
