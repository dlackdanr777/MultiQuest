using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Windows;
using Menu31Z=System.Windows.Controls.ContextMenu;
using Item31Z=System.Windows.Controls.MenuItem;

namespace MultiQuest_Management;

public static class RepairLabels31Z
{
    public static string System=>ButtonLabels31X.Get("System31Z");
    public static string Fix=>ButtonLabels31X.Get("Fix31Z");
    public static string Checking=>ButtonLabels31X.Get("Checking31Z");
    public static string Frozen=>ButtonLabels31X.Get("Frozen31Z");
    public static string Black=>ButtonLabels31X.Get("Black31Z");
    public static string Link=>ButtonLabels31X.Get("Link31Z");
}

public partial class DeviceWindow
{
    private void BackgroundOpened31Z(object sender,RoutedEventArgs e)
    {
        if (CanUseDetail() && sender is Menu31Z menu)
            _mainWindow.LoadBackground31Z(this,menu,_lifetimeCts.Token);
    }
    private async void BackgroundClick31Z(object sender,RoutedEventArgs e)
    {
        if (CanUseDetail() && sender is Item31Z item && ReferenceEquals(CurrentDevice,item.CommandParameter))
            await _mainWindow.ChooseBackground31Z(this,item,_lifetimeCts.Token);
    }
}

public partial class MainWindow
{
    private readonly SemaphoreSlim _adbGate31Z=new(3,3);
    private sealed record Choice31Z(Device Row,string Id,string Host,string Intent,long Epoch);
    private void BackgroundOpened31Z(object sender,RoutedEventArgs e)
    {
        if (sender is Menu31Z menu) LoadBackground31Z(this,menu,_repairLifetime31Z.Token);
    }
    private async void BackgroundClick31Z(object sender,RoutedEventArgs e)
    {
        if (sender is Item31Z item) await ChooseBackground31Z(this,item,_repairLifetime31Z.Token);
    }
    internal Task ChooseBackground31Z(Window owner,Item31Z item,CancellationToken token)
    {
        if (item.Tag is Choice31Z pick && item.CommandParameter is Device d && ReferenceEquals(d,pick.Row) &&
            d.AgentDeviceId==pick.Id && d.AgentHost==pick.Host && Interlocked.Read(ref d.AppCommandEpoch)==pick.Epoch)
            return Repair31ZAsync(owner,d,pick.Intent,token);
        return Task.CompletedTask;
    }

    internal async void LoadBackground31Z(Window owner,Menu31Z menu,CancellationToken lifetime)
    {
        var item=menu.Items.OfType<Item31Z>().FirstOrDefault(i=>i.Tag is Choice31Z || i.Tag as string=="background");
        if (item==null) return;
        item.Tag="background";
        item.IsEnabled=false;
        item.Header=RepairLabels31Z.Checking;
        if (menu.PlacementTarget is not FrameworkElement { DataContext:Device d }) return;
        var id=d.AgentDeviceId;
        var host=d.AgentHost;
        long epoch=Interlocked.Read(ref d.AppCommandEpoch);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime,_repairLifetime31Z.Token);
        void ClosedMenu(object s,RoutedEventArgs e)=>cancel.Cancel();
        menu.Closed+=ClosedMenu;
        menu.Tag=cancel;
        try
        {
            cancel.CancelAfter(12000);
            var value=new BackgroundEvidence31Z(
                Reality31Z.Unknown,
                BackgroundBasis31Z.Unknown,
                false,
                0,
                -1,
                null,
                "unknown",
                ButtonLabels31X.Get("Unknown31Z"));
            await Repair31ZAsync(
                owner,
                d,
                "query",
                cancel.Token,
                observeBackground:x=>value=x);
            if (!ReferenceEquals(menu.Tag,cancel) || !menu.IsOpen || menu.PlacementTarget is not FrameworkElement fe ||
                !ReferenceEquals(fe.DataContext,d) || d.AgentDeviceId!=id || d.AgentHost!=host ||
                epoch!=Interlocked.Read(ref d.AppCommandEpoch) || lifetime.IsCancellationRequested) return;
            if (cancel.IsCancellationRequested ||
                value.State==Reality31Z.Unknown)
            {
                item.Header=ButtonLabels31X.Get("Unknown31Z");
                item.ToolTip=value.Reason;
                return;
            }
            bool on=value.State==Reality31Z.On;
            string action=ButtonLabels31X.Get(
                on?"Virtual31Z":"Reality31Z");
            if (!value.CanControl)
            {
                item.Header=string.Format(
                    CultureInfo.CurrentUICulture,
                    ButtonLabels31X.Get("Candidate31Z"),
                    action,
                    Math.Max(0,value.LayerAgeMs));
                item.ToolTip=value.Reason;
                return;
            }
            item.Tag=new Choice31Z(d,id,host,on?"virtual":"real",epoch);
            item.Header=action;
            item.IsEnabled=true;
        }
        finally { menu.Closed-=ClosedMenu; if (ReferenceEquals(menu.Tag,cancel)) menu.Tag=null; }
    }

    private sealed class MonitorState31Z
    {
        internal readonly VideoWatch31Z Video=new();
        internal object? Tile;
        internal string Id="", Host="";
        internal long Epoch;
        internal bool Connected;
        internal long LastMenu=long.MinValue;
    }
    private readonly ConditionalWeakTable<Device,MonitorState31Z> _monitors31Z=new();
    private bool IsSuspect31Z(Device d)=>_monitors31Z.TryGetValue(d,out var m) &&
        m.Id==d.AgentDeviceId && m.Host==d.AgentHost && ReferenceEquals(m.Tile,d.Rtsp) && m.Video.Suspect;

    private void ObserveVideo31Z()
    {
        if (_isShuttingDown || IntegrationTestRuntime.IsEnabled) return;
        foreach (var d in Devices.Take(20).ToArray())
        {
            var m=_monitors31Z.GetValue(d,_=>new MonitorState31Z());
            var t=d.Rtsp;
            long epoch=Interlocked.Read(ref d.AppCommandEpoch);
            string id=d.AgentDeviceId;
            if (!d.IsConnected || d.HasIdentityNotice || d.HasIdentityConflict || !AgentIdentity.IsValidDeviceId(id))
            { m.Connected=false; m.Video.Reset(); continue; }
            if (!ClassroomTarget.Connected(d)) { m.Video.Reset(); continue; }
            bool connected=!m.Connected || id!=m.Id || m.Host!=d.AgentHost;
            if (connected || !ReferenceEquals(t,m.Tile) || epoch!=m.Epoch) m.Video.Reset();
            m.Id=id; m.Host=d.AgentHost; m.Tile=t; m.Connected=true; m.Epoch=epoch;
            if (connected && (m.LastMenu==long.MinValue || Environment.TickCount64-m.LastMenu>60000)) QueueMenu31Z(d,epoch,id,d.AgentHost,"connect",null);
            var s=d.LastAgentStatus;
            if (t==null || !t.IsPlaying || t.PlayerSessionGeneration<=0 || s==null || s.DeviceId!=id ||
                s.StreamState!="RUNNING" || s.StreamGeneration is not >0 || s.EncodedFrameCount is not >=0 ||
                s.FrameAgeMs is not (>=0 and <2000) || s.ThermalStatus>=3 || d.Heat31Y.Holding ||
                s.PowerSampleValid!=true || s.PowerSampleAgeMs is not (>=0 and <7000) || !s.Interactive || s.DeviceIdle ||
                d.DiagnosticIsRecovering || ConnectionDiagnosticPolicy.IsManualStop(s) ||
                !RtspQualityProductionFeedPolicy.IsStatusEvidenceCurrent(s,d.ConnectionDiagnostic.Snapshot,DateTimeOffset.UtcNow) ||
                (DateTime.UtcNow-t.StatisticsUpdatedUtc).TotalMilliseconds is <0 or >3500)
            { m.Video.Reset(); continue; }
            int session=t.PlayerSessionGeneration;
            if (!m.Video.Add(new(t.StatisticsUpdatedUtc.Ticks/TimeSpan.TicksPerMillisecond,session,
                s.StreamGeneration.Value,t.LostPictures,t.DemuxReadBytes,s.EncodedFrameCount.Value,
                s.EncoderCadence?.TargetFps ?? s.StreamFps))) continue;
            var pinned=ClassroomTarget.Capture(d,Devices);
            if (pinned==null || ClassroomCommandsBlocked || _repairBusy31Z.Contains(id) ||
                !m.Video.Reserve(Environment.TickCount64)) continue;
            bool Current()=>!_isShuttingDown && !ClassroomCommandsBlocked && !d.Heat31Y.Holding &&
                pinned.IsCurrent(Devices) && Interlocked.Read(ref d.AppCommandEpoch)==epoch &&
                ReferenceEquals(t,d.Rtsp) && t.PlayerSessionGeneration==session &&
                d.LastAgentStatus?.StreamGeneration==s.StreamGeneration;
            _=RecoverVideo31Z(d,id,Current);
        }
    }

    private async Task RecoverVideo31Z(Device d,string id,Func<bool> current)
    {
        if (!current() || !_repairBusy31Z.Add(id)) return;
        try { await Reconnect31KAsync(d,true,current); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("PC recovery "+ex.GetType().Name); }
        finally { _repairBusy31Z.Remove(id); }
    }

    private async void QueueMenu31Z(Device d,long epoch,string id,string host,string intent,string? package)
    {
        try
        {
            if (IntegrationTestRuntime.IsEnabled) return;
            var token=_repairLifetime31Z.Token;
            await Task.Delay(2000,token).ConfigureAwait(false);
            for (int wait=0;wait<10;wait++)
            {
                bool busy=await Dispatcher.InvokeAsync(()=>ClassroomCommandsBlocked,
                    System.Windows.Threading.DispatcherPriority.Background,token);
                if (!busy) break;
                await Task.Delay(400,token).ConfigureAwait(false);
            }
            await Dispatcher.InvokeAsync(async ()=>
            {
                if (token.IsCancellationRequested || _isShuttingDown || !d.IsConnected ||
                    epoch!=Interlocked.Read(ref d.AppCommandEpoch) || d.AgentDeviceId!=id || d.AgentHost!=host ||
                    d.DiagnosticIsRecovering || d.Heat31Y.Holding || _repairBusy31Z.Contains(id)) return;
                var state=_monitors31Z.GetValue(d,_=>new MonitorState31Z());
                if (intent=="connect" && state.LastMenu!=long.MinValue && Environment.TickCount64-state.LastMenu<=60000) return;
                state.LastMenu=Environment.TickCount64;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(15000);
                await Repair31ZAsync(this,d,intent,deadline.Token,null,package);
            },System.Windows.Threading.DispatcherPriority.Background,token).Task.Unwrap();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Menu check "+ex.GetType().Name); }
    }
}
