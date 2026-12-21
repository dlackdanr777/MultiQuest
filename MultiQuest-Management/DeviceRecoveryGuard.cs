using System;
using System.Collections.Generic;

namespace MultiQuest_Management;

public sealed class DeviceRecoveryGuard
{
    private readonly HashSet<string> _keys =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public int Count
    {
        get
        {
            lock (_lock)
                return _keys.Count;
        }
    }

    public bool Add(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        lock (_lock)
            return _keys.Add(key.Trim());
    }

    public bool Contains(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        lock (_lock)
            return _keys.Contains(key.Trim());
    }

    public bool Remove(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        lock (_lock)
            return _keys.Remove(key.Trim());
    }
}
