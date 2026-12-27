using System;
using System.IO;
using System.Threading;

namespace MultiQuest_Management;

// Invoked under the tile's evidence lock. Counts sample advances, not frames.
internal sealed class OutputProgress436
{
    private long _bytes, _pictures, _seenAt, _receivedAt;
    private bool _initialized, _supported, _hasDisplay, _hasBytes;
    internal long Revision { get; private set; }
    internal bool Advance(long now, long bytes, long pictures, bool vout)
    {
        if (!_initialized || bytes < _bytes || pictures < _pictures || !vout)
        {
            _initialized = true;
            _hasDisplay = _hasBytes = false;
            _supported = pictures > 0;
            Revision = 0;
            _bytes = bytes;
            _pictures = pictures;
            return false;
        }
        if (bytes > _bytes) { _receivedAt = now; _hasBytes = true; }
        bool advanced = pictures > _pictures;
        if (advanced)
        {
            _supported = _hasDisplay = true;
            _seenAt = now;
            Revision++;
        }
        _bytes = bytes;
        _pictures = pictures;
        return advanced;
    }

    internal bool Receiving(long now) => _hasBytes && now - _receivedAt is >= 0 and <= 4000;
    internal bool Displaying(long now) => _hasDisplay && now - _seenAt is >= 0 and <= 4000;
    internal bool Supported => _supported;
}

public sealed partial class RtspTileViewModel
{
    private OutputProgress436 _output436 = new();
    private int _writing436;
    private static long _nextCheck436;
    private static readonly string Folder436 = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MultiQuest Management", "FieldLab436");
    internal long DisplayRevision436 { get { lock (_evidenceLock) return _output436.Revision; } }
    internal bool DisplayRecent436 { get { lock (_evidenceLock) return _voutCount > 0 && _output436.Displaying(Environment.TickCount64); } }
    internal bool DisplayMeter436 { get { lock (_evidenceLock) return _output436.Supported; } }
    internal bool Receiving436 { get { lock (_evidenceLock) return _output436.Receiving(Environment.TickCount64); } }

    // No image data, URLs or identifiers. The one-second timer never waits on disk.
    private void TraceOutput436(int generation)
    {
        if (Environment.TickCount64 < Interlocked.Read(ref _nextCheck436)) return;
        if (Interlocked.CompareExchange(ref _writing436, 1, 0) != 0) return;
        try
        {
            var host = Agent.Host;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var line = FormattableString.Invariant($"{now},{Environment.ProcessId},{generation},{DemuxReadBytes},{DecodedVideoBlocks},{DisplayedPictures},{LostPictures},{TimeChangedCount},{_voutCount},{_output436.Revision}\n");
            if (ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var dir = Folder436;
                    var file = new FileInfo(Path.Combine(dir, "request.txt"));
                    if (!file.Exists)
                    {
                        Interlocked.Exchange(ref _nextCheck436, Environment.TickCount64 + 950);
                        return;
                    }
                    if (file.Length > 160 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return;
                    var fields = File.ReadAllText(file.FullName).Trim().Split('|');
                    if (fields.Length != 3 || !Guid.TryParseExact(fields[0], "N", out Guid token) ||
                        fields[1] != host || !long.TryParse(fields[2], out long end) ||
                        end < now || end - now > 180000 || _disposed || generation != PlayerSessionGeneration) return;
                    var output = new FileInfo(Path.Combine(dir, token.ToString("N") + ".csv"));
                    if (output.Exists && ((output.Attributes & FileAttributes.ReparsePoint) != 0 || output.Length > 65536)) return;
                    File.AppendAllText(output.FullName, line);
                }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); }
                finally { Interlocked.Exchange(ref _writing436, 0); }
            })) return;
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); }
        Interlocked.Exchange(ref _writing436, 0);
    }
}
