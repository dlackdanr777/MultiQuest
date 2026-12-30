namespace MultiQuest_Management;

internal enum Remedy31Z { Hold, Power, Reconnect, Player, InspectMenu, Dark, Uncertain }
internal readonly record struct Probe31Z(bool Blocked, bool Paused, bool PowerKnown,
    bool Awake, bool Running, long? Age, long? Generation, long? Frames,
    bool PlayerStalled, bool Dark, bool CanReconnect);

internal static class Diagnosis31Z
{
    internal static Remedy31Z Decide(Probe31Z a, Probe31Z b)
    {
        if (a.Blocked || b.Blocked || a.Paused || b.Paused) return Remedy31Z.Hold;
        if (!a.PowerKnown || !b.PowerKnown) return Remedy31Z.Uncertain;
        if (!b.Awake) return Remedy31Z.Power;
        if (!a.Awake || a.Generation is not >0 || a.Generation!=b.Generation ||
            !a.Running || !b.Running || a.Age is null or <0 || b.Age is null or <0)
            return Remedy31Z.Uncertain;
        if (a.Age>=8000 && b.Age>=a.Age && a.Frames is >=0 && a.Frames==b.Frames)
            return a.CanReconnect && b.CanReconnect ? Remedy31Z.Reconnect : Remedy31Z.Uncertain;
        if (a.Age>2000 || b.Age>2000 || a.Frames is not >=0 || b.Frames is null || b.Frames<=a.Frames)
            return Remedy31Z.Uncertain;
        if (a.PlayerStalled && b.PlayerStalled) return Remedy31Z.Player;
        if (a.PlayerStalled || b.PlayerStalled) return Remedy31Z.Uncertain;
        if (a.Dark || b.Dark) return Remedy31Z.Dark;
        return Remedy31Z.InspectMenu;
    }
}
