using System;
using System.Collections.Generic;

namespace ReuseKit
{
    // A percentage point slope, never a power measurement. No Android dependencies.
    public sealed class DischargeSeries
    {
        private readonly double interval;
        private double start, last, first, level;
        private bool gap, power, unreliable;
        public int Count { get; private set; }
        public double Seconds => last-start;
        public double Drop => first-level;
        public DischargeSeries(double intervalSeconds)
        {
            if (!(intervalSeconds>0) || double.IsInfinity(intervalSeconds))
                throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
            interval=intervalSeconds;
        }
        public void Add(double seconds, double percent, bool? discharging)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || !(percent>=0 && percent<=100))
                throw new ArgumentOutOfRangeException();
            if (Count==0) { start=seconds; first=percent; }
            else
            {
                gap |= seconds<=last || seconds-last>interval*1.5;
                unreliable |= percent>level;
            }
            unreliable |= percent<=0 || percent>=100;
            power |= discharging!=true;
            last=seconds;
            level=percent;
            Count++;
        }
        public IEnumerable<string> Reasons()
        {
            if (Count<2) throw new InvalidOperationException("too few samples");
            if (Seconds<1200) yield return "shorter_than_20min";
            if (gap) yield return "sample_gap";
            if (power) yield return "charging_or_unknown";
            if (unreliable) yield return "unreliable_level";
            if (Drop==0) yield return "insufficient_change";
        }
        public double? Rate(bool allowShort=false)
        {
            if (Count<2 || Seconds<=0) return null;
            foreach (var reason in Reasons())
                if (!allowShort || reason!="shorter_than_20min") return null;
            return Math.Round(Drop*3600/Seconds,2,MidpointRounding.ToEven);
        }
        public static double NearestRank(double[] values, int percentile)
        {
            if (values==null || values.Length==0 || percentile<1 || percentile>100)
                throw new ArgumentException();
            var copy=(double[])values.Clone();
            foreach (var v in copy)
                if (double.IsNaN(v) || double.IsInfinity(v)) throw new ArgumentException();
            Array.Sort(copy);
            return copy[(int)Math.Ceiling(percentile*copy.Length/100d)-1];
        }
    }
}
