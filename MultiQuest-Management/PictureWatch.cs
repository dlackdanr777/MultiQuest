using System;
using System.Collections.Generic;

namespace MultiQuest_Management;

internal sealed class PictureProbeGate
{
    private readonly Queue<string> queue = new();
    private readonly Dictionary<string,long> queuedAt =
        new(StringComparer.OrdinalIgnoreCase);
    private long windowStart = -1;
    private int issued;

    internal bool TryReserve(string device, long now)
    {
        lock (queue)
        {
            if (windowStart < 0 || now < windowStart || now - windowStart >= 2000)
            {
                windowStart = now;
                issued = 0;
            }
            while (queue.TryPeek(out string? head) && queuedAt.TryGetValue(head,out long at) &&
                now - at > 6000)
            {
                queue.Dequeue();
                queuedAt.Remove(head);
            }
            if (!queuedAt.ContainsKey(device))
            {
                queue.Enqueue(device);
                queuedAt.Add(device,now);
            }
            else
            {
                queuedAt[device]=now;
            }
            if (issued >= 2 || !queue.TryPeek(out string? next) ||
                !string.Equals(next,device,StringComparison.OrdinalIgnoreCase))
                return false;
            queue.Dequeue();
            queuedAt.Remove(device);
            issued++;
            return true;
        }
    }

    internal void Cancel(string device)
    {
        lock (queue)
        {
            if (!queuedAt.Remove(device)) return;
            int count = queue.Count;
            for (int i = 0; i < count; i++)
            {
                string item = queue.Dequeue();
                if (!string.Equals(item,device,StringComparison.OrdinalIgnoreCase))
                    queue.Enqueue(item);
            }
        }
    }
}

// Times are monotonic milliseconds. Absence of telemetry is never evidence of a black frame.
internal sealed class PictureWatch
{
    internal static bool IsBlack(ReadOnlySpan<byte> rgb)
    {
        if (rgb.Length < 3 * 64 || rgb.Length % 3 != 0) return false;
        // Any visible star, HUD or coloured detail makes the result inconclusive.
        foreach (byte channel in rgb)
            if (channel > 10) return false;
        return true;
    }

    private long lastDark = -1, firstDark, lastPoll = -1, lastProgress, bytes, mediaTicks;
    private int consecutive;
    private bool advancing;
    private long player, stream;
    private string device = "";
    private long next;
    private int epoch;
    internal int Token => epoch;
    internal long LastBright { get; private set; } = -1;
    internal int Count => consecutive;
    internal bool Suspect => consecutive >= 3 && lastDark - firstDark >= 10000;
    internal bool Stuck(long now) => Suspect && advancing && now >= lastProgress + 18000 &&
        lastPoll >= 0 && now >= lastPoll && now - lastPoll <= 6000 &&
        now >= lastDark && now - lastDark <= 25000;
    internal void Clear()
    {
        consecutive = 0;
        LastBright = -1;
        advancing = false;
        lastPoll = lastDark = -1;
        next = 0;
        epoch++;
    }

    internal bool Poll(long now, string id, int session, long source, long demux, long clock)
    {
        if (id != device || player != session || stream != source || now < lastPoll ||
            (lastPoll >= 0 && now - lastPoll > 15000) || demux < bytes || clock < mediaTicks)
            Clear();
        if (lastPoll >= 0 && (demux > bytes || clock > mediaTicks))
        {
            lastProgress = now;
            if (bytes > 0 && mediaTicks > 0 && demux > bytes && clock > mediaTicks)
                advancing = true;
        }
        device = id;
        player = session;
        stream = source;
        bytes = demux;
        mediaTicks = clock;
        lastPoll = now;
        if (lastDark >= 0 && now - lastDark > 35000)
        {
            consecutive = 0;
            lastDark = -1;
        }
        return now >= next;
    }

    internal int Begin(long now)
    {
        next = now + 7000;
        return ++epoch;
    }
    internal void Result(long now, int token, bool dark)
    {
        if (token != epoch || lastPoll < 0 || now < lastPoll || now - lastPoll > 6000) return;
        epoch++;
        if (!dark)
        {
            consecutive = 0;
            lastDark = -1;
            LastBright = now;
            next = now + 75000;
            return;
        }
        if (lastDark < 0 || now - lastDark > 35000)
        {
            consecutive = 0;
            firstDark = now;
        }
        lastDark = now;
        consecutive = Math.Min(3, consecutive + 1);
        next = now + (Suspect ? 15000 : 5000);
    }
}

// Used only under the owning tile's snapshot lock. Never delete an event-supplied
// filename merely because it is in the shared temporary directory.
internal sealed class RetiredSnapshots
{
    private readonly Queue<string> paths = new();
    internal void Remember(string path)
    {
        if (paths.Count >= 32) paths.Dequeue();
        paths.Enqueue(path);
    }

    internal string? Take(string path)
    {
        string? match = null;
        for (int i = paths.Count; i > 0; i--)
        {
            string candidate = paths.Dequeue();
            if (string.Equals(candidate,path,StringComparison.OrdinalIgnoreCase))
                match = candidate;
            else
                paths.Enqueue(candidate);
        }
        return match;
    }
}
