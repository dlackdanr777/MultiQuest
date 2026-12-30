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
    [System.Runtime.InteropServices.DllImport("shell32.dll", ExactSpelling=true)]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string Downloads31D()
    {
        Guid key=new("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr raw=IntPtr.Zero;
        try
        {
            int hr=SHGetKnownFolderPath(ref key,0,IntPtr.Zero,out raw);
            System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
            string? dir=System.Runtime.InteropServices.Marshal.PtrToStringUni(raw);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                throw new DirectoryNotFoundException("Downloads");
            return dir;
        }
        finally { if(raw!=IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeCoTaskMem(raw); }
    }

    private static bool FieldAuto31D()
    {
        try
        {
            var flag=Path.Combine(AppContext.BaseDirectory,"MQ-AutoRecord.until");
            if(!File.Exists(flag) || new FileInfo(flag).Length>64) return false;
            return long.TryParse(File.ReadAllText(flag).Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture,out var until) && until>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
        catch(Exception ex){ Debug.WriteLine("[AutoRecord] "+ex.GetType().Name); return false; }
    }

    private static string Publish31D(string source,string directory)
    {
        var file=Path.Combine(directory,"MultiQuest-Test-"+Path.GetFileName(source));
        var temp=file+"."+Guid.NewGuid().ToString("N")+".part";
        try
        {
            File.Copy(source,temp,false);
            using(var a=File.OpenRead(source))
            using(var b=File.OpenRead(temp))
                if(!System.Security.Cryptography.SHA256.HashData(a).SequenceEqual(
                    System.Security.Cryptography.SHA256.HashData(b))) throw new IOException("Download check");
            File.Move(temp,file,false);
            return file;
        }
        finally { try { File.Delete(temp); } catch(Exception e) { Debug.WriteLine(e.GetType().Name); } }
    }

    private Action<string>? _mark31K;
    private Func<Task>? _finishRecording31C;

    private async Task FlushRecorder31CAsync()
    {
        if (_finishRecording31C is not { } finish) return;
        try
        {
            await finish().WaitAsync(TimeSpan.FromSeconds(45));
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[Recorder] shutdown "+ex.GetType().Name);
            NoticeService31Z.Show(this,
                "기록 저장 완료를 확인하지 못했습니다. FieldRuns 폴더의 원본을 확인해 주세요.",
                "미러링 시험 기록");
        }
    }

    private void InstallFieldRecorder()
    {
        var button = new FieldButton {
            Content="시험 기록", ToolTip="전체 미러링 통계를 최대 20분간 기록합니다. 다시 누르면 종료합니다. 기록 중 우클릭으로 이상 시각을 남깁니다.",
            Style=BtnSearchDevice.Style
        };
#if DEBUG
        SecondaryTools.Children.Add(button);
#endif
        var timer=new DispatcherTimer(DispatcherPriority.Background, Dispatcher){Interval=TimeSpan.FromSeconds(1)};
        FieldRun? run=null;
        bool saving=false;
#if MQ_FIELD_31K
        bool automatic=true;
#else
        bool automatic=FieldAuto31D();
#endif
        if(!automatic)
        {
            button.Content="기록 꺼짐 · 시작";
            button.ToolTip="현재 자동 기록이 꺼져 있습니다. 클릭하면 최대 20분간 기록하고 다운로드에 저장합니다.";
        }
        if(automatic)
        {
            button.ToolTip="자동 기록 중 · 종료하면 다운로드 폴더에 진단 ZIP을 저장합니다. 화면·음성은 녹화하지 않습니다.";
            button.Content="자동 기록 준비 중";
        }
        var marks=new System.Windows.Controls.ContextMenu();
        foreach(string label in new[]{"픽셀 깨짐","화면 정지","절전 복귀","새로고침","일괄 실행","전체보기","일괄 종료"})
        {
            var mark=new System.Windows.Controls.MenuItem { Header=label };
            mark.Click+=(_,_)=>run?.Mark(label);
            marks.Items.Add(mark);
        }
#if MQ_FIELD_31K && DEBUG
        var autoTest = new System.Windows.Controls.MenuItem { Header="자동 화면 복귀 시험 · 3분" };
        autoTest.Click+=(_,_)=>{ if (run!=null && !saving) ToggleAuto31N(); };
        marks.Items.Add(autoTest);
        var buttonTrial = new System.Windows.Controls.MenuItem { Header="전원 버튼 복귀 시험 · 1회" };
        buttonTrial.Click+=(_,_)=>{ if (run!=null && !saving && _pulseN==null) ToggleAuto31N(true); };
        marks.Items.Add(buttonTrial);
        marks.Opened+=(_,_)=>buttonTrial.IsEnabled=_pulseN==null;
        marks.Opened+=(_,_)=>autoTest.Header=_pulseN==null?"자동 화면 복귀 시험 · 3분":"자동 화면 복귀 시험 중지";
#endif
        button.ContextMenuOpening+=(_,e)=>{ if (run==null) e.Handled=true; };
        button.ContextMenu=marks;
        _mark31K=label=>run?.Mark(label);
        // All callers are on the Dispatcher. Closing joins an in-flight manual/timer save.
        Task pending = Task.CompletedTask;
        Task Finish(string reason)
        {
            if (saving) return pending;
            if (run==null) return Task.CompletedTask;
            return pending=SaveOnce(reason);
        }
        async Task SaveOnce(string reason)
        {
            if (run==null || saving) return;
            saving=true;
#if MQ_FIELD_31K
            StopAuto31N("recorder");
#endif
            timer.Stop();
            var finished=run;
            run=null;
            button.Content="저장 중";
            button.IsEnabled=false;
            try
            {
                string file=await finished.End(reason);
                // Both modes publish the verified ZIP. The original always stays in FieldRuns.
                {
                    try
                    {
                        var exported=await Task.Run(()=>Publish31D(file,Downloads31D()));
                        Debug.WriteLine("[Field] "+Path.GetFileName(exported));
                    }
                    catch(Exception exportError)
                    {
                        NoticeService31Z.Show(this,
                            "다운로드에 복사하지 못했습니다. 백업 ZIP 위치\n"+file+"\n"+exportError.GetType().Name,
                            "미러링 시험 기록");
                    }
                    if (automatic) return;
                }
                if (!_isShuttingDown)
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe")
                        {UseShellExecute=false,Arguments="/select,\""+file+"\""}); }
                    catch(Exception ex) { Debug.WriteLine(ex.GetType().Name); }
                }
                if (!_isShuttingDown)
                    NoticeService31Z.Show(this,
                        $"종료 사유 {reason} · 기록 {finished.Samples}회 · 대기열 누락 {finished.Drops}회\n{file}\n분석할 때 이 ZIP을 첨부하세요.",
                        "미러링 시험 기록");
            }
            catch(Exception ex)
            {
                NoticeService31Z.Show(this,
                    "저장 실패 · 원본 폴더 확인\n"+finished.Folder+"\n"+ex.GetType().Name);
            }
            finally
            {
                saving=false;
                button.IsEnabled=true;
                if(automatic && !_isShuttingDown)
                {
                    automatic=false;
                    button.ToolTip="자동 기록 중단 · 누르면 수동 기록을 시작합니다.";
                    button.Content="기록 재시작";
                }
                else button.Content="기록 꺼짐 · 시작";
            }
        }
        async Task Tick()
        {
            if (run==null || saving) return;
            if (run.Failed) { await Finish("writer_error"); return; }
            if (!automatic && run.Elapsed>=1200000) { await Finish("timer"); return; }
            try
            {
                run.Capture(this);
                button.Content=automatic
                    ? ((run.Elapsed>8000 && !Volatile.Read(ref run.WatchReady31E)) ? (Volatile.Read(ref run.LocalReady31U) ? "로컬 백업 중 " : "기록 중 · 백업 확인 필요 ") : "자동 기록 중 ") + $"{run.Elapsed/60000:00}:{(run.Elapsed/1000)%60:00} · {run.LastCount}대"
                    : $"기록 종료 {TimeSpan.FromMilliseconds(run.Elapsed):mm\\:ss} · {run.LastCount}대";
            }
            catch(Exception ex) { await Finish("sample_error_"+ex.GetType().Name); }
        }
        timer.Tick+=async (_,_)=>await Tick();
#if DEBUG
        InstallLab31R(()=>run!=null && !saving && !run.Failed,
            ()=>run==null?"기록 꺼짐":$"표본 {run.Samples}  ·  누락 {run.Drops}  ·  기기 {run.LastCount}대",
            code=>run!=null && !saving && !run.Failed && run.MarkLab31R(code));
#endif
        bool started31K=false;
        async void StartAutomatic(object? sender,EventArgs e)
        {
            // Loaded is used even if the first render is delayed.
            if(_isShuttingDown || saving || run!=null) return;
            if(started31K) return;
            started31K=true;
            run=new FieldRun { Automatic31D=true };
            run.StartBackup31E();
            button.ToolTip="통계 기록 중 · 화면·음성 제외 · 종료 시 다운로드에 ZIP 저장 · 클릭하면 기록 종료";
            timer.Start();
            await Tick();
        }
        if(automatic)
        {
            if(IsLoaded) StartAutomatic(this,EventArgs.Empty);
            else Loaded+=(_,_)=>StartAutomatic(this,EventArgs.Empty);
        }
        button.Click+=async (_,_)=>{
            if(automatic)
            {
                if(run!=null && !saving && NoticeService31Z.Show(this,
                    "현재 기록을 저장하고 자동 기록을 끝낼까요? 다음 실행 때 다시 시작합니다.",
                    "시험 기록",System.Windows.MessageBoxButton.YesNo)==System.Windows.MessageBoxResult.Yes)
                    await Finish("operator");
                return;
            }
            if (_isShuttingDown || saving) return;
            if (run!=null) { await Finish("manual"); return; }
            run=new FieldRun();
            button.ToolTip="통계 기록 중 · 클릭하면 다운로드에 저장 · 우클릭으로 이상 시각 기록";
            timer.Start();
            await Tick();
        };
        _finishRecording31C=()=>Finish("window_closed");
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
        private void StartWatch31E()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string dest;
                try { dest=Downloads31D(); }
                catch { dest=Path.GetDirectoryName(Folder)!; }
                var psi=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Watch31E","MQWatch.exe"))
                    {UseShellExecute=false,CreateNoWindow=true};
                using var me=Process.GetCurrentProcess();
                psi.ArgumentList.Add(me.Id.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add(me.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add(Path.GetFileName(Folder));
                psi.ArgumentList.Add(dest);
                using var child=Process.Start(psi);
                if(child==null)throw new IOException("watch startup");
                if(dest!=Path.GetDirectoryName(Folder))
                    WatchPath31E=Path.Combine(dest,"MultiQuest-LIVE-"+Path.GetFileName(Folder),"watch.jsonl");
            }
            catch(Exception e){Debug.WriteLine("[Watch] "+e.GetType().Name);}
        }
        private string? WatchPath31E;
        internal bool WatchReady31E, LocalReady31U;
        internal void StartBackup31E()
        {
            StartWatch31E();
            _=Task.Run(async ()=>{
                long bytes=0, changed=-10000;
                LiveBackup31U? backup=null;
                while(!_endRequested31E)
                {
                    bool ready=false;
                    try
                    {
                        if(WatchPath31E!=null)
                        {
                            var f=new FileInfo(WatchPath31E);
                            if(f.Exists && f.Length>bytes){bytes=f.Length; changed=Elapsed;}
                            ready=Elapsed-changed<8000;
                        }
                    }
                    catch(Exception){ }
                    bool local=false;
                    if(!ready && Elapsed>=8000)
                    {
                        try
                        {
                            backup ??=new LiveBackup31U(Folder,Downloads31D());
                            local=backup.Sync(Elapsed);
                        }
                        catch(Exception ex){Debug.WriteLine("[31U backup] "+ex.GetType().Name);}
                    }
                    Volatile.Write(ref LocalReady31U,local);
                    Volatile.Write(ref WatchReady31E,ready);
                    await Task.Delay(2000).ConfigureAwait(false);
                }
            });
        }
        private volatile bool _endRequested31E;

        internal bool Automatic31D;
        internal int Drops, Samples, LastCount;
        private readonly List<object> marks=new();
        private int sentMarks31R;
#if DEBUG
        internal bool MarkLab31R(string label){
            if(marks.Count>=1000)return false;
            Mark(label);return true;
        }
#endif
        internal void Mark(string label)
        {
            if(marks.Count<1000)marks.Add(new {ms=Elapsed,label});
        }
        private readonly Dictionary<int,(int Session,long At,long Pic,long Bytes,long Lost)> last=new();
        internal bool Failed=>writer.IsFaulted;
        internal long Elapsed=>clock.ElapsedMilliseconds;
        internal FieldRun() : this(null) { }
        private FieldRun(string? isolatedFolder)
        {
            if (isolatedFolder != null) Folder=isolatedFolder;
            writer=Task.Run(Write);
        }

        internal void Capture(MainWindow window)
        {
            long ms=Elapsed, now=Environment.TickCount64;
            var utc=DateTime.UtcNow;
            long stamp=Interlocked.Read(ref window._cpuAt441);
            double load=window._lastCpuSample;
            double? cpu=stamp>0 && now-stamp is >=0 and <5000 && load is >=0 and <=100 ? load:null;
#if DEBUG
            var lab=window._lab31R==null ? null : new StringBuilder();
#endif
            var rows=new List<object>();
            var activeMeters = new HashSet<int>();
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
                bool fresh=StartupPolicy31U.FreshTelemetry(known,d.IsConnected,diag.ConsecutiveFailures,age) &&
                    s!=null && string.Equals(s.DeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase);
                if (!fresh) s=null;
                JsonElement? trial=null;
                if (s?.ClassroomDisplay is JsonElement cd && cd.ValueKind==JsonValueKind.Object &&
                    cd.TryGetProperty("trial31N", out var node) && node.ValueKind==JsonValueKind.Object)
                    trial=node;
                long? TNumber(string name) => trial is JsonElement j &&
                    j.TryGetProperty(name,out var n) && n.ValueKind==JsonValueKind.Number &&
                    n.TryGetInt64(out var number) ? number : null;
                string? TCode(string name) => trial is JsonElement j &&
                    j.TryGetProperty(name,out var n) && n.ValueKind==JsonValueKind.String ?
                    n.GetString() switch {
                        "idle" or "blocked" or "requested" or "release_requested" or "release_error" or
                        "storage_error" or "none" or "clock" or "timeout" or "manual" or "thermal" or
                        "screen_off" or "service" or "link" or "power" or "guard" or "viewer" or
                        "storage" or "denied" or "send_error" or "button" or "reopen" => n.GetString(),
                        _ => "unknown"
                    } : null;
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
                    activeMeters.Add(key);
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
                        at-prior.At>=250)
                        last[key]=(t.PlayerSessionGeneration,at,pic,bytes,lost);
                }
                JsonElement? hold=s?.ClassroomDisplay is JsonElement root31 && root31.ValueKind==JsonValueKind.Object &&
                    root31.TryGetProperty("auto31q",out var q31) && q31.ValueKind==JsonValueKind.Object ? q31:null;
                long? Counter(string name)=>hold is JsonElement h && h.TryGetProperty(name,out var x) &&
                    x.ValueKind==JsonValueKind.Number && x.TryGetInt64(out var n) && n>=0 ? n:null;
                string? stage=Phase31P(s);
#if DEBUG
                string show=stage switch {
                    "requested"=>"유지 요청", "wake_limit" or "release_requested_wake_limit"=>"깨우기 제한", "waking"=>"깨우는 중",
                    "local_stop"=>"직접 중지", "release_error"=>"해제 오류", "storage_error"=>"저장 오류",
                    "waiting"=>"대기", null=>fresh?"정보 없음":"응답 대기",
                    _ when stage.StartsWith("release_requested_")=>"해제 요청", _=>"유지 보류"
                };
                string screen=!power?"미확인":s?.Interactive==true && s.MirrorDisplayState!=1 && !s.DeviceIdle?"켜짐":"꺼짐·절전";
                lab?.AppendLine($"Q{num:00}  ·  #{d.DisplayNumber}    {show}    전원 {screen}    공유 {s?.StreamState ?? "—"}")
                   .AppendLine($"표시 {displayFps?.ToString("0.0") ?? "—"}회/초   수신 {rxMbps?.ToString("0.00") ?? "—"} Mbps   유지 {Counter("holds")?.ToString() ?? "—"}회   깨우기 {Counter("wakes")?.ToString() ?? "—"}회   남은 시간 {Counter("remaining")/1000}초");
#endif
                rows.Add(new {
                    reason31s=window._reason31S.TryGetValue(d,out var why31s)?why31s:null,
                    holdCount31R=Counter("holds"),wakeCount31R=Counter("wakes"),releaseCount31R=Counter("ends"),
                    holdAge31R=Counter("holdAge"),remaining31R=Counter("remaining"),
                    displayFps,displayEventsPerSecond=displayFps,uniqueVideoFps=(double?)null,
                    rxMbps,lostDelta,intervalMs,
                    detail800=Flag("detail800"),build412=Flag("build412"), resize412=Flag("resize412"), enabled441=Flag("enabled"),
                    lease441=Flag("lease"), width412=Number("width412"), want412=Number("want412"),
                    switch412=Number("switch412"),error412=Number("error412"),result412=result,
                    duration412=Number("duration412"), target441=Number("target"),
                    lastAcceptedWidth=offer?.LastWidth,lastAcceptedLimit=offer?.Limit,
                    offerAgeMs=offer==null?(long?)null:now-offer.Sent,
                    alias=$"Q{num:00}", auto31q=stage, slot=d.DisplayNumber,known,connected=d.IsConnected,viewer=d.InViewer,
                    fresh,statusAgeMs=age, responseMs=fresh?(double?)diag.LastResponseMilliseconds:null,
                    idle=d.HasIdleHint, power, asleep=power && (!s!.Interactive || s.MirrorDisplayState==1 || s.DeviceIdle),
                    startup31U=d.StartupResult31U,commandEpoch31U=Interlocked.Read(ref d.AppCommandEpoch),
                    stopAgeMs31U=Interlocked.Read(ref d.ContentStopTick31U)>0
                        ? System.Math.Max(0L,Environment.TickCount64-Interlocked.Read(ref d.ContentStopTick31U)) : -1L,
                    paused,gen=s?.StreamGeneration,frames=s?.EncodedFrameCount,frameAgeMs=s?.FrameAgeMs,
                    clients=s?.RtspClientCount, width=c?.Width??s?.StreamWidth,height=c?.Height??s?.StreamHeight,
                    targetFps=c?.TargetFps??s?.StreamFps,bitrate=c?.Bitrate??s?.StreamBitrate,
                    encoderFps=c?.OutputFps,pushMs=c?.LastPushMs,slow=c?.SlowPushes,timeouts=c?.WriteTimeouts,
                    writeAgeMs=c?.LiveWriteAgeMs,sync=c?.SyncFrames,
                    pollSequence31U=Interlocked.Read(ref d.LastAgentStatusSequence),
                    resultAt31U=diag.CollectedAtUtc,source31U=diag.StatusSource,
                    pollStage31U=d.PollStage31U,pollOutcome31U=d.PollOutcome31U,
                    pollEvent31U=Interlocked.Read(ref d.PollEvent31U),
                    statusCode31U=diag.Code,failures31U=diag.ConsecutiveFailures,latencyMs31U=diag.LastResponseMilliseconds,
                    trendSamples31U=StartupPolicy31U.TrendValue(s?.BatteryTrend,"sampleCount"),
                    trendDurationMs31U=StartupPolicy31U.TrendValue(s?.BatteryTrend,"durationMs"),
                    boundaryMs31U=StartupPolicy31U.TrendValue(s?.BatteryTrend,"estimatedTimeToBoundaryMs"),
                    recentOutput31U=t?.DisplayRecent436,managementReady31U=ClassroomTarget.Connected(d),
                    batteryAgeMs31U=s?.BatterySampleAgeMs,estimateWarning31U=d.HasBatteryWarning,
                    battery=s?.BatterySampleValid==true?(int?)s.Battery:null,
                    heat31Y=d.Heat31Y.State,
                    tempC=s?.Temperature/10.0,thermal=s?.ThermalStatusName is {Length:>0} ? (int?)s.ThermalStatus:null,
                    tile=t==null?0:Key(t),session=t?.PlayerSessionGeneration,playing=t?.IsPlaying,
                    trial31N=TNumber("id"), phase31N=TCode("phase"), reason31N=TCode("reason"),
                    elapsed31N=TNumber("elapsed"), pause31N=TNumber("pauseAt"),
                    display31N=s?.MirrorDisplayState, interactive31N=s?.Interactive,
                    dark31K=t?.DarkOutput, sourceFresh31K=d.HasFreshSource, verified31K=d.Wall.Video,
                    errorClass31U=s?.LastCaptureError switch {
                        null or "" => "noneReported",
                        "background_activity_start_blocked" => "permissionScreenBlocked",
                        "capture_first_frame_timeout" => "firstFrameTimeout",
                        _ => "other"
                    },
                    autoPlayer31Z=window.AutoSample31Z(d,now),
                    lastPass31Z=window.PassSample31Z(d),
                    issue31K=d.Issue31K, stream31K=s?.StreamState switch { "IDLE" => "IDLE", "RUNNING" => "RUNNING", "STOPPED" => "STOPPED", "FROZEN" => "FROZEN", "STARTING" => "STARTING", "ERROR" => "ERROR", _ => "unknown" }, capture31K=s?.CaptureServiceAlive,
                    frozen=t?.IsFrozen,receiving=t?.Receiving436,displaying=t?.DisplayRecent436,
                    meter=t?.DisplayMeter436,videoMs,bytes=t?.DemuxReadBytes,pictures=t?.DisplayedPictures,
                    decodedBlocks=t?.DecodedVideoBlocks,lost=t?.LostPictures,buffers=info?.BufferingCount,
                    cacheMs=t?.NetworkCaching,hwRequested=t?.HardwareDecodingRequested
                });
            }
            foreach (int stale in last.Keys.Where(k => !activeMeters.Contains(k)).ToArray())
                last.Remove(stale);
#if DEBUG
            window._latest31R=rows.Count==0?"연결된 기기를 기다리는 중":lab?.ToString() ?? "다음 표본 대기";
            window._stamp31R=Environment.TickCount64;
#endif
            LastCount=rows.Count;
            if(pipe.Writer.TryWrite(new {
                ms,utc,cpu,rows,
                marks31r=marks.Count>sentMarks31R ? marks.Skip(sentMarks31R).ToArray() : null,
                capacity=window._record31F,
                initialProbe=window._initial31F,
                classroom31M=window.ClassSessionSnapshot31M()
            })) {Samples++; sentMarks31R=marks.Count;} else Drops++;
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
            var gpu=new GpuSampler31T();
            long previousAt=-1;
            double previousCpu=0;
            await foreach(var item in pipe.Reader.ReadAllAsync())
            {
                output.WriteLine(JsonSerializer.Serialize(item,Json));
                long ms=Elapsed;
                if(ms<due)continue;
                due=ms+5000;
                process.Refresh();
                double cpuNow=process.TotalProcessorTime.TotalMilliseconds;
                double? normalized=previousAt<0?null:Hf31T.Cpu(cpuNow-previousCpu,ms-previousAt,Environment.ProcessorCount);
                previousAt=ms;
                previousCpu=cpuNow;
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
                    managerCpuMs=cpuNow,managerCpuPercent=normalized,privateBytes=process.PrivateMemorySize64,
                    workingSet=process.WorkingSet64,gpuBusy=usage.busy,gpuDecode=usage.decode,nets,errors,
                    costMs=Elapsed-ms},Json));
            }
        }

        private readonly object _endGate31C=new();
        private Task<string>? _endTask31C;
        internal Task<string> End(string reason)
        {
            lock (_endGate31C) return _endTask31C ??= EndOnce31C(reason);
        }

        private async Task<string> EndOnce31C(string reason)
        {
            _endRequested31E=true;
            long end=Elapsed;
            pipe.Writer.TryComplete();
            await writer.ConfigureAwait(false);
            return await Task.Run(()=>{
                string file=Folder+".zip";
                File.WriteAllText(Path.Combine(Folder,"run.json"),JsonSerializer.Serialize(new {
                    format=1,automatic=Automatic31D,started,endMs=end,reason,samples=Samples,dropped=Drops,marks,
                    manager=typeof(MainWindow).Assembly.ManifestModule.ModuleVersionId
                }));
                string[] files={"samples.jsonl","pc.jsonl","run.json"};
                if(Automatic31D && WatchPath31E!=null)
                {
                    try
                    {
                        using var trace=new FileStream(WatchPath31E,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                        using var reader=new StreamReader(trace);
                        using var log=new StreamWriter(Path.Combine(Folder,"watch.jsonl"),false,new UTF8Encoding(false));
                        long cutoff=trace.Length;
                        while(reader.ReadLine() is string line)
                        {
                            try { using var parsed=JsonDocument.Parse(line); log.WriteLine(line); }
                            catch(JsonException){ break; }
                            if(trace.Position>cutoff) break;
                        }
                        log.Flush();
                        if(log.BaseStream.Length>0)files=files.Append("watch.jsonl").ToArray();
                    }
                    catch(Exception ex){Debug.WriteLine("[WatchSnapshot] "+ex.GetType().Name);}
                }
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
}
