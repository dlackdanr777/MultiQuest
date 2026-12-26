using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace MultiQuest_Management;

internal sealed class Meter
{
    internal string Key="", Label="",Serial="";
    internal string AutoId="";
    internal Reading? Last;
    internal ProbeStats? Extra;
    internal FrameStats? LastXr;
    internal long Seen,ExtraAt,NextProbe,LastStamp=-1,LastUptime=-1;
    internal int Epoch;
    internal bool Busy,Lost;
    internal readonly List<Reading> Recent=new();
    internal readonly List<Reading> Auto=new();
}

internal sealed class PerfHub
{
    internal static readonly string Root=Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"MultiQuest Management","PerformanceV1");
    internal readonly Dictionary<string,Meter> Fleet=new(StringComparer.OrdinalIgnoreCase);
    internal Trial? Active;
    internal Trial? Latest;
    internal string Notice="";
    internal string Adb="";
    internal bool Keep=true,Enabled=true;
    internal int Low=20,ClassMinutes=40,LostSeconds=30;
    internal double? Heat;
    private readonly PerfProbe probe=new();
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    private CancellationTokenSource cancel=new();
    private Task writer=Task.CompletedTask;
    private long saveAt;
    private bool closing;
    internal long Revision;
    private int dispatch;
    internal PerfHub()
    {
        writer=Task.Run(RecoverAuto);
        timer.Tick+=Pulse;
        timer.Start();
    }
    private void RecoverAuto()
    {
        try
        {
            foreach(var pending in PerfCheckpoints.Read(Root))
            {
                try
                {
                    var trial=pending.Trial;
                    trial.State="복구";
                    PerfVersions.Append(trial);
                    PerfCheckpoints.Complete(pending);
                }
                catch(Exception ex)
                {
                    Notice="자동 기록 복구 실패 · "+ex.GetType().Name;
                }
            }
        }
        catch(Exception ex)
        {
            Notice="자동 기록 목록 복구 실패 · "+ex.GetType().Name;
        }
    }
    private void QueueWriter(Action work,string label)
    {
        var prior=writer;
        writer=Task.Run(async ()=>{
            try {await prior.ConfigureAwait(false);}
            catch(Exception ex){Notice="이전 저장 작업 실패 · "+ex.GetType().Name;}
            try {work();}
            catch(Exception ex){Notice=label+" · "+ex.GetType().Name;}
        });
    }
    internal void Begin(int minutes,string build,string route,string brightness,string render,long? bytes,string adb)
    {
        if (Active!=null || closing) return;
        cancel.Dispose();
        cancel=new();
        Adb=adb;
        Active=new(Guid.NewGuid().ToString("N"),DateTimeOffset.Now,minutes,build,route,brightness,render,
            bytes,adb.Length>0,15){StartMs=Environment.TickCount64};
        int slot=0;
        foreach(var m in Fleet.Values)
        {
            FinishAuto(m);m.Epoch++;m.Extra=null;m.LastXr=null;m.LastStamp=-1;
            m.NextProbe=Active.StartMs+slot++*550;
        }
        Notice="측정 중";
        saveAt=0;Revision++;
    }
    internal void End(string state="완료")
    {
        if (Active is not Trial t) return;
        cancel.Cancel();
        t.State=state;t.EndMs=Environment.TickCount64;
        foreach(var m in Fleet.Values)
        {
            if(t.Tracks.TryGetValue(m.Key,out var list) && list.Count>0)
            {
                if(!m.Lost && m.Last is Reading p && p.Ms>list[^1].Ms) list.Add(p);
                if(t.EndMs-list[^1].Ms>t.Interval*1500 || m.Lost)
                    list[^1]=list[^1] with {Gap="end_missing"};
            }
            m.Extra=null;m.LastXr=null;m.Epoch++;
        }
        Active=null;Latest=t;Notice=state+" · "+t.Tracks.Count+"대";Revision++;
        QueueSave(t);
    }
    private void FinishAuto(Meter m)
    {
        var copy=m.Auto.ToList();
        string id=m.AutoId;
        if(m.Auto.Count>0)
        {
            var record=new Trial(string.IsNullOrEmpty(id)?Guid.NewGuid().ToString("N"):id,
                m.Auto[0].Utc,0,"","","","",null,false,30)
                {State="완료",StartMs=m.Auto[0].Ms,EndMs=m.Auto[^1].Ms};
            record.Tracks[m.Key]=copy;
            QueueWriter(()=>{
                PerfVersions.Append(record);
                if(!string.IsNullOrEmpty(id))
                    File.Delete(PerfCheckpoints.PathFor(Root,id));
            },"버전 저장 실패");
        }
        else if(!string.IsNullOrEmpty(id))
        {
            QueueWriter(()=>{
                if(File.Exists(PerfCheckpoints.PathFor(Root,id)))
                    File.Delete(PerfCheckpoints.PathFor(Root,id));
            },"체크포인트 정리 실패");
        }
        m.Auto.Clear();m.AutoId="";
    }
    private void CheckpointAuto(Meter m)
    {
        if(m.Auto.Count==0)return;
        if(string.IsNullOrEmpty(m.AutoId))m.AutoId=Guid.NewGuid().ToString("N");
        var record=new Trial(m.AutoId,m.Auto[0].Utc,0,"","","","",null,false,30)
            {State="부분 기록",StartMs=m.Auto[0].Ms,EndMs=m.Auto[^1].Ms};
        record.Tracks[m.Key]=m.Auto.ToList();
        QueueWriter(()=>PerfCheckpoints.Write(Root,record),"자동 기록 체크포인트 실패");
    }
    internal void Disable()
    {
        foreach(var item in Fleet.Values) FinishAuto(item);
        Fleet.Clear();Revision++;
    }
    internal void Break(string? key)
    {
        if(string.IsNullOrEmpty(key) || !Fleet.TryGetValue(key,out var m) || m.Lost) return;
        FinishAuto(m);
        m.Lost=true;m.Epoch++;m.Extra=null;m.LastXr=null;m.Recent.Clear();Revision++;
        if(Active?.Tracks.TryGetValue(key.ToUpperInvariant(),out var a)==true && a.Count>0)
            a[^1]=a[^1] with {Gap="disconnect"};
    }
    private void Pulse(object? sender,EventArgs e)
    {
        long now=Environment.TickCount64;
        foreach(var m in Fleet.Values)
            if(!m.Lost && now-m.Seen>LostSeconds*1000L) Break(m.Key);
        if(Active is not Trial t)return;
        long target=(t.Minutes==0?720:t.Minutes)*60000L;
        if(now-t.StartMs>=target)
        {
            // Allow one poll to close the last real interval. Never invent an endpoint.
            bool waiting=now-t.StartMs<target+10000 && t.Tracks.Any(x=>
                Fleet.TryGetValue(x.Key,out var device) && !device.Lost &&
                device.Last!=null && device.Last.Ms-x.Value[0].Ms<target);
            if(!waiting){End();return;}
        }
        if(now>=saveAt && writer.IsCompleted){saveAt=now+30000;QueueSave(t);}
    }
    private async Task Collect(Meter m,string pkg,long uptime)
    {
        var ticket=m.Epoch;var token=cancel.Token;
        m.Busy=true;
        try
        {
            string serial=m.Serial, exe=Adb;
            await Task.Delay((dispatch++ % 16)*140,token);
            if(ticket!=m.Epoch)return;
            var value=await Task.Run(()=>probe.Read(exe,serial,pkg,uptime,token),token);
            if(ticket==m.Epoch && !token.IsCancellationRequested)
            {
                var previousPacket=m.LastXr;
                if(value.Xr is { } current && current.stamp==previousPacket?.stamp)
                    value=value with {Xr=null,Error="중복 XR 표본"};
                else if(value.Xr is { } next)
                {
                    if(previousPacket is {schema:3,seq:>0} && next.schema==3 &&
                        previousPacket.seq is int previous)
                    {
                        int delta=next.seq.GetValueOrDefault(previous)-previous-1;
                        if(delta>=0)next=next with {seqGap=delta};
                        else value=value with {Error="XR seq 재시작"};
                    }
                    value=value with {Xr=next};
                    m.LastXr=next;
                }
                m.Extra=value;m.ExtraAt=Environment.TickCount64;Revision++;
            }
        }
        catch(Exception e)
        {
            if(ticket==m.Epoch && !token.IsCancellationRequested)
            {m.Extra=new(Error:e.GetType().Name);m.ExtraAt=Environment.TickCount64;}
        }
        finally{m.Busy=false;}
    }
    internal void Observe(QuestAgentInfo s,bool mirror)
    {
        if(closing || !Enabled || !s.DeviceIdAvailable || !AgentIdentity.IsValidDeviceId(s.DeviceId)) return;
        long now=Environment.TickCount64;
        string key=s.DeviceId.ToUpperInvariant();
        if(!Fleet.TryGetValue(key,out var m))
        {
            if(Fleet.Count>=16)
            {
                var old=Fleet.Values.Where(x=>x.Lost).OrderBy(x=>x.Seen).FirstOrDefault();
                if(old==null) return;
                Fleet.Remove(old.Key);
            }
            Fleet[key]=m=new(){Key=key,NextProbe=now+Fleet.Count*500};
        }
        string label=s.DeviceNameSource=="custom" && !s.DeviceNameExplicitlyCleared?s.DeviceName?.Trim()??"":"";
        string serial=AgentIdentity.IsTrustedSerial(s.Serial)?s.Serial:"";
        string app="",version="";
        bool open=false;
        static string Text(JsonElement o,string name)=>o.TryGetProperty(name,out var v) &&
            v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
        if(s.LastApp is {ValueKind:JsonValueKind.Object} a &&
            a.TryGetProperty("appOpen",out var flag) && flag.ValueKind==JsonValueKind.True)
        {app=Text(a,"packageName");open=app.Length>0;}
        if(s.PerfPackage is {ValueKind:JsonValueKind.Object} p && Text(p,"pkg")==app &&
            p.TryGetProperty("code",out var code) && code.ValueKind==JsonValueKind.Number)
            version=Text(p,"version")+" ("+code.GetRawText()+")";
        long? since=s.LessonActiveSinceMs is {ValueKind:JsonValueKind.Number} l && l.TryGetInt64(out long start)?start:null;
        bool active=open && since>=0 && s.PowerSampleValid==true && s.PowerSampleAgeMs is >=0 and <=30000 &&
            s.Interactive && !s.DeviceIdle && s.ReportedFields.Contains("deviceIdle");
        if(s.DeviceUptimeMs<m.LastUptime) { Break(key);m.LastStamp=-1; }
        m.LastUptime=s.DeviceUptimeMs;
        bool change=m.Last?.App!=app || m.Last.AppStart!=since || m.Last.Active!=active ||
            m.Last.Mirror!=mirror || m.Serial!=serial || m.Lost;
        if(change || m.Last?.Version!=(version==""?null:version) || m.Last?.Generation!=s.StreamGeneration)
        {m.Epoch++;m.Extra=null;m.LastXr=null;m.Recent.Clear();}
        if(m.Label!=label || change)Revision++;
        m.Label=label;m.Seen=now;m.Serial=serial;m.Lost=false;
        if(Active?.Adb==true && active && serial.Length>0 && !m.Busy && now>=m.NextProbe)
        {m.NextProbe=now+9000;_=Collect(m,app,s.DeviceUptimeMs);}
        bool valid=s.ReportedFields.Contains("battery") && s.BatterySampleValid==true &&
            s.BatterySampleAgeMs is >=0 and <=30000 && s.Battery is >=0 and <=100 &&
            s.BatterySampleAtElapsedMs is >=0 && s.BatterySampleAtElapsedMs<=s.DeviceUptimeMs;
        bool? discharge=s.ExternalPower==true || s.IsCharging?false:
            s.ExternalPower==false && s.ReportedFields.Contains("isCharging") &&
            s.ChargingStatus=="Discharging"?true:null;
        string power=discharge==true?"방전":s.IsCharging?"충전":s.ExternalPower==true?"외부 전원":"미확인";
        var r=new Reading(now,DateTimeOffset.Now,app,version==""?null:version,valid?s.Battery:null,
            valid && s.Temperature>=0?s.Temperature/10d:null,discharge,power,
            s.ReportedFields.Contains("thermalStatus") && s.ThermalStatus is >=0 and <=6?s.ThermalStatus:null,
            mirror,active,now-m.ExtraAt<15000?m.Extra:null,valid?null:"sample_invalid",since,s.StreamGeneration,
            $"{s.StreamWidth}x{s.StreamHeight}/{s.StreamFps}/{s.StreamBitrate}");
        bool edge=change || m.Last?.Power!=power || m.Last?.Gap!=r.Gap || m.Last?.Generation!=r.Generation ||
            m.Last?.Version!=r.Version || m.Last?.Thermal!=r.Thermal;
        if(edge || m.Last?.Temp!=r.Temp || m.Last?.Battery!=r.Battery || m.Last?.Probe!=r.Probe) Revision++;
        if(!edge && valid && m.LastStamp==s.BatterySampleAtElapsedMs)return;
        if(m.Last?.Power!=power || m.Last?.Gap!=r.Gap)m.Recent.Clear();
        m.Last=r;
        m.LastStamp=s.BatterySampleAtElapsedMs??-1;
        if(edge || m.Recent.Count==0 || now-m.Recent[^1].Ms>=30000)
        {
            m.Recent.Add(r);if(m.Recent.Count>121)m.Recent.RemoveAt(0);Revision++;
        }
        if(m.Auto.Count>0)
        {
            var prev=m.Auto[^1];
            if(Active!=null || !active || !valid || discharge!=true || prev.App!=app ||
                prev.AppStart!=since || prev.Generation!=r.Generation || prev.Version!=r.Version ||
                prev.Mirror!=r.Mirror || prev.Stream!=r.Stream || now-prev.Ms>45000 ||
                r.Battery>prev.Battery || prev.Battery==100) FinishAuto(m);
        }
        if(Active==null && active && valid && discharge==true && r.Battery is >0 and <100 &&
           (m.Auto.Count==0 || now-m.Auto[^1].Ms>=30000))
        {
            m.Auto.Add(r);
            CheckpointAuto(m);
            if(now-m.Auto[0].Ms>=1800000){FinishAuto(m);m.Auto.Add(r);CheckpointAuto(m);}
        }
        if(Active is not Trial t) return;
        if(!t.Tracks.TryGetValue(key,out var samples))
        {
            if(t.Tracks.Count>=16)return;
            t.Tracks[key]=samples=new();
            if(now-t.StartMs>t.Interval*1500)r=r with {Gap="late_join"};
        }
        if(samples.Count>=4800){End("표본 한도");return;}
        if(samples.Count==0 || edge || now-samples[^1].Ms>=t.Interval*1000)
        {samples.Add(r);Revision++;}
    }
    private void QueueSave(Trial t)
    {
        var copy=t.Copy();
        QueueWriter(()=>{
            Directory.CreateDirectory(Root);
            string target=Path.Combine(Root,copy.Id+".json");
            string temporary=target+"."+Guid.NewGuid().ToString("N")+".partial";
            try
            {
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    JsonSerializer.Serialize(stream,copy);
                    stream.Flush(flushToDisk:true);
                }
                File.Move(temporary,target,true);
            }
            finally
            {
                if(File.Exists(temporary))File.Delete(temporary);
            }
            if(copy.State!="진행") PerfVersions.Append(copy);
            foreach(var old in new DirectoryInfo(Root).EnumerateFiles("*.json")
                .Where(f=>Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name),"N",out _))
                .OrderByDescending(f=>f.LastWriteTimeUtc).Skip(40)) old.Delete();
        },"저장 실패");
    }
    internal async Task CloseAsync()
    {
        closing=true;timer.Stop();End("앱 종료");cancel.Cancel();
        foreach(var m in Fleet.Values)FinishAuto(m);
        await Task.WhenAny(writer,Task.Delay(3000));
    }
}
