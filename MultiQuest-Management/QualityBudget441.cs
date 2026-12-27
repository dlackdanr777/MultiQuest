using System.Text.Json;

namespace MultiQuest_Management;

internal static class QualityBudget441
{
    internal const int Base = 1500000;
    internal static int Limit(int count, double cpu, bool healthy, bool viewer, double width)
    {
        if (!healthy || count is < 1 or > 16 || !(cpu >= 0 && cpu < 70) ||
            !double.IsFinite(width) || width < 280) return Base;
        if (viewer && width >= 640)
            return count <= 4 && cpu < 52 ? 2100000 : count <= 8 && cpu < 60 ? 1950000 : 1850000;
        if (cpu >= 60 || count > 8 || width < 320) return Base;
        return count <= 2 && width >= 640 ? 1850000 : count <= 4 ? 1750000 : 1600000;
    }

    internal static bool TryRead(JsonElement? raw, out long stamp)
    {
        stamp = 0;
        return raw is JsonElement e && e.ValueKind == JsonValueKind.Object &&
            e.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n == 1 &&
            e.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.True &&
            e.TryGetProperty("at", out var t) && t.ValueKind == JsonValueKind.Number &&
            t.TryGetInt64(out stamp) && stamp > 0;
    }
}
