using System.Text.Json;

internal static partial class Program
{
    private sealed record VideoInterval(string DeviceId, string State,
        long? SourceDelta = null, long? DecodedDelta = null,
        long? DisplayedDelta = null, long? LostDelta = null);

    private static VideoInterval[] MeasureIntervals(LocalVideoCheckpoint old, LocalVideoCheckpoint next)
    {
        static string Id(JsonElement row) =>
            row.ValueKind == JsonValueKind.Object && row.TryGetProperty("DeviceId", out var id)
            && id.ValueKind == JsonValueKind.String ? id.GetString() ?? "" : "";

        static int Unique(IEnumerable<string> keys, string id)
        {
            int found = -1, index = 0;
            foreach (string key in keys)
            {
                if (string.Equals(key, id, StringComparison.OrdinalIgnoreCase))
                {
                    if (found >= 0) return -1;
                    found = index;
                }
                index++;
            }
            return found;
        }

        static long? Change(long[] a, int i, long[] b, int j) =>
            i >= 0 && j >= 0 && i < a.Length && j < b.Length && a[i] >= 0 && b[j] >= a[i]
                ? b[j] - a[i] : null;

        VideoInterval Compare(JsonElement row)
        {
            string id = Id(row);
            if (old.ManagerPid != next.ManagerPid || next.CapturedAtUtc <= old.CapturedAtUtc)
                return new(id, "process-or-time-boundary");
            int i = Unique(old.DeviceSnapshots.Select(Id), id);
            int j = Unique(next.DeviceSnapshots.Select(Id), id);
            if (string.IsNullOrWhiteSpace(id) || i < 0 || j < 0)
                return new(id, "unmatched-device");
            foreach (string key in new[] { "CaptureGeneration", "PlayerSessionGeneration" })
            {
                if (!old.DeviceSnapshots[i].TryGetProperty(key, out var a) || !row.TryGetProperty(key, out var b)
                    || a.ValueKind != JsonValueKind.Number || b.ValueKind != JsonValueKind.Number
                    || !a.TryGetInt64(out long x) || !b.TryGetInt64(out long y) || x < 0 || x != y)
                    return new(id, "generation-boundary");
            }
            long? source = Change(old.SourceFrameCounts, Unique(old.SourceDeviceIds, id),
                next.SourceFrameCounts, Unique(next.SourceDeviceIds, id));
            long? decoded = Change(old.Decoded, i, next.Decoded, j);
            long? shown = Change(old.Displayed, i, next.Displayed, j);
            long? lost = Change(old.Lost, i, next.Lost, j);
            // Counters are not synchronized pictures. Never infer a freeze or a packet loss rate here.
            string state = source == null || decoded == null || shown == null || lost == null
                ? "partial-or-reset" : source == 0 ? "source-flat"
                : shown == 0 ? "display-flat" : lost > 0 ? "loss-with-display" : "display-advanced";
            return new(id, state, source, decoded, shown, lost);
        }
        return next.DeviceSnapshots.Select(Compare).ToArray();
    }

    private static Task VerifyIntervals()
    {
        var start = DateTimeOffset.UnixEpoch;
        JsonElement Row(string id, int generation = 1) => JsonSerializer.SerializeToElement(
            new { DeviceId = id, CaptureGeneration = 1, PlayerSessionGeneration = generation });
        var old = new LocalVideoCheckpoint {
            ManagerPid = 5, CapturedAtUtc = start, DeviceSnapshots = [Row("A"), Row("B")],
            SourceDeviceIds = ["B","A"], SourceFrameCounts = [20,10],
            Displayed = [100,200], Decoded = [120,220], Lost = [67,0] };
        LocalVideoCheckpoint Next(int generation = 1, long lost = 69, long display = 109,
            string id = "B", int pid = 5, int time = 5, long source = 15) => new() {
            ManagerPid = pid, CapturedAtUtc = start.AddSeconds(time),
            DeviceSnapshots = [Row(id,generation),Row("a")], SourceDeviceIds = ["A","B"],
            SourceFrameCounts = [source,28], Displayed = [211,display], Decoded = [234,135], Lost = [0,lost] };
        var next = Next();
        next.CompareWith(old);
        Require(next.Intervals[1] == new VideoInterval("a","loss-with-display",5,15,9,2), "ID mapping");
        Require(next.Intervals[0] == new VideoInterval("B","display-advanced",8,14,11,0), "peer mapping");
        var changed = MeasureIntervals(old, Next(generation:2));
        Require(changed[0].LostDelta == null && changed[1].LostDelta == 2, "generation isolation");
        Require(MeasureIntervals(old,Next(lost:0))[1].LostDelta == null, "counter reset");
        Require(MeasureIntervals(old,Next(display:100))[1].State == "display-flat", "display");
        Require(MeasureIntervals(old,Next(source:10))[1].State == "source-flat", "source");
        Require(MeasureIntervals(old,Next(id:"A")).All(r=>r.LostDelta == null), "duplicate ID");
        Require(MeasureIntervals(old,Next(pid:7)).All(r=>r.LostDelta == null), "PID");
        Require(MeasureIntervals(old,Next(time:0)).All(r=>r.LostDelta == null), "time");
        Require(MeasureIntervals(old,Next(lost:67))[1].LostDelta == 0, "stable counter");
        Require(MeasureIntervals(old,Next(id:"C"))[0].State == "unmatched-device", "new device");
        Require(JsonSerializer.Serialize(next).Contains("\"Intervals\":["), "serialized intervals");
        return Task.CompletedTask;
    }
}
