using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows.Threading;
using FieldButton = System.Windows.Controls.Button;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private void InstallFieldRecorder()
    {
        var button = new FieldButton {
            Content="시험 기록", ToolTip="전체 미러링 통계를 최대 20분간 기록합니다. 다시 누르면 종료합니다. 기록 중 우클릭으로 이상 시각을 남깁니다.",
            Style=BtnSearchDevice.Style
        };
        SecondaryTools.Children.Add(button);
        var timer=new DispatcherTimer(DispatcherPriority.Background, Dispatcher){Interval=TimeSpan.FromSeconds(1)};
        FieldRun? run=null;
        bool saving=false;
        var marks=new System.Windows.Controls.ContextMenu();
        foreach(string label in new[]{"픽셀 깨짐","화면 정지","절전 복귀","새로고침","일괄 실행","전체보기","일괄 종료"})
        {
            var mark=new System.Windows.Controls.MenuItem { Header=label };
            mark.Click+=(_,_)=>run?.Mark(label);
            marks.Items.Add(mark);
        }
        button.ContextMenuOpening+=(_,e)=>{ if (run==null) e.Handled=true; };
        button.ContextMenu=marks;
        async Task Finish(string reason)
        {
            if (run==null || saving) return;
            saving=true;
            timer.Stop();
            var finished=run;
            run=null;
            button.Content="저장 중";
            button.IsEnabled=false;
            try
            {
                string file=await finished.End(reason);
                if (!_isShuttingDown)
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe")
                        {UseShellExecute=false,Arguments="/select,\""+file+"\""}); }
                    catch(Exception ex) { Debug.WriteLine(ex.GetType().Name); }
                }
                if (!_isShuttingDown)
                    System.Windows.MessageBox.Show(this,
                        $"종료 사유 {reason} · 기록 {finished.Samples}회 · 대기열 누락 {finished.Drops}회\n{file}\n분석할 때 이 ZIP을 첨부하세요.",
                        "미러링 시험 기록");
            }
            catch(Exception ex)
            {
                if (!_isShuttingDown) System.Windows.MessageBox.Show(this,
                    "저장 실패 · 원본 폴더 확인\n"+finished.Folder+"\n"+ex.GetType().Name);
            }
            finally { saving=false; button.IsEnabled=true; button.Content="시험 기록"; }
        }
        async Task Tick()
        {
            if (run==null || saving) return;
            if (run.Failed) { await Finish("writer_error"); return; }
            if (run.Elapsed>=1200000) { await Finish("timer"); return; }
            try
            {
                run.Capture(this);
                button.Content=$"기록 종료 {TimeSpan.FromMilliseconds(run.Elapsed):mm\\:ss} · {run.LastCount}대";
            }
            catch(Exception ex) { await Finish("sample_error_"+ex.GetType().Name); }
        }
        timer.Tick+=async (_,_)=>await Tick();
        button.Click+=async (_,_)=>{
            if (_isShuttingDown || saving) return;
            if (run!=null) { await Finish("manual"); return; }
            run=new FieldRun();
            timer.Start();
            await Tick();
        };
        Closed+=async (_,_)=>await Finish("window_closed");
    }

    private sealed class FieldRun
    {
        internal readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MultiQuest Management","FieldRuns","MQ-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly DateTime started=DateTime.UtcNow;
        private readonly Channel<object> pipe=Channel.CreateBounded<object>(new BoundedChannelOptions(16)
            { SingleWriter=true,SingleReader=true,FullMode=BoundedChannelFullMode.Wait });
        private readonly Task writer;
        private readonly Dictionary<string,int> ids=new(StringComparer.OrdinalIgnoreCase);
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object,FieldKey> keys=new();
        private sealed record FieldKey(int Value);
        private int serial;
        private int Key(object row)=>keys.GetValue(row,_=>new FieldKey(++serial)).Value;
        internal int Drops, Samples, LastCount;
        private readonly List<object> marks=new();
        internal void Mark(string label)
        {
            if(marks.Count<1000)marks.Add(new {ms=Elapsed,label});
        }
        private readonly Dictionary<int,(int Session,long At,long Pic,long Bytes,long Lost)> last=new();
        internal bool Failed=>writer.IsFaulted;
        internal long Elapsed=>clock.ElapsedMilliseconds;
        internal FieldRun() { writer=Task.Run(Write); }

        internal void Capture(MainWindow window)
        {
            long ms=Elapsed, now=Environment.TickCount64;
            var utc=DateTime.UtcNow;
            long stamp=Interlocked.Read(ref window._cpuAt441);
            double load=window._lastCpuSample;
            double? cpu=stamp>0 && now-stamp is >=0 and <5000 && load is >=0 and <=100 ? load:null;
            var rows=new List<object>();
            var unique=window.Devices.Where(x=>!string.IsNullOrEmpty(x.AgentDeviceId))
                .GroupBy(x=>x.AgentDeviceId,StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()==1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var d in window.Devices)
            {
                var t=d.Rtsp;
                var s=d.LastAgentStatus;
                var diag=d.ConnectionDiagnostic.Snapshot;
                DateTimeOffset? polled=diag.LastStatusResponseUtc;
                double? age=polled.HasValue?(new DateTimeOffset(utc)-polled.Value).TotalMilliseconds:null;
                bool known=AgentIdentity.IsValidDeviceId(d.AgentDeviceId) && !d.HasIdentityConflict &&
                    unique.Contains(d.AgentDeviceId);
                string id=known?"id:"+d.AgentDeviceId:"row:"+Key(d);
                if (!ids.TryGetValue(id,out int num)) ids[id]=num=ids.Count+1;
                bool fresh=known && d.IsConnected && age is >=0 and <=9000 &&
                    s!=null && string.Equals(s.DeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase);
                if (!fresh) s=null;
                var c=s?.EncoderCadence;
                if (c?.Generation!=s?.StreamGeneration) c=null;
                JsonElement? adaptive=c?.Adaptive441;
                JsonElement? Metric(string k) => adaptive is JsonElement j &&
                    j.ValueKind==JsonValueKind.Object && j.TryGetProperty(k,out var val) ? val:null;
                long? Number(string k) => Metric(k) is JsonElement val &&
                    val.ValueKind==JsonValueKind.Number && val.TryGetInt64(out var n) ? n:null;
                bool? Flag(string k) => Metric(k)?.ValueKind switch {
                    JsonValueKind.True=>true,JsonValueKind.False=>false,_=>null
                };
                string? result=Metric("result412") is JsonElement code &&
                    code.ValueKind==JsonValueKind.String ? code.GetString():null;
                if (result is not ("applied" or "cancelled" or "preparing" or "rollback_error" or "idle"))
                    result=result==null?null:"other";
                window._samples441.TryGetValue(d,out var offer);
                if (!fresh || offer==null || offer.Sent<=0 || offer.Id!=d.AgentDeviceId ||
                    offer.Tile!=t || offer.Host!=d.AgentHost || offer.Session!=t?.PlayerSessionGeneration ||
                    offer.Generation!=s?.StreamGeneration) offer=null;
                var info=t==null?null:window._rtspQualityManager?.GetStreamInfo(t.StreamKey);
                long? videoMs=t!=null && t.StatisticsUpdatedUtc!=DateTime.MinValue ?
                    (long)(t.StatisticsUpdatedUtc-utc).TotalMilliseconds+ms:null;
                bool power=s?.PowerSampleValid==true && s.PowerSampleAgeMs is >=0 and <7000;
                bool paused=s!=null && ConnectionDiagnosticPolicy.IsManualStop(s);
                double? displayFps=null,rxMbps=null;
                long? lostDelta=null;
                long? intervalMs=null;
                if (t!=null && videoMs is long at && ms-at is >=0 and <3500)
                {
                    int key=Key(t);
                    long pic=t.DisplayedPictures, bytes=t.DemuxReadBytes, lost=t.LostPictures;
                    if (last.TryGetValue(key,out var prev) && prev.Session==t.PlayerSessionGeneration &&
                        at-prev.At is >=250 and <=3500 && pic>=prev.Pic && bytes>=prev.Bytes && lost>=prev.Lost)
                    {
                        long dt=at-prev.At;
                        intervalMs=dt;
                        if(t.DisplayMeter436) displayFps=Math.Round((pic-prev.Pic)*1000d/dt,3);
                        rxMbps=Math.Round((bytes-prev.Bytes)*0.008/dt,4);
                        lostDelta=lost-prev.Lost;
                    }
                    if (!last.TryGetValue(key,out var prior) || prior.Session!=t.PlayerSessionGeneration ||
                        Math.Abs(at-prior.At)>=250)
                        last[key]=(t.PlayerSessionGeneration,at,pic,bytes,lost);
                }
                rows.Add(new {
                    displayFps,rxMbps,lostDelta,intervalMs,
                    detail800=Flag("detail800"),build412=Flag("build412"), resize412=Flag("resize412"), enabled441=Flag("enabled"),
                    lease441=Flag("lease"), width412=Number("width412"), want412=Number("want412"),
                    switch412=Number("switch412"),error412=Number("error412"),result412=result,
                    duration412=Number("duration412"), target441=Number("target"),
                    lastAcceptedWidth=offer?.LastWidth,lastAcceptedLimit=offer?.Limit,
                    offerAgeMs=offer==null?(long?)null:now-offer.Sent,
                    alias=$"Q{num:00}", slot=d.DisplayNumber,known,connected=d.IsConnected,viewer=d.InViewer,
                    fresh,statusAgeMs=age, responseMs=fresh?(double?)diag.LastResponseMilliseconds:null,
                    idle=d.HasIdleHint, power, asleep=power && (!s!.Interactive || s.MirrorDisplayState==1 || s.DeviceIdle),
                    paused,gen=s?.StreamGeneration,frames=s?.EncodedFrameCount,frameAgeMs=s?.FrameAgeMs,
                    clients=s?.RtspClientCount, width=c?.Width??s?.StreamWidth,height=c?.Height??s?.StreamHeight,
                    targetFps=c?.TargetFps??s?.StreamFps,bitrate=c?.Bitrate??s?.StreamBitrate,
                    encoderFps=c?.OutputFps,pushMs=c?.LastPushMs,slow=c?.SlowPushes,timeouts=c?.WriteTimeouts,
                    writeAgeMs=c?.LiveWriteAgeMs,sync=c?.SyncFrames,
                    battery=s?.BatterySampleValid==true?(int?)s.Battery:null,
                    tempC=s?.Temperature/10.0,thermal=s?.ThermalStatusName is {Length:>0} ? (int?)s.ThermalStatus:null,
                    tile=t==null?0:Key(t),session=t?.PlayerSessionGeneration,playing=t?.IsPlaying,
                    frozen=t?.IsFrozen,receiving=t?.Receiving436,displaying=t?.DisplayRecent436,
                    meter=t?.DisplayMeter436,videoMs,bytes=t?.DemuxReadBytes,pictures=t?.DisplayedPictures,
                    decodedBlocks=t?.DecodedVideoBlocks,lost=t?.LostPictures,buffers=info?.BufferingCount,
                    cacheMs=t?.NetworkCaching,hwRequested=t?.HardwareDecodingRequested
                });
            }
            LastCount=rows.Count;
            if(pipe.Writer.TryWrite(new {ms,utc,cpu,rows})) Samples++; else Drops++;
        }

        private static readonly JsonSerializerOptions Json=new() {
            NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        private async Task Write()
        {
            Directory.CreateDirectory(Folder);
            using var output=new StreamWriter(Path.Combine(Folder,"samples.jsonl"),false,new UTF8Encoding(false)){AutoFlush=true};
            using var pc=new StreamWriter(Path.Combine(Folder,"pc.jsonl"),false,new UTF8Encoding(false)){AutoFlush=true};
            using var process=Process.GetCurrentProcess();
            long due=0;
            var gpu=new FieldGpu();
            await foreach(var item in pipe.Reader.ReadAllAsync())
            {
                output.WriteLine(JsonSerializer.Serialize(item,Json));
                long ms=Elapsed;
                if(ms<due)continue;
                due=ms+5000;
                process.Refresh();
                var nets=new List<object>();
                int errors=0;
                try
                {
                    foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if(nic.OperationalStatus!=OperationalStatus.Up ||
                           nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))continue;
                        try
                        {
                            var stat=nic.GetIPStatistics();
                            nets.Add(new {kind=nic.NetworkInterfaceType.ToString(),
                                index=nic.GetIPProperties().GetIPv4Properties()?.Index,link=nic.Speed,
                                rx=stat.BytesReceived,tx=stat.BytesSent,rxErrors=stat.IncomingPacketsWithErrors,
                                rxDrops=stat.IncomingPacketsDiscarded,txErrors=stat.OutgoingPacketsWithErrors});
                        }
                        catch(Exception){errors++;}
                    }
                }
                catch(Exception){errors++;}
                var usage=gpu.Read();
                int? threads=null,handles=null;
                try { threads=process.Threads.Count; handles=process.HandleCount; }
                catch(Exception) { errors++; }
                pc.WriteLine(JsonSerializer.Serialize(new {ms,threads,handles,cores=Environment.ProcessorCount,
                    managerCpuMs=process.TotalProcessorTime.TotalMilliseconds,privateBytes=process.PrivateMemorySize64,
                    workingSet=process.WorkingSet64,gpuBusy=usage.busy,gpuDecode=usage.decode,nets,errors,
                    costMs=Elapsed-ms},Json));
            }
        }

        internal async Task<string> End(string reason)
        {
            long end=Elapsed;
            pipe.Writer.TryComplete();
            await writer.ConfigureAwait(false);
            return await Task.Run(()=>{
                string file=Folder+".zip";
                File.WriteAllText(Path.Combine(Folder,"run.json"),JsonSerializer.Serialize(new {
                    format=1,started,endMs=end,reason,samples=Samples,dropped=Drops,marks,
                    manager=typeof(MainWindow).Assembly.ManifestModule.ModuleVersionId
                }));
                string[] files={"samples.jsonl","pc.jsonl","run.json"};
                using(var archive=ZipFile.Open(file+".tmp",ZipArchiveMode.Create))
                    foreach(string name in files)
                        archive.CreateEntryFromFile(Path.Combine(Folder,name),name,CompressionLevel.Fastest);
                using(var check=ZipFile.OpenRead(file+".tmp"))
                    foreach(string name in files)
                    {
                        using var stream=check.GetEntry(name)!.Open();
                        using var source=File.OpenRead(Path.Combine(Folder,name));
                        if (!System.Security.Cryptography.SHA256.HashData(stream).SequenceEqual(
                            System.Security.Cryptography.SHA256.HashData(source))) throw new IOException("Readback failed");
                    }
                File.Move(file+".tmp",file);
                return file;
            }).ConfigureAwait(false);
        }
    }

    private sealed class FieldGpu
    {
        private Dictionary<string,CounterSample> previous=new();
        internal (double? busy,double? decode) Read()
        {
            try
            {
                var category=new PerformanceCounterCategory("GPU Engine");
                var counters=category.ReadCategory()["Utilization Percentage"];
                if(counters==null) {previous.Clear();return (null,null);}
                var next=new Dictionary<string,CounterSample>();
                var engines=new Dictionary<string,double>();
                foreach(InstanceData item in counters.Values)
                {
                    string n=item.InstanceName;
                    int at=n.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                    if(at<0)continue;
                    next[n]=item.Sample;
                    if (!previous.TryGetValue(n,out var old)) continue;
                    double v=CounterSample.Calculate(old,item.Sample);
                    if(!double.IsFinite(v)||v<0)continue;
                    string engine=n[at..];
                    engines[engine]=Math.Min(100,engines.GetValueOrDefault(engine)+v);
                }
                previous=next;
                return (engines.Values.Select(v=>(double?)v).Max(),
                    engines.Where(p=>p.Key.Contains("VideoDecode",StringComparison.OrdinalIgnoreCase))
                        .Select(p=>(double?)p.Value).Max());
            }
            catch(Exception){previous.Clear();return (null,null);}
        }
    }
}
