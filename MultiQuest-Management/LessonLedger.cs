using System.IO;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace MultiQuest_Management;

internal sealed class LessonLedger
{
    private sealed record Event(string Device, LessonPoint? Sample, bool Refresh);
    private readonly Channel<Event> _queue = Channel.CreateBounded<Event>(
        new BoundedChannelOptions(512) { SingleReader = true });
    private readonly Task _worker;
    private readonly string _path;
    private int _overflow;
    private volatile BatteryView _view = new([],0,0,"기록 준비 중");
    internal BatteryView View => _view;

    internal LessonLedger(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MultiQuest Management", "Battery", "lessons-v1.db");
        _worker = Task.Run(ConsumeAsync);
    }

    internal void Record(LessonPoint sample) => Push(new(sample.Device,sample,false));
    internal void Break(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id)) Push(new(id.Trim(),null,false));
    }
    internal void Refresh() => _queue.Writer.TryWrite(new("",null,true));

    private void Push(Event item)
    {
        if (!_queue.Writer.TryWrite(item)) Interlocked.Exchange(ref _overflow,1);
    }

    private async Task ConsumeAsync()
    {
        while (true)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                using var owner = new FileStream(_path+".owner",FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
                using var db = new LessonStore(_path);
                string note = "이 PC에 자동 저장";
                _view = db.Read(note);
                long next = 0;
                while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    bool refresh = false;
                    if (Interlocked.Exchange(ref _overflow,0) != 0)
                    {
                        while (_queue.Reader.TryRead(out _)) { }
                        db.Finish();
                        note = "처리 지연 구간 제외 · 기록 재개";
                        refresh = true;
                    }
                    for (int i=0;i<128 && _queue.Reader.TryRead(out var e);i++)
                    {
                        if (e.Refresh) refresh = true;
                        else if (e.Sample != null) db.Observe(e.Sample);
                        else db.End(e.Device);
                    }
                    long now = Environment.TickCount64;
                    db.Expire(now);
                    if (refresh || now >= next)
                    {
                        _view = db.Read(note);
                        next = now + 30000;
                    }
                }
                db.Finish();
                _view = db.Read(note);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or SqliteException or InvalidDataException)
            {
                _view = _view with { Active = 0, Message = "저장 오류 · 원본 유지 · " + ex.GetType().Name };
                if (_closing) return;
                await Task.WhenAny(Task.Delay(5000), _stop.Task).ConfigureAwait(false);
                if (_closing) return;
            }
            catch (Exception ex)
            {
                _view = _view with { Active=0, Message="기록 중단 · " + ex.GetType().Name };
                System.Diagnostics.Debug.WriteLine(ex);
                return;
            }
        }
    }

    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _closing;
    internal async Task StopAsync()
    {
        _closing = true;
        _queue.Writer.TryComplete();
        _stop.TrySetResult();
        try { await _worker.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { System.Diagnostics.Debug.WriteLine("Battery ledger close timed out"); }
    }
}
