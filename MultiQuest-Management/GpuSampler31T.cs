using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace MultiQuest_Management;

// Host-wide engine counters. Unknown during warm-up or when counters are unavailable.
public sealed class GpuSampler31T
{
    private Dictionary<string,CounterSample> previous=new();
    public (double? busy,double? decode) Read()
    {
        try
        {
            var category=new PerformanceCounterCategory("GPU Engine");
            var counters=category.ReadCategory()["Utilization Percentage"];
            if(counters==null) {previous.Clear();return (null,null);}
            var next=new Dictionary<string,CounterSample>();
            var engines=new Dictionary<string,double>();
            foreach(InstanceData item in counters.Values)
            {
                string n=item.InstanceName;
                int at=n.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                if(at<0)continue;
                next[n]=item.Sample;
                if (!previous.TryGetValue(n,out var old)) continue;
                double v=CounterSample.Calculate(old,item.Sample);
                if(!double.IsFinite(v)||v<0)continue;
                string engine=n[at..];
                engines[engine]=Math.Min(100,engines.GetValueOrDefault(engine)+v);
            }
            previous=next;
            return (engines.Values.Select(v=>(double?)v).Max(),
                engines.Where(p=>p.Key.Contains("VideoDecode",StringComparison.OrdinalIgnoreCase))
                    .Select(p=>(double?)p.Value).Max());
        }
        catch(Exception){previous.Clear();return (null,null);}
    }
}
