using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private readonly MirrorCapacity30 _capacity30 = new();
    private string _probe30 = "초기 측정 대기";
    private bool _initialized30;
    private readonly record struct Reading30(RtspTileViewModel Tile, int Session,
        long Pictures, long Lost, long Buffer, string? Host, long? Generation);
    private Dictionary<string,Reading30> _prior30 = new(StringComparer.OrdinalIgnoreCase);

    private void ShowStartupCapacity30(StartupProfileProbe.Result result)
    {
        _probe30 = result.Hint;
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
            var current = new Dictionary<string,Reading30>(StringComparer.OrdinalIgnoreCase);
            int count=0, progressing=0;
            bool loss=false, idle=false;
            foreach (var row in Devices)
            {
                if (!row.IsConnected && row.Rtsp?.IsPlaying != true) continue;
                count++;
                if (row.HasIdleHint) { idle=true; continue; }
                if (!row.IsConnected || !row.HasFreshSource || row.HasIdentityNotice || row.HasIdentityConflict ||
                    row.AgentDeviceId is not string id || !AgentIdentity.IsValidDeviceId(id) ||
                    row.Rtsp is not { IsPlaying:true, IsFrozen:false } tile ||
                    !tile.Receiving436 || !tile.DisplayRecent436) continue;
                var info = _rtspQualityManager?.GetStreamInfo(tile.StreamKey);
                if (info == null || tile.LostPictures < 0 || info.BufferingCount < 0) continue;
                var sample = new Reading30(tile,tile.PlayerSessionGeneration,tile.DisplayedPictures,
                    tile.LostPictures,info.BufferingCount,row.AgentHost,row.LastAgentStatus?.StreamGeneration);
                if (!current.TryAdd(id,sample) || !_prior30.TryGetValue(id,out var old) ||
                    sample.Tile != old.Tile || sample.Session != old.Session ||
                    sample.Host != old.Host || sample.Generation != old.Generation) continue;
                if (sample.Lost > old.Lost || sample.Buffer > old.Buffer) loss=true;
                if (sample.Pictures > old.Pictures && sample.Lost == old.Lost &&
                    sample.Buffer == old.Buffer) progressing++;
            }
            _prior30=current;
            string line = _capacity30.Observe(now,count,cpu,progressing==count,loss,ClassroomScopeText.CommandLimit);
            if (idle && count<=ClassroomScopeText.CommandLimit)
                line = $"{count}대 연결 · 절전 포함, 추가 판단 보류";
            if (count==0 && !double.IsFinite(cpu) && stamp > 0)
                line = "CPU 재확인 중 · 1대부터 확인";
            if (count==0 && double.IsFinite(cpu) && cpu>=65)
                line = $"CPU {cpu:F0}% · 1대부터 확인";
            CapacityHint30.Text=line;
            string load=double.IsFinite(cpu)?$"{cpu:F0}%":"확인 중";
            CapacityHint30.ToolTip=$"{_probe30}\n현재 CPU {load} · 영상 진행 {progressing}/{count}대\n" +
                "시작 대수는 초기 추정입니다. 링크 속도와 수업망의 실제 여유는 다릅니다.\n" +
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
