using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using MessageBox= MultiQuest_Management.NoticeService31Z;
using Item31Z=System.Windows.Controls.MenuItem;

namespace MultiQuest_Management;

public partial class DeviceWindow
{
    private async void DeviceDiagnose31Z(object sender, RoutedEventArgs e)
    {
        if (CanUseDetail() && !_isRefreshing)
            await _mainWindow.Repair31ZAsync(this,CurrentDevice,"diagnose",_lifetimeCts.Token);
    }

    private void OpenRepair31Z(object sender, RoutedEventArgs e)
    {
        if (!CanUseDetail() || sender is not System.Windows.Controls.Button b || b.ContextMenu is not {} menu) return;
        menu.PlacementTarget=b;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }

    private async void DeviceRepair31Z(object sender, RoutedEventArgs e)
    {
        if (CanUseDetail() && !_isRefreshing && sender is Item31Z item && ReferenceEquals(item.CommandParameter,CurrentDevice))
            await _mainWindow.Repair31ZAsync(this,CurrentDevice,item.Tag as string,_lifetimeCts.Token);
    }
}

public partial class MainWindow
{
    private readonly CancellationTokenSource _repairLifetime31Z=new();
    private readonly HashSet<string> _repairBusy31Z=new(StringComparer.OrdinalIgnoreCase);

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Device, PassTrace31Z> _passTrace31Z = new();

    private sealed class PassTrace31Z
    {
        internal object? Latest;
        internal string DeviceId = "";
        internal string Host = "";
    }

    private object? PassSample31Z(Device device) =>
        _passTrace31Z.TryGetValue(device, out var trace) &&
        trace.DeviceId == device.AgentDeviceId && trace.Host == device.AgentHost
            ? Volatile.Read(ref trace.Latest) : null;

    private async void RepairClick31Z(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag as string=="diagnose" && b.CommandParameter is Device row)
            await Repair31ZAsync(this,row,"diagnose",CancellationToken.None);
        else if (sender is Item31Z item && item.CommandParameter is Device d)
            await Repair31ZAsync(this,d,item.Tag as string,CancellationToken.None);
    }

    internal async Task Repair31ZAsync(
        Window owner,
        Device d,
        string? action,
        CancellationToken lifetime,
        Action<Reality31Z>? observe=null,
        string? expectedPackage=null,
        Action<BackgroundEvidence31Z>? observeBackground=null)
    {
        if (_isShuttingDown || !owner.IsVisible || !Devices.Contains(d) ||
            action is not ("diagnose" or "menu" or "freeze" or "black" or "link" or "real" or "virtual" or "query" or "connect" or "launch" or "stop")) return;
        bool silent=action is "query" or "connect" or "stop" or "launch";
        string id=d.AgentDeviceId;
        string caption=d.ClassroomLabel+" · 이 기기 문제 해결";
        bool showChecks=action=="diagnose";
        var menuSeen=Overlay31Z.Unknown;
        var realitySeen=Reality31Z.Unknown;
        bool finished=false;
        void Tell(string message)
        {
            if (!silent && !_isShuttingDown && !lifetime.IsCancellationRequested && owner.IsVisible)
            {
                if(!showChecks){MessageBox.Show(owner,message,caption);return;}
                bool video=d.IsConnected && !d.HasIdentityNotice && !d.HasIdentityConflict && d.HasFreshSource &&
                    d.Rtsp is { IsPlaying:true, IsFrozen:false, DisplayRecent436:true } && !IsSuspect31Z(d);
                var menu=finished?menuSeen:Overlay31Z.Unknown;
                string ui=menu switch {
                    Overlay31Z.Hidden or Overlay31Z.AppHidden=>"닫힘",
                    Overlay31Z.Desktop or Overlay31Z.App=>"열림",
                    Overlay31Z.EndPanel=>"프로그램 종료창",
                    _=>"미확인"};
                string pass=menu is Overlay31Z.App or Overlay31Z.AppHidden?"수업 앱 실행 중":
                    !finished?"미확인":realitySeen switch {
                        Reality31Z.On=>"켜짐",Reality31Z.Off=>"꺼짐",_=>"미확인"};
                MessageBox.Show(owner,message,caption,checks:new[]{video?"최근 영상 수신":"확인 필요",ui,pass});
            }
        }
        long epoch=Interlocked.Read(ref d.AppCommandEpoch);
        bool Ready()=> !_isShuttingDown && !_repairLifetime31Z.IsCancellationRequested && !ClassroomCommandsBlocked && !IntegrationTestRuntime.IsEnabled &&
            !ViewerBusy31V && !d.HasIdentityNotice && !d.HasIdentityConflict &&
            !lifetime.IsCancellationRequested && owner.IsVisible && AllowsDetail(d) &&
            (owner is not DeviceWindow v || (v.IdentityUnchanged && ReferenceEquals(v.CurrentDevice,d))) &&
            Interlocked.Read(ref d.AppCommandEpoch)==epoch &&
            string.Equals(id,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase) &&
            Devices.Count(x=>string.Equals(id,x.AgentDeviceId,StringComparison.OrdinalIgnoreCase))==1;
        if (!AgentIdentity.IsValidDeviceId(id) || !Ready())
        { Tell("수업 명령이 끝난 뒤 기기 연결과 등록 정보를 확인하세요."); return; }
        bool ownsRepair = action != "query";
        if (ownsRepair && !_repairBusy31Z.Add(id))
        { Tell("이 기기의 문제를 확인하고 있어요."); return; }
        try
        {
            if (d.Heat31Y.Holding) { Tell("발열 보호 중이에요. 기기가 식을 때까지 기다려 주세요."); return; }
            bool diagnose=action=="diagnose";
            if (diagnose)
            {
                if (d.DiagnosticIsRecovering || d.DiagnosticCode=="MQ-STREAM-003" ||
                    (d.LastAgentStatus is {} last && ConnectionDiagnosticPolicy.IsManualStop(last)))
                { Tell("복구 중이거나 화면 공유가 중지되어 있어요. 공유 상태를 확인하세요."); return; }
                var selected=ClassroomTarget.Capture(d,Devices);
                if (selected==null)
                {
                    if (d.IsConnected || !d.CanRequestReconnect)
                    { Tell("연결 상태를 확인할 수 없어요. Wi-Fi와 기기 찾기를 확인하세요."); return; }
                    action="link";
                }
                else
                {
                    using var probeTimeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime,_repairLifetime31Z.Token);
                    probeTimeout.CancelAfter(TimeSpan.FromSeconds(8));
                    async Task<Probe31Z> Probe()
                    {
                        var reply=await AgentApi.GetStatusDetailedAsync(selected.Host,selected.Port,TimeSpan.FromSeconds(2),
                            selected.Id,probeTimeout.Token,managerConnectionEvidence:true);
                        if (!Ready() || !selected.IsCurrent(Devices) || !reply.IsSuccess || reply.Status is not {} sample ||
                            !string.Equals(sample.DeviceId,selected.Id,StringComparison.OrdinalIgnoreCase))
                            return default;
                        bool paused=ConnectionDiagnosticPolicy.IsManualStop(sample) ||
                            (sample.AutoCapturePause is System.Text.Json.JsonElement pause &&
                             pause.ValueKind==System.Text.Json.JsonValueKind.Object &&
                             pause.TryGetProperty("paused",out var flag) && flag.ValueKind!=System.Text.Json.JsonValueKind.False);
                        return new Probe31Z(d.Heat31Y.Holding || sample.ThermalStatus>=3 || d.DiagnosticIsRecovering,
                            paused,sample.PowerSampleValid==true && sample.PowerSampleAgeMs is >=0 and <=8000,
                            sample.Interactive && !sample.DeviceIdle,sample.StreamState=="RUNNING",sample.FrameAgeMs,
                            sample.StreamGeneration,sample.EncodedFrameCount,IsSuspect31Z(d) || d.Rtsp is {IsFrozen:true} or {IsPlaying:false},
                            d.ShowDarkWarning,d.CanRequestReconnect);
                    }
                    var first=await Probe();
                    await Task.Delay(1200,probeTimeout.Token);
                    var second=await Probe();
                    if (!Ready() || !selected.IsCurrent(Devices)) return;
                    switch (Diagnosis31Z.Decide(first,second))
                    {
                        case Remedy31Z.Player: action="freeze"; break;
                        case Remedy31Z.Reconnect: action="link"; break;
                        case Remedy31Z.InspectMenu: break;
                        case Remedy31Z.Dark: Tell("영상은 들어오지만 어두워요. 헤드셋은 정상이라면 ⋯에서 ‘화면이 검게 보여요’를 선택하세요."); return;
                        case Remedy31Z.Power: Tell("헤드셋이 절전 상태예요. 착용하거나 화면 전원을 확인하세요."); return;
                        case Remedy31Z.Hold: Tell("발열 보호, 공유 중단 또는 복구 중이라 추가 조치를 보류했어요."); return;
                        default: Tell("원인을 확정하지 못했어요. ⋯에서 해당 증상을 선택하세요."); return;
                    }
                }
            }
            if (action is "freeze" or "black" or "link")
            {
                if (d.DiagnosticIsRecovering) { Tell("이미 다시 연결하고 있어요."); return; }
                if (action=="link")
                {
                    if (!d.CanRequestReconnect) { Tell("기기 전원과 Wi-Fi를 확인하고 기기 찾기를 눌러 주세요."); return; }
                    await RequestManualReconnectAsync(d);
                }
                else
                {
                    if (ClassroomTarget.Capture(d,Devices)==null) { Tell("먼저 ‘연결이 끊겼어요’를 선택하세요."); return; }
                    if (action=="black" && d.LastAgentStatus is { PowerSampleValid:true, Interactive:false })
                    { Tell("마지막 확인 때 화면이 꺼져 있었어요. 헤드셋을 착용하고 전원을 확인하세요."); return; }
                    await Reconnect31KAsync(d,true);
                }
                if (Ready()) Tell(d.LastManualRecoveryState=="REQUESTED" ?
                    "다른 복구가 진행 중이거나 요청을 시작할 수 없어요." :
                    d.LastManualRecoveryMessage+"\n헤드셋을 움직여 영상이 바뀌는지 확인하세요.");
                return;
            }

            var target=ClassroomTarget.Capture(d,Devices);
            if (target==null) { Tell("기기가 연결된 후 시도하세요."); return; }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime,_repairLifetime31Z.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(40));
            var token=timeout.Token;
            async Task<bool> Current()
            {
                var reply=await AgentApi.GetStatusDetailedAsync(target.Host,target.Port,TimeSpan.FromSeconds(2),
                    target.Id,token,managerConnectionEvidence:true).ConfigureAwait(false);
                if (!reply.IsSuccess || reply.Status is not { Interactive:true } status ||
                    status.ThermalStatus>=3 || status.PowerSampleValid!=true || status.PowerSampleAgeMs is not (>=0 and <8000) ||
                    status.DeviceIdle || ConnectionDiagnosticPolicy.IsManualStop(status) || !string.Equals(status.DeviceId,target.Id,StringComparison.OrdinalIgnoreCase))
                    return false;
                return await Dispatcher.InvokeAsync(()=>Ready() && !d.Heat31Y.Holding && target.IsCurrent(Devices) &&
                    Devices.Count(x=>x.AgentHost==target.Host)==1,System.Windows.Threading.DispatcherPriority.Normal,token);
            }
            if (!await Current()) { Tell("기기 번호, 화면 전원 또는 연결 상태를 확인하세요."); return; }
            async Task<bool> ConfirmRestart()
            {
                if (!diagnose) return true;
                return await Dispatcher.InvokeAsync(()=>Ready() && target.IsCurrent(Devices) &&
                    MessageBox.Show(owner,"프로그램 종료창이 남아 있어요. 앱을 다시 시작하고 메뉴를 숨길까요?",
                        caption,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes,
                        System.Windows.Threading.DispatcherPriority.Normal,token);
            }
            var catalog=_pkgNames.SelectMany(group=>group).Concat(MindStepPackages)
                .Distinct(StringComparer.Ordinal).ToArray();
            await _adbGate31Z.WaitAsync(token);
            try
            {
                if (!Ready() || !target.IsCurrent(Devices)) return;
                var trace = _passTrace31Z.GetValue(d, _ => new PassTrace31Z());
                if (trace.DeviceId != id || trace.Host != target.Host)
                {
                    _passTrace31Z.Remove(d);
                    trace = _passTrace31Z.GetValue(d, _ => new PassTrace31Z { DeviceId = id, Host = target.Host });
                }
                void Record(BackgroundEvidence31Z evidence)
                {
                    Volatile.Write(ref trace.Latest, new
                    {
                        utc = DateTimeOffset.UtcNow, action,
                        state = evidence.State.ToString(), basis = evidence.Basis.ToString(),
                        evidence.CanControl, evidence.Source, evidence.Reason,
                        evidence.LayerSamples, evidence.LayerAgeMs, evidence.MenuState
                    });
                }
                string result=await Task.Run(()=>QuestMenu31Z.Repair(target.Host,catalog,Current,ConfirmRestart,
                    token,action,observe,expectedPackage,observeBackground,Record,
                    state=>menuSeen=state,state=>realitySeen=state),token);
                finished=true;
                if (Ready() && target.IsCurrent(Devices)) Tell(result);
            }
            finally { _adbGate31Z.Release(); }
        }
        catch (OperationCanceledException) { Tell("확인 시간이 지났거나 작업이 취소됐어요. 헤드셋 화면을 확인하세요."); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Repair31Z "+ex.GetType().Name);
            Tell(ex is RepairSetup31Z ? ex.Message : "결과를 확인하지 못했어요. 기기 연결과 헤드셋 화면을 확인하세요.");
        }
        finally { if (ownsRepair) _repairBusy31Z.Remove(id); }
    }
}
