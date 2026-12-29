using System;

namespace MultiQuest_Management;

public static class Hf31T
{
    public const int MaxDevices = 20;
    public static bool CanAdd(int slots) => slots is >= 0 and < MaxDevices;
    public static bool ValidCount(int count) => count is >= 1 and <= MaxDevices;
    public static int DecoderThreads(bool low, bool isolated, string? experiment) =>
        low || (isolated && experiment == "1") ? 1 : 2;

    public static double? Cpu(double cpuDeltaMs, long wallDeltaMs, int processors)
    {
        if (wallDeltaMs <= 0 || processors <= 0 || !double.IsFinite(cpuDeltaMs) || cpuDeltaMs < 0)
            return null;
        return Math.Round(100d * cpuDeltaMs / wallDeltaMs / processors, 4);
    }

    public static double? Rate(long prior, long current, double seconds) =>
        prior >= 0 && current >= prior && double.IsFinite(seconds) && seconds > 0
            ? Math.Round((current - prior) / seconds, 4) : null;
}
