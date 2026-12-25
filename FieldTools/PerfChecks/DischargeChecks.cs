using System;
using System.Linq;
using ReuseKit;
internal static class DischargeChecks
{
    public static void Run()
    {
        void Check(bool ok) { if (!ok) throw new Exception("Discharge regression"); }
        DischargeSeries Pair(double at, double a, double b, bool? power=true)
        {
            var d=new DischargeSeries(1200);
            d.Add(0,a,true);
            d.Add(at,b,power);
            return d;
        }
        Check(Pair(1800,80,70).Rate()==20);
        Check(Pair(1200,80,70).Rate()==30);
        Check(Pair(1199,80,70).Rate()==null);
        Check(Pair(600,80,78).Rate(true)==12);
        Check(Pair(1801,80,70).Reasons().Contains("sample_gap"));
        Check(Pair(1200,80,70,null).Rate()==null);
        Check(Pair(1200,80,70,false).Rate()==null);
        Check(Pair(1200,100,70).Rate()==null);
        Check(Pair(1200,80,0).Rate()==null);
        Check(Pair(1200,80,80).Rate()==null);
        Check(Pair(1200,80,81).Rate()==null);
        Check(Pair(0,80,79).Rate(true)==null);
        var v=new double[]{100,3,2,1};
        Check(DischargeSeries.NearestRank(v,50)==2 && v[0]==100);
        Check(DischargeSeries.NearestRank(v,95)==100 && DischargeSeries.NearestRank(v,99)==100);
    }
}
