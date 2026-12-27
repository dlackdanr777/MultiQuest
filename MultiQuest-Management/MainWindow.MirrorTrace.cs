using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Border=System.Windows.Controls.Border;

namespace MultiQuest_Management;

public partial class MainWindow
{
    // Populated only by the existing loopback, product-tile action sequence.
    // Object references and HWNDs are compared in memory and never exported.
    private sealed record TransferCheck(int Round,Device Row,RtspTileViewModel? Tile,
        object? Player,MirrorSurfaceHost? Host,IntPtr Output,int Generation);

    private readonly List<object> _transferTrace=new();
    private readonly Guid _transferRun=Guid.NewGuid();
    private TransferCheck? _transferCheck;
    private TransferCheck? _firstTransfer;
    private static readonly bool LocalTransferRequested = Array.Exists(
        Environment.GetCommandLineArgs(),value=>value=="--mq-test-shared-mirror");
    private static readonly bool ParkedJoinRequested = Array.Exists(
        Environment.GetCommandLineArgs(),value=>value=="--mq-test-parked-join");
    private static readonly bool LiveSyncRequested = Array.Exists(
        Environment.GetCommandLineArgs(),value=>value=="--mq-test-live-sync");

    // Existing local-rtsp runs remain passive unless the isolated test opts in.
    // Verify every real endpoint as well as the manifest before each local action.
    private bool LocalTransferTargetsReady()
    {
        if(!IntegrationTestRuntime.IsEnabled || !IntegrationTestRuntime.UsesProductTile ||
            IntegrationTestRuntime.ReceiveIsolation || !IntegrationTestRuntime.UsesLocalVideoTargets)
            return false;
        var targets=IntegrationTestRuntime.LoadInjectedTargets();
        if(targets.Count is <1 or >2 || Devices.Count!=targets.Count ||
           targets.Select(t=>t.Port).Distinct().Count()!=targets.Count ||
           targets.Select(t=>t.RtspPort).Distinct().Count()!=targets.Count ||
           Devices.Select(d=>d.AgentStatusPort).Distinct().Count()!=targets.Count)return false;
        foreach(var row in Devices)
        {
            if(row.AgentHost!="127.0.0.1" || row.Rtsp is not {IsPlaying:true,IsFrozen:false} tile ||
               !tile.HasVideoOutputEvidence ||
               !TryGetRtspEndpoint(tile.Agent.RtspUrl,out string host,out int port) ||
               host!="127.0.0.1" || !targets.Any(t=>t.Host==row.AgentHost &&
                   t.Port==row.AgentStatusPort && t.RtspHost==host && t.RtspPort==port &&
                   string.Equals(t.Source,"local-rtsp",StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        return _integrationActionStep!=0 || _deviceWindow==null;
    }

    private void BeginTransferTrace(Device row,int round)
    {
        if(!IntegrationTestRuntime.IsEnabled || !IntegrationTestRuntime.UsesProductTile)return;
        var host=FindSurface(row);
        _transferCheck=new TransferCheck(round,row,row.Rtsp,row.Rtsp?.MediaPlayer,
            host,host?.Handle??IntPtr.Zero,row.Rtsp?.PlayerSessionGeneration??0);
        _firstTransfer??=_transferCheck;
        AppendTransferTrace(row,"before");
    }

    private void AppendTransferTrace(Device row,string phase)
    {
        if(!IntegrationTestRuntime.IsEnabled || _transferCheck is not { } baseline)return;
        var stats=RtspTileViewModel.LifetimeMetrics;
        var tile=row.Rtsp;
        _surfaces.TryGetValue(row,out var link);
        var host=link?.Host;
        bool external=phase is "open" or "held";
        Border? expected=external?link?.Viewer?.MirrorDestination:link?.Home;
        bool nativeOk=host!=null && expected!=null && host.IsAttached(expected);
        var player=tile?.MediaPlayer;
        _transferTrace.Add(new
        {
            round=baseline.Round,phase,
            ms=Environment.TickCount64,
            sameRow=ReferenceEquals(baseline.Row,row),
            sameBaseline=_firstTransfer is { } first && ReferenceEquals(first.Row,row) &&
                ReferenceEquals(first.Tile,tile) && ReferenceEquals(first.Host,host) &&
                ReferenceEquals(first.Player,player) && first.Output==baseline.Output,
            sameTile=tile!=null && ReferenceEquals(baseline.Tile,tile),
            sameHost=host!=null && ReferenceEquals(baseline.Host,host),
            samePlayer=player!=null && ReferenceEquals(baseline.Player,player) &&
                ReferenceEquals(host?.Player,player),
            sameOutput=baseline.Output!=IntPtr.Zero && host?.Handle==baseline.Output &&
                player!=null && player.NativeReference!=IntPtr.Zero && player.Hwnd==baseline.Output,
            sameSession=baseline.Generation>0 && baseline.Generation==tile?.PlayerSessionGeneration,
            oneDestination=nativeOk && row.InViewer==external && (external
                ? link?.Home!=null && link.Home.Child==null && ReferenceEquals(link.Viewer,_deviceWindow)
                : link?.Viewer==null && _deviceWindow==null),
            visible=nativeOk && host!.IsVisible && host.ActualWidth>0 && host.ActualHeight>0,
            playing=tile is { IsPlaying:true, IsFrozen:false },
            generation=tile?.PlayerSessionGeneration,
            timeChanges=tile?.TimeChangedCount,
            displayed=tile?.DisplayedPictures,
            bytes=tile?.DemuxReadBytes,
            createdPlayers=stats.CreatedPlayers, createdMedia=stats.CreatedMedia,
            disposedPlayers=stats.DisposedPlayers, disposedMedia=stats.DisposedMedia
        });
    }

    private async Task SaveMirrorTraceAsync(string actionDirectory,bool finished)
    {
        if(!IntegrationTestRuntime.IsEnabled || _transferTrace.Count==0)return;
        string name=Path.Combine(actionDirectory,$"shared-mirror-{_transferRun:N}.json");
        string temp=name+".tmp";
        var snapshot=new { schema=1, run=_transferRun, finished, records=_transferTrace.ToArray() };
        await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(snapshot));
        File.Move(temp,name,true);
        if(finished)_firstTransfer=null;
    }
}
