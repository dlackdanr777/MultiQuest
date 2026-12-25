using Microsoft.Data.Sqlite;
using System.IO;

namespace MultiQuest_Management;

internal sealed record LessonPoint(string Device, string App, long Started, long Generation,
    long Boot, long Tick, int Level, long Frames, long Received, string Label, string Serial,
    int Width, int Height, int Fps, int Bitrate);

internal sealed record LessonTotal(string Device, string App, long Seconds, long Drop, long Sessions,
    long LastUtc, string Label, string Serial)
{
    internal double? Rate => Seconds >= 600 && Drop > 0 ? 600.0 * Drop / Seconds : null;
}

internal sealed record BatteryView(LessonTotal[] Rows, int Active, long ShortCount, string Message);

// Only the background consumer owns the database. Keep one row per continuous interval.
// Never join on the mutable display name, network address or serial number.
internal sealed class LessonStore : IDisposable
{
    private readonly SqliteConnection _db;
    private sealed class Segment(LessonPoint start)
    {
        internal readonly string Key = Guid.NewGuid().ToString("N");
        internal readonly long Opened = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        internal readonly LessonPoint First = start;
        internal LessonPoint Last = start;
        internal long SavedTick = start.Tick;
    }

    private readonly Dictionary<string, Segment> _active = new(StringComparer.OrdinalIgnoreCase);
    internal int Active => _active.Count;
    private BatteryView? _cache;
    internal LessonStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _db = new(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, DefaultTimeout = 1 }.ToString());
        try
        {
            _db.Open();
            using var version = Command("PRAGMA user_version");
            if (Convert.ToInt32(version.ExecuteScalar()) > 1)
                throw new InvalidDataException("Newer lesson database");
            using var cmd = Command("""
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=FULL;
                CREATE TABLE IF NOT EXISTS lessons(
                    id TEXT PRIMARY KEY, device TEXT NOT NULL, app TEXT NOT NULL,
                    openedUtc INTEGER NOT NULL, updatedUtc INTEGER NOT NULL, revision INTEGER NOT NULL,
                    seconds INTEGER NOT NULL CHECK(seconds>0), startP INTEGER NOT NULL, endP INTEGER NOT NULL,
                    label TEXT NOT NULL, serial TEXT NOT NULL,
                    width INTEGER, height INTEGER, fps INTEGER, bitrate INTEGER);
                CREATE INDEX IF NOT EXISTS by_app ON lessons(app,device);
                CREATE TABLE IF NOT EXISTS devices(device TEXT PRIMARY KEY,label TEXT NOT NULL,serial TEXT NOT NULL);
                PRAGMA user_version=1;
                """);
            cmd.ExecuteNonQuery();
        }
        catch { _db.Dispose(); throw; }
    }

    private SqliteCommand Command(string sql)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd;
    }

    internal void End(string device)
    {
        if (!_active.TryGetValue(device, out var s)) return;
        Commit(s, true);
        _active.Remove(device);
    }

    internal void Finish()
    {
        foreach (var id in _active.Keys.ToArray()) End(id);
    }

    internal void Expire(long now)
    {
        foreach (var pair in _active.ToArray())
            if (now - pair.Value.Last.Received > 15000) End(pair.Key);
    }

    internal void Observe(LessonPoint p)
    {
        if (_active.TryGetValue(p.Device, out var s))
        {
            var prev = s.Last;
            long elapsed = p.Received - prev.Received;
            if (elapsed < 0) return;
            bool same = p.App == prev.App && p.Started == prev.Started && p.Generation == prev.Generation &&
                p.Width == prev.Width && p.Height == prev.Height && p.Fps == prev.Fps && p.Bitrate == prev.Bitrate &&
                elapsed <= 15000 && p.Boot >= prev.Boot && Math.Abs(p.Boot - prev.Boot - elapsed) <= 4000 &&
                p.Level <= prev.Level;
            if (same && p.Tick == prev.Tick && p.Level == prev.Level) return;
            if (same && p.Tick > prev.Tick && p.Tick - prev.Tick <= 18000 && p.Frames > prev.Frames)
            {
                s.Last = p;
                Commit(s, false);
                return;
            }
            End(p.Device);
        }
        _active[p.Device] = new Segment(p);
    }

    private void Commit(Segment s, bool final)
    {
        var p = s.Last;
        long seconds = (p.Tick - s.First.Tick) / 1000;
        if (seconds < 1 || p.Tick == s.SavedTick || (!final && p.Tick - s.SavedTick < 30000)) return;
        using var tx = _db.BeginTransaction();
        using var cmd = Command("""
            INSERT INTO lessons VALUES($id,$device,$app,$opened,$now,1,$seconds,$first,$last,
                $label,$serial,$width,$height,$fps,$bitrate)
            ON CONFLICT(id) DO UPDATE SET updatedUtc=$now, revision=revision+1,
                seconds=$seconds,endP=$last,label=$label,serial=$serial;
            INSERT INTO devices VALUES($device,$label,$serial)
            ON CONFLICT(device) DO UPDATE SET label=$label,serial=$serial;
            """);
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id", s.Key);
        cmd.Parameters.AddWithValue("$device", p.Device);
        cmd.Parameters.AddWithValue("$app", p.App);
        cmd.Parameters.AddWithValue("$opened", s.Opened);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$seconds", seconds);
        cmd.Parameters.AddWithValue("$first", s.First.Level);
        cmd.Parameters.AddWithValue("$last", p.Level);
        cmd.Parameters.AddWithValue("$label", p.Label);
        cmd.Parameters.AddWithValue("$serial", p.Serial);
        cmd.Parameters.AddWithValue("$width", p.Width);
        cmd.Parameters.AddWithValue("$height", p.Height);
        cmd.Parameters.AddWithValue("$fps", p.Fps);
        cmd.Parameters.AddWithValue("$bitrate", p.Bitrate);
        cmd.ExecuteNonQuery();
        tx.Commit();
        _cache = null;
        s.SavedTick = p.Tick;
    }

    internal BatteryView Read(string message)
    {
        if (_cache != null) return _cache with { Active=Active, Message=message };
        var list = new List<LessonTotal>();
        using (var cmd = Command("""
            SELECT l.device,l.app,SUM(l.seconds),SUM(l.startP-l.endP),COUNT(*),MAX(l.updatedUtc),d.label,d.serial
            FROM lessons l JOIN devices d ON d.device=l.device
            WHERE l.seconds>=120 GROUP BY l.device,l.app ORDER BY l.app,l.device
            """))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) list.Add(new(r.GetString(0),r.GetString(1),r.GetInt64(2),r.GetInt64(3),
                r.GetInt64(4),r.GetInt64(5),r.GetString(6),r.GetString(7)));
        using var count = Command("SELECT COUNT(*) FROM lessons WHERE seconds<120");
        return _cache = new(list.ToArray(),Active,Convert.ToInt64(count.ExecuteScalar()),message);
    }

    internal static LessonTotal[] ByApp(IEnumerable<LessonTotal> rows) =>
        rows.GroupBy(r => r.App).Select(g => new LessonTotal("",g.Key,g.Sum(x=>x.Seconds),
            g.Sum(x=>x.Drop),g.Sum(x=>x.Sessions),g.Max(x=>x.LastUtc),"",""))
            .OrderByDescending(x=>x.Rate).ThenBy(x=>x.App).ToArray();

    public void Dispose() => _db.Dispose();
}
