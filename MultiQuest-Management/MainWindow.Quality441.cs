using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private long _cpuAt441;
    private readonly SemaphoreSlim _slots441 = new(2,2);
    private readonly Dictionary<Device, Sample441> _samples441 = new();

    private sealed class Sample441
    {
        internal readonly Resolution412 Size = new();
        internal int LastWidth;
        internal long At, Stamp, Sent, Lost, Slow, Errors;
        internal int Buffer, Votes, Limit;
        internal bool Viewer, Busy;
        internal required string Id, Host;
        internal required int Session, Port;
        internal required long Generation;
        internal required RtspTileViewModel Tile;
    }

    private bool Ready441(Device d, QuestAgentInfo s)
    {
        if (_isShuttingDown || IntegrationTestRuntime.IsEnabled || !d.IsConnected ||
            d.HasIdentityNotice || d.HasIdleHint || !d.HasFreshSource ||
            !AgentIdentity.IsValidDeviceId(d.AgentDeviceId) ||
            !string.Equals(d.AgentDeviceId, s.DeviceId, StringComparison.OrdinalIgnoreCase) ||
            s.RtspUrl != d.RtspUrl || !TryGetRtspEndpoint(d.RtspUrl, out string host, out _) ||
            !string.Equals(host, d.AgentHost, StringComparison.OrdinalIgnoreCase) ||
            !s.Interactive || s.DeviceIdle || s.PowerSampleValid != true ||
            s.PowerSampleAgeMs is not (>= 0 and < 6000) || s.MirrorDisplayState != 2 ||
            s.LastScreenEvent == "SCREEN_OFF" || s.RtspClientCount != 1 ||
            s.StreamState != "RUNNING" || !s.CaptureServiceAlive || s.CaptureCleanupInProgress ||
            ConnectionDiagnosticPolicy.IsManualStop(s) || _receiveGuard.IsBlocked(d.AgentDeviceId)) return false;
        var key = GetDeviceOperationKey(d);
        if (_rtspMirroringControl.IsControlActive(key) || _rtspMirroringControl.IsReceivingSuppressed(key)) return false;
        lock (_rtspHealthLock)
            return !_deviceRecoveryInProgress.Contains(key) && !_rtspRecoveryPending.IsActive(key);
    }

    private void Poll441()
    {
        if (_isShuttingDown || IntegrationTestRuntime.IsEnabled) return;
        var rows = Devices.ToArray();
        foreach (var d in _samples441.Keys.Except(rows).ToArray()) _samples441.Remove(d);
        int count = rows.Count(d => d.IsConnected || d.Rtsp?.IsPlaying == true);
        long now = Environment.TickCount64;
        long cpuAt = Interlocked.Read(ref _cpuAt441);
        double cpu = cpuAt > 0 && now - cpuAt is >= 0 and < 5000 ? _lastCpuSample : double.NaN;
        int resizeSlots=2;
        foreach (var d in rows)
        {
            if (d.LastAgentStatus is not { } s || !Ready441(d,s) ||
                s.StreamGeneration is not long gen || gen <= 0 ||
                s.EncoderCadence is not { ClassroomMode:"lesson" } c || c.Generation != gen ||
                !QualityBudget441.TryRead(c.Adaptive441, out long stamp) ||
                d.Rtsp is not { } tile || !_surfaces.TryGetValue(d,out var surface))
            {
                _samples441.Remove(d);
                continue;
            }
            var info = _rtspQualityManager.GetStreamInfo(tile.StreamKey);
            if (info == null) { _samples441.Remove(d); continue; }
            if (!_samples441.TryGetValue(d,out var x) || x.Generation != gen || x.Tile != tile ||
                x.Id != d.AgentDeviceId || x.Host != d.AgentHost || x.Port != d.AgentStatusPort ||
                x.Session != tile.PlayerSessionGeneration)
                _samples441[d] = x = new Sample441 { Id=d.AgentDeviceId, Generation=gen, Host=d.AgentHost,
                    Port=d.AgentStatusPort, Tile=tile, Session=tile.PlayerSessionGeneration };
            if (stamp <= x.Stamp) { x.Votes=0; continue; }
            long lost=tile.LostPictures, slow=c.SlowPushes ?? -1, errors=c.WriteTimeouts ?? -1;
            bool viewer=d.InViewer && surface.Viewer is { IsVisible:true, WindowState:not System.Windows.WindowState.Minimized };
            double width=viewer ? surface.Viewer!.ActualWidth :
                !d.InViewer && IsVisible && WindowState != System.Windows.WindowState.Minimized &&
                surface.Home is { IsVisible:true } home ? home.ActualWidth : 0;
            bool good = x.At > 0 && now-x.At is >= 2000 and <= 8500 && info.Uptime >= 10 &&
                tile.IsPlaying && !tile.IsFrozen && tile.Receiving436 && tile.DisplayRecent436 &&
                info.BufferingCount == x.Buffer && lost >= 0 && lost == x.Lost &&
                slow >= 0 && slow == x.Slow && errors >= 0 && errors == x.Errors &&
                c.LastPushMs is >= 0 and < 80 && c.PushBusyMs is >= 0 and < 100 &&
                c.LiveWriteAgeMs is >= 0 and < 1200;
            int width412=0;
            if (Resolution412.Read(c.Adaptive441,out int active))
            {
                var host=surface.Host;
                var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(host);
                bool valid=x.At>0 && now-x.At is >=2000 and <=8500 && info.Uptime>=10 &&
                    tile.IsPlaying && !tile.IsFrozen && tile.Receiving436 && tile.DisplayRecent436 &&
                    lost>=x.Lost && slow>=x.Slow && errors>=x.Errors && x.Lost>=0 && x.Slow>=0 && x.Errors>=0 &&
                    info.BufferingCount>=x.Buffer && c.LastPushMs is >=0 && c.LiveWriteAgeMs is >=0 and <1200 &&
                    c.PushBusyMs is >=0 && width>0 && host.IsVisible && host.IsLoaded &&
                    (!viewer || surface.Viewer is { IdentityUnchanged:true } win && ReferenceEquals(win.CurrentDevice,d));
                width412=x.Size.Next(now,active,count,viewer,host.ActualWidth*dpi.DpiScaleX,
                    host.ActualHeight*dpi.DpiScaleY,cpu,valid,!good);
                if (width412!=0 && width412!=active && width412!=x.LastWidth && resizeSlots--<=0)
                    width412=0;
            }
            x.At=now; x.Stamp=stamp; x.Lost=lost; x.Buffer=info.BufferingCount; x.Slow=slow; x.Errors=errors;
            x.Votes=good ? Math.Min(2,x.Votes+1) : 0;
            int limit=QualityBudget441.Limit(count,cpu,x.Votes==2,viewer,width);
            // Never spend the 960-wide bonus while changing size. A 1.6M ceiling
            // authorizes only the Agent's local 1.35M detail tier on 800-wide tiles.
            if (active == 800)
            {
                bool supported = c.Adaptive441 is System.Text.Json.JsonElement raw &&
                    raw.ValueKind==System.Text.Json.JsonValueKind.Object &&
                    raw.TryGetProperty("detail800", out var flag) &&
                    flag.ValueKind==System.Text.Json.JsonValueKind.True;
                limit = supported && width412==800 && !viewer && count is >=1 and <=Hf31T.MaxDevices &&
                    x.Votes==2 && cpu is >=0 and <55 && width>0 ? 1600000 : QualityBudget441.Base;
            }
            else if (width412!=0 && width412!=active || active==1280)
                limit=QualityBudget441.Base;
            else if (count is >=17 and <=Hf31T.MaxDevices && viewer && width>=640 &&
                x.Votes==2 && cpu is >=0 and <55 && c.Width==960)
                limit=1850000;
            // Do not issue an extra detail allowance above today's field envelope.
            if (count > Hf31T.MaxDevices) limit = Math.Min(limit, QualityBudget441.Base);
            bool needSize=width412!=0 && (width412!=960 || active!=960 || x.LastWidth is 800 or 1280);
            if (!needSize) width412=0;
            if (x.Busy || (x.Limit==limit && x.Viewer==viewer && now-x.Sent<9000 && x.LastWidth==width412) ||
                (!needSize && limit==QualityBudget441.Base && x.Limit<=QualityBudget441.Base)) continue;
            x.Busy=true;
            _ = Send441(d,x,stamp,limit,viewer,width412,_recoveryLifetimeCts.Token);
        }
    }

    private async Task Send441(Device d, Sample441 x, long stamp, int limit, bool viewer, int width412, CancellationToken token)
    {
        try
        {
            if (!await _slots441.WaitAsync(1800,token)) return;
            try
            {
                if (!_samples441.TryGetValue(d,out var current) || current != x || x.Stamp != stamp ||
                    !Devices.Contains(d) || d.AgentHost != x.Host || d.AgentStatusPort != x.Port ||
                    d.AgentDeviceId != x.Id || d.Rtsp != x.Tile || x.Tile.PlayerSessionGeneration != x.Session ||
                    d.LastAgentStatus is not { } s || s.StreamGeneration != x.Generation || !Ready441(d,s) ||
                    ((width412!=0 || limit > QualityBudget441.Base) && (d.InViewer != viewer || !x.Tile.DisplayRecent436))) return;
                var reply=await AgentApi.OfferQuality441Async(x.Host,x.Port>0 ? x.Port : 18080,
                    x.Generation,x.Id,stamp,limit,viewer,token,width412);
                if (reply.IsAcceptedSuccess)
                {
                    x.LastWidth=width412; x.Limit=limit; x.Viewer=viewer; x.Sent=Environment.TickCount64;
                }
                else Debug.WriteLine("[Quality441] offer declined");
            }
            finally { _slots441.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine("[Quality441] " + ex.GetType().Name); }
        finally { x.Busy=false; }
    }
}
