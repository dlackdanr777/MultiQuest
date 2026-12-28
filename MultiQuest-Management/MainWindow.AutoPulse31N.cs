using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace MultiQuest_Management;

// Only minted by the local, supervised single-headset test. An unchanged OFF cannot spend another pulse.
internal sealed class AutoPulse31N
{
    private readonly long start;
    private long lastSample = -1;
    private long lastPulse = -1;
    private long firstOn = -1;
    private bool armed = true;
    internal int Count { get; private set; }
    internal int Limit { get; }
    internal bool Armed => armed;
    internal AutoPulse31N(long now, bool buttonTest=false)
    {
        start=now;
        Limit=buttonTest?1:4;
        armed=!buttonTest;
    }
    internal bool Expired(long now) => now < start || now-start >= 180000;
    internal bool Observe(long now, long sample, bool on, bool off)
    {
        if (Expired(now) || sample < 0 || sample <= lastSample || on == off) return false;
        lastSample=sample;
        if (on)
        {
            if (firstOn<0) firstOn=now;
            else if (now-firstOn>=1500) armed=true;
            return false;
        }
        firstOn=-1;
        if (!armed || Count>=Limit || (lastPulse>=0 && now-lastPulse<8000)) return false;
        Count++; lastPulse=now; armed=false;
        return true;
    }
}

public partial class MainWindow
{
#if MQ_FIELD_31K
    private AutoPulse31N? _pulseN;
    private SessionTarget31M? _boundN;
    private CancellationTokenSource? _cancelN;
    private string? _autoTextN;
    private static string? LabPhase31N(QuestAgentInfo? s)
    {
        if (s?.ClassroomDisplay is JsonElement cd && cd.ValueKind==JsonValueKind.Object &&
            cd.TryGetProperty("trial31N",out var t) && t.ValueKind==JsonValueKind.Object &&
            t.TryGetProperty("phase",out var v) && v.ValueKind==JsonValueKind.String)
            return v.GetString();
        return null;
    }
    private void ToggleAuto31N(bool buttonTest=false)
    {
        if (!_paused31P) { ShowMsg("먼저 화면 유지를 중지해 주세요."); return; }
        if (_pulseN!=null) { StopAuto31N("teacher"); return; }
        if (_isShuttingDown || Devices.Count!=1 || _classSession31M?.IsOpen==true ||
            ClassroomCommandsBlocked || IntegrationTestRuntime.IsEnabled)
        { ShowMsg("수업을 종료하고 시험할 기기 한 대만 등록해 주세요."); return; }
        var d=Devices.First();
        if (!AgentIdentity.IsValidDeviceId(d.AgentDeviceId) || d.HasIdentityNotice ||
            d.HasIdentityConflict || string.IsNullOrWhiteSpace(d.AgentHost) ||
            LabPhase31N(d.LastAgentStatus)!="idle")
        { ShowMsg("HF31N 시험판 한 대의 연결과 시험 준비 표시를 확인해 주세요."); return; }
        var target=new SessionTarget31M(d.AgentDeviceId!, d,d.AgentDeviceId,d.AgentHost,
            d.AgentStatusPort>0?d.AgentStatusPort:18080,d.ClassroomRevision,d.DisplayNumber);
        if (System.Windows.MessageBox.Show(this,
            buttonTest ? "화면이 켜진 상태에서 시작하세요. 상단에 ‘버튼을 눌러 주세요’가 뜨면 전원 버튼을 한 번 짧게 누르세요. 3분 동안 처음 확인한 화면 꺼짐에 한 번만 복귀를 요청해요. 주변 영상이 보일 수 있어요." :
            "이 기기의 화면이 꺼지면 다시 켤까요? 주변 영상이 보일 수 있어요.\n3분 동안 최대 4회 후 종료돼요. 전원 버튼 시험은 별도로 다시 시작하세요. 자동 기록을 오른쪽 클릭하면 중지할 수 있어요.\n헤드셋에서 화면 유지 시험을 시작하면 이 기능은 종료돼요.",
            "자동 화면 복귀 시험", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question,System.Windows.MessageBoxResult.No)!=System.Windows.MessageBoxResult.Yes) return;
        if (!target.Matches() || _isShuttingDown || _classSession31M?.IsOpen==true ||
            Devices.Count!=1 || !Devices.Contains(d)) return;
        _boundN=target;
        _cancelN=new CancellationTokenSource();
        _pulseN=new AutoPulse31N(Environment.TickCount64,buttonTest);
        _autoTextN="자동 복귀 시험 · 대기";
        _mark31K?.Invoke(buttonTest?"auto31n=start button":"auto31n=start");
        UpdateClassSessionButton31M();
    }
    private void StopAuto31N(string why)
    {
        if (_pulseN==null) return;
        _pulseN=null; _boundN=null; _autoTextN=null;
        _cancelN?.Cancel(); _cancelN?.Dispose(); _cancelN=null;
        _mark31K?.Invoke("auto31n=end "+why);
    }
    private async Task TickAuto31N()
    {
        var g=_pulseN;
        var target=_boundN;
        var cancel=_cancelN;
        if (g==null || target==null || cancel==null) return;
        long now=Environment.TickCount64;
        var d=target.Row; var s=d.LastAgentStatus;
        if (_isShuttingDown || g.Expired(now) || _classSession31M?.IsOpen==true ||
            Devices.Count!=1 || !Devices.Contains(d) || !target.Matches() || d.HasIdentityConflict || d.HasIdentityNotice)
        { StopAuto31N("expired_or_changed"); return; }
        if (g.Count>=g.Limit)
        {
            StopAuto31N("limit");
            UpdateClassSessionButton31M();
            return;
        }
        if (s==null || !d.IsConnected || !ClassroomTarget.Connected(d))
        { _autoTextN="자동 복귀 시험 · 연결 대기"; return; }
        if (LabPhase31N(s)!="idle" || ConnectionDiagnosticPolicy.IsManualStop(s) ||
            s.ThermalStatus is >=3 || s.ThermalHeadroom is <=0 ||
            !string.Equals(s.DeviceId,target.Id,StringComparison.OrdinalIgnoreCase))
        { StopAuto31N("trial_or_guard"); return; }
        DateTimeOffset? stamp=d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc;
        if (!stamp.HasValue || (DateTimeOffset.UtcNow-stamp.Value).TotalMilliseconds is <0 or >=7000 ||
            s.PowerSampleValid!=true || s.PowerSampleAgeMs is not (>=0 and <7000) ||
            !s.ReportedFields.Contains("interactive")) return;
        bool on=s.Interactive && !s.DeviceIdle && s.MirrorDisplayState==2;
        bool off=!s.Interactive && s.MirrorDisplayState==1 && CanDispatch31N(target);
        _autoTextN=g.Limit==1 ? (g.Armed?"버튼을 눌러 주세요":"화면 켜짐 확인 중") :
            $"자동 복귀 시험 · 요청 {g.Count}/{g.Limit}";
        if (!g.Observe(now,s.PowerSampleAtElapsedMs ?? -1,on,off)) return;
        _mark31K?.Invoke($"auto31n=sent n={g.Count}");
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var reply=await AgentApi.WakeScreenDetailedAsync(target.Host!,target.Port,
                keepAwake:false,budget.Token,target.Id!);
            if (_pulseN==g) _mark31K?.Invoke($"auto31n=reply accepted={reply.IsAcceptedSuccess}");
        }
        catch (Exception error)
        {
            if (_pulseN==g) _mark31K?.Invoke("auto31n=error "+error.GetType().Name);
        }
    }
#endif
}
