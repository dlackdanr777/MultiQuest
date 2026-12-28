namespace MultiQuest_Management;

// All calls on the Manager dispatcher. Monotonic milliseconds. No pixel input.
internal sealed class AutoMirrorGate
{
    private bool asleep;
    private bool confirmed;
    private long firstWake = -1;
    private long validThrough = -1;
    private long nextTry;
    private long settleUntil;
    private long stableSince = -1;
    private long previous = -1;
    private int attempts;
    private bool resumePending;

    private long epoch;
    private long lastSample = -1;
    private bool needFreshPair;

    internal bool Waiting() => asleep;
    internal long Epoch() => epoch;
    internal bool Current(long token, long now) => token == epoch && Ready(now);
    internal bool ShouldHold(bool reported, bool interactive, bool idle, bool hasDisplay, int displayState, bool screenOff) => screenOff || idle || (reported && !interactive) || (hasDisplay && displayState != 2);
    internal bool NeedsResume() => resumePending;
    internal bool Ready(long now) => !asleep && confirmed && now < validThrough;
    internal bool MayRetry(long now) => Ready(now) && now >= settleUntil && now >= nextTry && attempts < 2;
    internal bool Exhausted() => attempts >= 2;
    internal long ParkedDelay437(long now) => now < nextTry ? nextTry - now : 0;
    internal bool ReserveParked(long now)
    {
        if (!Ready(now) || now < nextTry || attempts >= 2) return false;
        attempts++;
        nextTry = now + 30000;
        stableSince = -1;
        return true;
    }

    internal void Observe(long now, bool off, bool valid, long age, bool progressing, long stamp = -1)
    {
        // An old request must not become valid again after a sleep, gap or clock reset.
        if (stamp >= 0 && stamp < lastSample)
        {
            epoch++;
            confirmed = false;
            firstWake = -1;
            stableSince = -1;
            needFreshPair = true;
        }
        if (!off && valid && age >= 0 && age < 10000 && stamp >= 0 && stamp == lastSample)
            return;
        if (stamp >= 0) lastSample = stamp;
        if (off)
        {
            asleep = true;
            resumePending = true;
        }
        if (off || !valid || age < 0 || age >= 10000)
        {
            if (confirmed || firstWake >= 0) epoch++;
            needFreshPair = true;
            confirmed = false;
            stableSince = -1;
            firstWake = -1;
            previous = -1;
            return;
        }
        if (confirmed && (now >= validThrough || now < previous))
        {
            epoch++;
            confirmed = false;
            firstWake = -1;
            stableSince = -1;
            needFreshPair = true;
        }
        if (previous < 0 || now < previous || now - previous > 10000)
        {
            firstWake = -1;
            stableSince = -1;
        }
        previous = now;
        if (asleep || needFreshPair)
        {
            if (firstWake < 0) firstWake = now;
            if (now - firstWake < 2000) return;
            asleep = false;
            needFreshPair = false;
            // Let a healthy player continue before even considering recovery.
            // Only an existing player needs this extra wait. ReserveParked still shares
            // the two attempts and the 30 s cooldown with every automatic restart.
            settleUntil = now + 5000;
        }
        confirmed = true;
        validThrough = now + 10000 - age;
        if (!progressing)
        {
            stableSince = -1;
            return;
        }
        resumePending = false;
        if (stableSince < 0) stableSince = now;
        if (now - stableSince >= 30000) attempts = 0;
    }

    internal bool Reserve(long now)
    {
        if (!MayRetry(now)) return false;
        attempts++;
        nextTry = now + 30000;
        stableSince = -1;
        return true;
    }
}

// A clock or byte counter cannot substitute for a new displayed picture.
internal sealed class PictureStall31O
{
    private long since, previous, frames, bytes, pictures, generation, epoch;
    private int session, intervals;
    private object? player;
    internal bool Observe(long now, object tile, int token, long stream, long power,
        long encoded, long received, long shown)
    {
        if (!ReferenceEquals(tile, player) || token != session || stream != generation ||
            power != epoch || now <= previous || now - previous > 4800 ||
            shown != pictures || encoded <= frames || received <= bytes)
        {
            since = now;
            intervals = 0;
        }
        else intervals++;
        player = tile;
        previous = now;
        frames = encoded;
        bytes = received;
        pictures = shown;
        generation = stream;
        epoch = power;
        session = token;
        return Current(now,tile,token,stream,power,shown);
    }
    internal bool Current(long now,object tile,int token,long stream,long power,long shown) =>
        ReferenceEquals(player,tile) && session==token && generation==stream && epoch==power &&
        pictures==shown && now>=previous && now-previous<3500 && intervals>=2 && now-since>=6000;
}
