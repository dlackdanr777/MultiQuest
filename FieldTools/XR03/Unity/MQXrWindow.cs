#if MQ_XR03_QA || MQ_XR03_CHECK
using System;

namespace MQ.Diagnostics
{
    // No Unity dependency. Intervals between LateUpdate calls, not compositor misses.
    public sealed class MQXrWindow
    {
        private readonly double[] samples = new double[512];
        public int Count { get; private set; }
        public int Over { get; private set; }
        public double Duration { get; private set; }
        public void Clear() { Count = Over = 0; Duration = 0; }
        public bool Add(double ms, double hz)
        {
            if (!(ms > 0 && ms <= 1000) || Count >= samples.Length) return false;
            samples[Count++] = ms;
            Duration += ms;
            if (hz > 0 && ms > 1000.0 / hz) Over++;
            return true;
        }
        public void Sort() { Array.Sort(samples, 0, Count); }
        public float Rank(int percentile)
        {
            if (Count == 0 || percentile < 1 || percentile > 100) return -1;
            return (float)samples[(Count * percentile + 99) / 100 - 1];
        }
    }
}
#endif
