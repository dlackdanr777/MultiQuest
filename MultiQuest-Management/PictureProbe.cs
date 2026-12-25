using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management;

public sealed partial class RtspTileViewModel
{
    private readonly PictureWatch _picture = new();
    private static readonly PictureProbeGate ProbeGate = new();
    private int _sampling;
    private static volatile bool _ready;
    private static readonly Lazy<Task> ScratchReady = new(() => Task.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"MultiQuest-VideoVerification"));
            _ready = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine("[MQ06Z] no sample directory " + ex.GetType().Name);
            _ready = false;
        }
    }));
    private static long ProbeNow => Environment.TickCount64;
    internal long BrightSampleAt { get { lock (_picture) return _picture.LastBright; } }
    internal bool DarkOutput { get { lock (_picture) return _picture.Suspect; } }
    internal int DarkSamples { get { lock (_picture) return _picture.Count; } }
    internal bool DarkStall { get { lock (_picture) return _picture.Stuck(ProbeNow); } }
    internal void ResetPicture()
    {
        lock (_picture) _picture.Clear();
        ProbeGate.Cancel(Agent.DeviceId);
    }

    internal void ObservePicture(string id, long source, bool eligible)
    {
        if (!eligible || _disposed || !IsPlaying || IsFrozen || _voutCount <= 0)
        {
            ResetPicture();
            return;
        }
        _ = ScratchReady.Value;
        if (!_ready) return;
        int generation = PlayerSessionGeneration;
        int ticket;
        long now = ProbeNow;
        bool pending = IsOutputVerificationPending;
        lock (_picture)
        {
            if (!_picture.Poll(now,id,generation,source,DemuxReadBytes,TimeChangedCount) ||
                pending || Volatile.Read(ref _sampling) != 0 || PlayerAgeMilliseconds < 8000 ||
                !HasVideoOutputEvidence) return;
            if (!ProbeGate.TryReserve(id,now)) return;
            ticket = _picture.Begin(now);
        }
        CaptureOutputSnapshot(generation, automatic:false, probe:ticket);
    }

    // Separate from normal readiness: never advance video evidence for a diagnostic PNG.
    private async Task ClassifyAsync(SnapshotRequest request)
    {
        Interlocked.Exchange(ref _sampling,1);
        try
        {
            bool dark = await Task.Run(() =>
                PictureDecoder.IsBlack(request.Path)).ConfigureAwait(false);
            lock (_picture)
            {
                if (!_disposed && request.Generation == PlayerSessionGeneration &&
                    ReferenceEquals(request.Player,MediaPlayer))
                    _picture.Result(ProbeNow,request.Probe!.Value,dark);
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine("[MQ06Z] sample unavailable " + error.GetType().Name);
        }
        finally
        {
            TryDeleteSnapshot(request.Path);
            Interlocked.Exchange(ref _sampling,0);
        }
    }
}
