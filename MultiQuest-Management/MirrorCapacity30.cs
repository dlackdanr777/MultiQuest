using System;

namespace MultiQuest_Management;

// Advisory only. A link speed is not a measurement of the available wireless throughput.
internal sealed class MirrorCapacity30
{
    private long since = -1, last = -1;
    private int previous;
    private double peak;
    internal int Start { get; private set; } = 1;
    internal int Stable { get; private set; }

    internal void Initialize(double? cpu, bool cautious, bool wiredQuality)
    {
        Start = cpu is not (>= 0 and <= 100) || cpu >= 65 ? 1 :
            cautious || cpu >= 50 ? 2 : wiredQuality && cpu <= 35 ? 8 : 4;
        Reset();
    }

    internal void Reset()
    {
        last = since = -1;
        peak = 0;
        Stable = previous = 0;
    }

    internal string Observe(long now, int n, double cpu, bool continuous, bool loss, int limit)
    {
        if (n <= 0) { Reset(); return $"연결 후 안정 대수 확인"; }
        if (n > limit) { Reset(); return $"일괄 최대 {limit}대 · 나눠 선택하세요"; }
        if (!double.IsFinite(cpu) || cpu < 0 || cpu > 100)
        { Reset(); return "CPU 확인 중 · 증설 판단 보류"; }
        if (cpu >= 65 || (n >= 16 && cpu >= 55))
        { Reset(); return $"CPU {cpu:F0}% · 추가 연결 보류"; }
        if (loss) { Reset(); return "영상 손실·버퍼링 확인 · 추가 연결 보류"; }
        if (!continuous) { Reset(); return $"{n}대 연결 · 영상 진행 확인 중"; }
        if (last < 0 || now <= last || now-last > 8500 || previous != n)
        {
            Reset();
            since = now;
        }
        last = now;
        previous = n;
        peak = Math.Max(peak,cpu);
        if (now-since < 30000) return $"{n}대 관찰 중 · {(now-since)/1000}/30초";
        Stable = n;
        return $"{n}대 안정 확인 · 최근 30초";
    }
}
