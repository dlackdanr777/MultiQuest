using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private async System.Threading.Tasks.Task ShowCapacityGuide31Async()
    {
        if (IntegrationTestRuntime.IsEnabled || _isShuttingDown || !IsVisible ||
            WindowState == System.Windows.WindowState.Minimized) return;
        var panel = new System.Windows.Controls.StackPanel { Margin=new System.Windows.Thickness(24) };
        var guide = new System.Windows.Window {
            Owner=this, Title="MultiQuest · 수업 준비", ShowInTaskbar=false,
            WindowStartupLocation=System.Windows.WindowStartupLocation.CenterOwner,
            ResizeMode=System.Windows.ResizeMode.NoResize, Width=502, Height=396,
            Background=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(20,24,46)),
            Foreground=System.Windows.Media.Brushes.White, Content=panel
        };
        var heading=new System.Windows.Controls.TextBlock {
            Text="잠시만 기다려 주세요", FontSize=22, FontWeight=System.Windows.FontWeights.Bold,
            Foreground=System.Windows.Media.Brushes.Aquamarine };
        var bar=new System.Windows.Controls.ProgressBar { Height=5, IsIndeterminate=true,
            Margin=new System.Windows.Thickness(0,12,0,0) };
        var body=new System.Windows.Controls.TextBlock { FontSize=15,
            Margin=new System.Windows.Thickness(0,12,0,12), TextWrapping=System.Windows.TextWrapping.Wrap,
            Text="PC 부하와 네트워크 연결을 확인하고 있어요.\n창을 닫아도 확인은 계속됩니다." };
        var close=new System.Windows.Controls.Button { Content="닫기", Width=104, Height=36,
            Background=System.Windows.Media.Brushes.White, Foreground=System.Windows.Media.Brushes.Black,
            HorizontalAlignment=System.Windows.HorizontalAlignment.Right };
        close.Click+=(_,_)=>guide.Close();
        guide.PreviewKeyDown+=(_,e)=>{ if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;guide.Close();} };
        panel.Children.Add(heading); panel.Children.Add(bar); panel.Children.Add(body); panel.Children.Add(close);
        try
        {
            guide.Show();
            bool ok=false;
            try
            {
                await _initialProfileTask.WaitAsync(TimeSpan.FromSeconds(3));
                ok=_initialized30 && _guideMeasured31;
            }
            catch(Exception ex){ System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
            if(!guide.IsVisible || _isShuttingDown) return;
            bar.IsIndeterminate=false;
            bar.Visibility=System.Windows.Visibility.Collapsed;
            heading.Text=ok ? _estimate31 : "최대 대수 추정 보류";
            body.Text=(ok ? _basis31 + "\n" + _probe30 : "CPU 또는 네트워크 상태를 확인하지 못했어요.") +
                "\n\n960×540 · 10fps 기준 추정치입니다.\n실제 안정 대수는 연결 후 30초간 확인합니다.\n현장 시험은 예상치와 20대 중 작은 값 이내로 진행하세요.";
            close.Content="확인";
            await System.Threading.Tasks.Task.Delay(8000);
            if(guide.IsVisible && !guide.IsMouseOver && !_isShuttingDown) guide.Close();
        }
        catch(Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[CapacityGuide] "+ex.GetType().Name);
            if(guide.IsVisible && !_isShuttingDown) guide.Close();
        }
    }
    private long _priorAt31;
    private bool _guideMeasured31;
    private string _estimate31 = "최대 대수 추정 보류";
    private string _basis31 = "";
    private void Estimate31(StartupProfileProbe.Result result)
    {
        if (result.CpuPercent is not double cpu || !(cpu is >=0 and <=100) ||
            result.SpareMbps is not double spare || !double.IsFinite(spare) || spare < 0) return;
        // Planning assumptions, not a device benchmark. Leave headroom for bursts.
        int pc = (int)Math.Min(30, Math.Floor(Math.Max(0,65-cpu)*Environment.ProcessorCount/40.0));
        int net = (int)Math.Min(30, Math.Floor(spare/2.4));
        int count=Math.Min(pc,net);
        _guideMeasured31=true;
        _estimate31=count==0 ? "현재 미러링 여유 부족" : $"미러링 예상 최대 {count}대";
        _basis31=$"PC 기준 {pc}대 · 통신 기준 {net}대" +
            (result.MultipleLinks ? " (여러 연결 중 보수적 추정)" : "");
    }
    private readonly MirrorCapacity30 _capacity30 = new();
    private string _probe30 = "초기 측정 대기";
    private bool _initialized30;
    private readonly record struct Reading30(RtspTileViewModel Tile, int Session,
        long Pictures, long Lost, long Buffer, string? Host, long? Generation);
    private Dictionary<string,Reading30> _prior30 = new(StringComparer.OrdinalIgnoreCase);

    private void ShowStartupCapacity30(StartupProfileProbe.Result result)
    {
        _probe30 = result.Hint;
        Estimate31(result);
        _capacity30.Initialize(_guideMeasured31 ? result.CpuPercent : null, result.Profile == RtspOperationProfile.Stability,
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
            var current = new Dictionary<string,Reading30>(StringComparer.OrdinalIgnoreCase);
            int count=0, progressing=0;
            bool loss=false, idle=false;
            foreach (var row in Devices)
            {
                if (!row.IsConnected && row.Rtsp?.IsPlaying != true) continue;
                count++;
                if (row.HasIdleHint) { idle=true; continue; }
                if (row.LastAgentStatus is not { RtspClientCount:1, Interactive:true, DeviceIdle:false, MirrorDisplayState:2,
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
                line = stamp>0 && (!double.IsFinite(cpu) || cpu>=65)
                    ? "CPU 여유 재확인 중" : _estimate31;
            else if (count<=ClassroomScopeText.CommandLimit)
            {
                if (_capacity30.Stable==count && !idle)
                    line=$"{count}대 안정 확인 · 최근 30초";
                if (count>20) line+=" · 현장 20대 이내";
            }
            CapacityHint30.Text=line;
            string load=double.IsFinite(cpu)?$"{cpu:F0}%":"확인 중";
            CapacityHint30.ToolTip=$"시작 시 {_estimate31} · {_basis31}\n{_probe30}\n현재 CPU {load} · 영상 진행 {progressing}/{count}대\n" +
                "최대 30대 범위의 시작 시 추정값입니다. 링크 속도와 수업망의 실제 여유는 다릅니다.\n" +
                "30초 동안 표시 카운터, 수신, 손실, 버퍼링과 CPU를 확인합니다. 실제 움직임도 확인하세요.\n" +
                "안내만 제공하며 기기를 차단하거나 자동으로 추가하지 않습니다.";
        }
        catch (Exception error)
        {
            _prior30.Clear();
            _capacity30.Reset();
            CapacityHint30.Text="대수 판단 보류";
            CapacityHint30.ToolTip="영상을 직접 확인하세요.";
            System.Diagnostics.Debug.WriteLine("[Capacity30] " + error.GetType().Name);
        }
    }
}
