using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private W.Window? _guide31F;
    private Action? _paint31F;
    private bool _busy31F, _started31F;
    private Task? _pending31F;
    private double? _lastSystem31F;
    private long _due31F, _last31F;
    private string _initial31F="초기 측정 중", _hosts31F="";
    private string _estimate31="PC와 네트워크 확인 중", _detail31F="잠시만 기다려 주세요.";
    private object? _record31F;
    private readonly CancellationTokenSource _stop31F=new();
    private int _pass31F;
    private bool _manual31F, _high31F;
    private string _cause31F="";
    private static string Percent31F(double? n)=>n.HasValue?$"{n.Value:F0}%":"미확인";
    private double? Recent31F()
    {
        long age=Environment.TickCount64-Interlocked.Read(ref _cpuAt441);
        float value=_lastCpuSample;
        return age is >=0 and <5000 && value is >=0 and <=100 ? value : null;
    }
    private string[] Hosts31F()=>Devices.Where(x=>x.IsConnected||x.Rtsp?.IsPlaying==true)
        .Select(x=>x.AgentHost??"").OrderBy(x=>x,StringComparer.Ordinal).ToArray();

    private async Task ShowCapacityGuide31Async()
    {
        if(IntegrationTestRuntime.IsEnabled || _isShuttingDown) return;
        _started31F=true;
        Closed+=(_,_)=>_stop31F.Cancel();
        if(IsVisible && WindowState!=W.WindowState.Minimized) Open31F();
        await Measure31F();
    }

    private void CapacityClick31F(object sender,W.RoutedEventArgs e)
    {
        if(!_started31F || _isShuttingDown) return;
        _manual31F=true;
        Open31F();
        _=Measure31F();
    }

    private void Open31F()
    {
        if(_guide31F is {IsVisible:true} old){old.Activate();return;}
        try
        {
            var panel=new C.StackPanel{Margin=new W.Thickness(22)};
            var win=new W.Window{Owner=this,Title="MultiQuest · 수업 준비",ShowInTaskbar=false,
                WindowStyle=W.WindowStyle.None,ResizeMode=W.ResizeMode.NoResize,Width=462,
                SizeToContent=W.SizeToContent.Height,WindowStartupLocation=W.WindowStartupLocation.CenterOwner,
                Background=new M.SolidColorBrush(M.Color.FromRgb(22,26,48)),Foreground=M.Brushes.White,
                Content=new C.Border{BorderBrush=M.Brushes.SlateGray,BorderThickness=new W.Thickness(1)}};
            C.TextBlock Label(string s,int size,M.Brush brush)
            {
                var t=new C.TextBlock{Text=s,FontSize=size,Foreground=brush,TextWrapping=W.TextWrapping.Wrap,
                    Margin=new W.Thickness(0,0,0,12)};
                panel.Children.Add(t); return t;
            }
            var frame31H=(C.Border)win.Content;
            var outer31H=new C.DockPanel();
            var close31H=new C.Button{Style=(W.Style)FindResource("Close31H"),ToolTip="창 닫기"};
            W.Automation.AutomationProperties.SetName(close31H,"창 닫기");
            close31H.Click+=(_,_)=>win.Close();
            var caption31H=new C.ContentControl{Style=(W.Style)FindResource("CompactBar31H"),Tag="수업 준비",Content=close31H};
            C.DockPanel.SetDock(caption31H,C.Dock.Top);
            outer31H.Children.Add(caption31H);
            outer31H.Children.Add(panel);
            frame31H.Child=outer31H;
            W.Shell.WindowChrome.SetWindowChrome(win,new W.Shell.WindowChrome{
                CaptionHeight=40,ResizeBorderThickness=new W.Thickness(0),GlassFrameThickness=new W.Thickness(0),
                CornerRadius=new W.CornerRadius(0),UseAeroCaptionButtons=false});
            var title=Label("",21,M.Brushes.Aquamarine); title.FontWeight=W.FontWeights.Bold;
            var bar=new C.ProgressBar{Height=4,Margin=new W.Thickness(0,0,0,12)};
            panel.Children.Add(bar);
            var detail=Label("",15,M.Brushes.White);
            Label("960×540 · 10 fps 기준 예상치입니다. 실제 영상은 연결 후 30초간 확인해요. 한 번에 최대 20대까지 연결할 수 있어요.",13,M.Brushes.LightSteelBlue);
            var actions=new C.StackPanel{Orientation=C.Orientation.Horizontal,HorizontalAlignment=W.HorizontalAlignment.Right};
            panel.Children.Add(actions);
            var retry=new C.Button{Content="다시 측정",Style=(W.Style)FindResource("Desk"),MinWidth=100};
            var done=new C.Button{Content="확인",Style=(W.Style)FindResource("Desk"),MinWidth=90,
                Background=new M.SolidColorBrush(M.Color.FromRgb(104,90,247))};
            actions.Children.Add(retry); actions.Children.Add(done);
            retry.Click+=async (_,_)=>{_manual31F=true; await Measure31F();};
            done.Click+=(_,_)=>win.Close();
            win.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;win.Close();}};
            win.Closed+=(_,_)=>{_guide31F=null;_paint31F=null;};
            _guide31F=win;
            _paint31F=()=>{
                bool loading=_busy31F||_pass31F==0;
                bar.Visibility=loading?W.Visibility.Visible:W.Visibility.Collapsed;
                bar.IsIndeterminate=loading;
                title.Text=loading?"잠시만 기다려 주세요":_estimate31;
                detail.Text=loading?"PC 부하와 연결 경로를 확인하고 있어요.\n창을 닫아도 측정은 계속됩니다.":_detail31F;
                retry.IsEnabled=!loading;
                done.Content=loading?"닫기":"확인";
                if(win.IsVisible && WindowState!=W.WindowState.Minimized)
                {
                    win.UpdateLayout();
                    win.Left=Left+(ActualWidth-win.ActualWidth)/2;
                    win.Top=Top+Math.Max(0,(ActualHeight-win.ActualHeight)/2);
                }
            };
            _paint31F();
            win.Show();
            if(!_manual31F) _=Dismiss31F(win);
        }
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);_guide31F=null;_paint31F=null;}
    }

    private async Task Dismiss31F(W.Window win)
    {
        for(int i=0;i<18 && win.IsVisible && !_manual31F;i++)
        {
            await Task.Delay(1000);
            if(i>=7 && Environment.TickCount64-_last31F>=4500 && win.IsVisible && !_manual31F && !_busy31F && !win.IsMouseOver)
            {win.Close();return;}
        }
    }

    private async Task Measure31F()
    {
        if(_busy31F || _isShuttingDown || !_started31F || _pending31F is {IsCompleted:false}) return;
        _busy31F=true;
        int pass=++_pass31F;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        string error="";
        CapacityProbe31F.Sample? sample=null;
        int count=0;
        bool active=false;
        try
        {
            _paint31F?.Invoke();
            var hosts=Hosts31F();
            count=hosts.Length;
            active=Devices.Count(x=>x.IsConnected && x.LiveEvidence31K && !x.HasIdleHint && x.Rtsp is {IsPlaying:true,IsFrozen:false} t && t.Receiving436 && t.DisplayRecent436)==count;
            _hosts31F=string.Join("|",hosts);
            using var tokenSource=CancellationTokenSource.CreateLinkedTokenSource(_stop31F.Token);
            tokenSource.CancelAfter(8000);
            var token=tokenSource.Token;
            var job=Task.Run(()=>CapacityProbe31F.Measure(hosts,Recent31F,token),token);
            _pending31F=job;
            try {sample=await job.WaitAsync(token);}
            catch(OperationCanceledException)
            {
                if(!job.IsCompleted) _=job.ContinueWith(t=>{_=t.Exception;},TaskScheduler.Default);
                error="측정 시간 초과";
            }
            active=active && Devices.Count(x=>x.IsConnected && x.LiveEvidence31K && !x.HasIdleHint && x.Rtsp is {IsPlaying:true,IsFrozen:false} t && t.Receiving436 && t.DisplayRecent436)==count;
            if(!hosts.SequenceEqual(Hosts31F())){sample=null;error="기기 구성이 바뀌었어요";}
        }
        catch(Exception ex){error="측정 오류 · "+ex.GetType().Name;}
        finally{_busy31F=false;}
        if(_isShuttingDown || _stop31F.IsCancellationRequested) return;
        _last31F=Environment.TickCount64;
        double? cpu=sample?.Cpu??Recent31F();
        _lastSystem31F=cpu;
        double? spare=sample?.Spare;
        int? pc=cpu is double c?Math.Clamp(count+(int)Math.Floor((65-c)*Environment.ProcessorCount/40.0),0,Hf31T.MaxDevices):null;
        int? net=spare is double s?Math.Clamp(count+(int)Math.Floor(s/2.4),0,Hf31T.MaxDevices):null;
        int? total=pc.HasValue&&net.HasValue?Math.Min(pc.Value,net.Value):null;
        if(!active && count>0){total=null;pc=null;net=null;if(error=="")error="절전 또는 영상 대기 · 대수 추정 보류";}
        bool high=cpu>=65 || (count>=16 && cpu>=55);
        if(high) total=null;
        _high31F=high;
        if(error=="" && spare==null) error=sample?.Network??"통신 미확인";
        if(cpu==null) error=(error==""?"":error+" · ")+"CPU 측정 불가";
        _estimate31=high?"CPU 부하 높음 · 추가 연결 보류":total==null?"최대 대수 추정 보류":
            total==0?"현재 미러링 여유 부족":count>0?$"{count}대 연결 · 부하 기준 예상 {total}대":$"미러링 예상 최대 {total}대";
        string Limit(int? n)=>n.HasValue?$"{n}대":"미확인";
        string next=high?"다른 작업의 부하가 줄면 다시 확인해요.":total==null?"자동으로 다시 확인해요.":total<=count?"추가 연결을 잠시 보류하세요.":
            count>0?"영상 진행과 손실 여부는 상단에서 확인하세요.":$"현재 권장 대수는 {Math.Min(Hf31T.MaxDevices,total.Value)}대예요.";
        _detail31F=$"PC 전체 {Percent31F(cpu)} · MultiQuest {Percent31F(sample?.Manager)}\n"+
            $"PC 기준 {Limit(pc)} · 통신 기준 {Limit(net)}\n{(error!=""?error:sample?.Network)}\n{next}";
        _record31F=new {pass,active,at=DateTime.UtcNow,durationMs=watch.ElapsedMilliseconds,count,cpu,managerCpu=sample?.Manager,
            samples=sample?.Samples,source=sample?.Source,network=sample?.Network,spare,pc,net,total,high,error};
        _due31F=_last31F+(total==null||high?(pass<=2?5000:20000):30000);
        if(count==0 && CapacityHint30!=null) CapacityHint30.Text=_estimate31;
        if(CapacityInfo31F!=null) CapacityInfo31F.Text=_estimate31+"\n"+_detail31F+"\n초기 프로필 · "+_initial31F;
        try{_paint31F?.Invoke();}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
    }
    private readonly MirrorCapacity30 _capacity30 = new();
    private bool _initialized30;
    private readonly record struct Reading30(RtspTileViewModel Tile, int Session,
        long Pictures, long Lost, long Buffer, string? Host, long? Generation);
    private Dictionary<string,Reading30> _prior30 = new(StringComparer.OrdinalIgnoreCase);
    private long _priorAt31;

    private void ShowStartupCapacity30(StartupProfileProbe.Result result)
    {
        _initial31F = result.Hint+_cause31F;
        _capacity30.Initialize(result.CpuPercent, result.Profile == RtspOperationProfile.Stability,
            result.Profile == RtspOperationProfile.Quality);
        _initialized30 = true;
        UpdateCapacity30();
    }

    private void UpdateCapacity30()
    {
        if (!_initialized30 || _isShuttingDown || CapacityHint30 == null) return;
        try
        {
            long now = Environment.TickCount64;
            long stamp = Interlocked.Read(ref _cpuAt441);
            double cpu = stamp > 0 && now-stamp is >= 0 and < 5000 ? _lastCpuSample : double.NaN;
            bool needRefresh=!double.IsFinite(cpu) && _lastSystem31F.HasValue;
            if(!double.IsFinite(cpu) && _last31F>0 && now-_last31F<12000 && _lastSystem31F is double recent) cpu=recent;
            if(_started31F && !_busy31F && (needRefresh || now>=_due31F || _hosts31F!=string.Join("|",Hosts31F())))
                _=Measure31F();
            var current = new Dictionary<string,Reading30>(StringComparer.OrdinalIgnoreCase);
            int count=0, progressing=0;
            bool loss=false, idle=false;
            foreach (var row in Devices)
            {
                if (!row.IsConnected && row.Rtsp?.IsPlaying != true) continue;
                count++;
                if (row.HasIdleHint) { idle=true; continue; }
                if (!row.LiveEvidence31K || row.LastAgentStatus is not { RtspClientCount:1, Interactive:true, DeviceIdle:false, MirrorDisplayState:2,
                    PowerSampleValid:true, PowerSampleAgeMs: >=0 and <7000, StreamGeneration: >0 } ||
                    !row.IsConnected || !row.HasFreshSource || row.HasIdentityNotice || row.HasIdentityConflict ||
                    row.AgentDeviceId is not string id || !AgentIdentity.IsValidDeviceId(id) ||
                    row.Rtsp is not { IsPlaying:true, IsFrozen:false } tile ||
                    !tile.DisplayMeter436 || !tile.Receiving436 || !tile.DisplayRecent436) continue;
                var info = _rtspQualityManager?.GetStreamInfo(tile.StreamKey);
                if (info == null || tile.LostPictures < 0 || info.BufferingCount < 0) continue;
                var sample = new Reading30(tile,tile.PlayerSessionGeneration,tile.DisplayedPictures,
                    tile.LostPictures,info.BufferingCount,row.AgentHost,row.LastAgentStatus?.StreamGeneration);
                if (!current.TryAdd(id,sample) || !_prior30.TryGetValue(id,out var old) ||
                    sample.Tile != old.Tile || sample.Session != old.Session ||
                    sample.Host != old.Host || sample.Generation != old.Generation) continue;
                if (sample.Lost > old.Lost || sample.Buffer > old.Buffer) loss=true;
                if (old.Pictures >= 0 && sample.Pictures - old.Pictures >= Math.Ceiling((now-_priorAt31)*0.005) && now>_priorAt31 && sample.Lost == old.Lost &&
                    sample.Buffer == old.Buffer) progressing++;
            }
            _prior30=current; _priorAt31=now;
            string line = _capacity30.Observe(now,count,cpu,progressing==count,loss,ClassroomScopeText.CommandLimit);
            if (idle && count<=ClassroomScopeText.CommandLimit)
                line = $"{count}대 연결 · 절전 포함, 추가 판단 보류";
            if (count==0)
                line = _hosts31F!=""?"연결 상태 재확인 중":_estimate31;
            else if (count<=ClassroomScopeText.CommandLimit)
            {
                if (_capacity30.Stable==count && !idle && progressing==count && !loss)
                    line=$"{count}대 영상 진행 · 30초간 초당 5회 이상 표시";
                if((_record31F!=null && _hosts31F==string.Join("|",Hosts31F()) && _high31F) && !idle) line=$"{count}대 연결 · CPU 부하 확인";

            }
            if (!Hf31T.CanAdd(Devices.Count))
                line += " · 목록 20대 가득 참";
            CapacityHint30.Text=line;
            string load=double.IsFinite(cpu)?$"{cpu:F0}%":"확인 중";
            CapacityInfo31F.Text=$"{_estimate31}\n{_detail31F}\n최근 PC CPU {load} · 영상 진행 {progressing}/{count}대\n"+
                $"초기 프로필 · {_initial31F}\n30초 확인은 구간별 초당 평균 5회 이상 표시과 손실·버퍼링 기준입니다. 목표 10fps와 실제 화면 움직임은 별도로 확인하세요.";
        }
        catch (Exception error)
        {
            _prior30.Clear();
            _capacity30.Reset();
            CapacityHint30.Text="대수 판단 보류";
            CapacityInfo31F.Text="영상을 직접 확인하세요.";
            System.Diagnostics.Debug.WriteLine("[Capacity30] " + error.GetType().Name);
        }
    }
}
