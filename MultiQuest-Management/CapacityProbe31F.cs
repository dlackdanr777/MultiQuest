using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management;

// Only local counters and Windows routing table. Never sends test traffic.
internal static class CapacityProbe31F
{
    [DllImport("kernel32.dll", EntryPoint="GetSystemTimes")]
    private static extern bool Times(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("iphlpapi.dll", EntryPoint="GetBestInterface")]
    private static extern uint Route(uint destination,out uint index);

    internal sealed record Sample(double? Cpu,double? Manager,double? Spare,string Network,string Source,int Samples);
    private sealed record Link(string Id,long Speed,bool Wifi,long Rx,long Tx,long At);
    private static Link? Read(string[] hosts,out string reason)
    {
        reason="사용 가능한 IPv4 연결 없음";
        try
        {
            var routes=new HashSet<uint>();
            foreach(var host in hosts)
            {
                if (!IPAddress.TryParse(host,out var ip) || ip.AddressFamily!=AddressFamily.InterNetwork ||
                    Route(BitConverter.ToUInt32(ip.GetAddressBytes(),0),out uint index)!=0)
                { reason="Quest 연결 경로 미확인"; return null; }
                routes.Add(index);
            }
            if(routes.Count>1){ reason="Quest 연결 경로가 여러 개예요"; return null; }
            var list=new List<NetworkInterface>();
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if(nic.OperationalStatus!=OperationalStatus.Up ||
                   nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)) continue;
                var props=nic.GetIPProperties();
                if(!props.UnicastAddresses.Any(a=>a.Address.AddressFamily==AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(a.Address) && !a.Address.ToString().StartsWith("169.254.",StringComparison.Ordinal))) continue;
                if(routes.Count>0 && !routes.Contains((uint)props.GetIPv4Properties().Index)) continue;
                string name=nic.Description+" "+nic.Name;
                if(new[]{"vpn","virtual","radmin","hyper-v","tunnel","wireguard","tap-windows","zerotier","tailscale","vmware","wintun"}
                    .Any(s=>name.Contains(s,StringComparison.OrdinalIgnoreCase)))
                { if(routes.Count>0){ reason="Quest가 가상 연결을 사용 중이에요"; return null; } continue; }
                if(nic.Speed>0) list.Add(nic);
            }
            if(list.Count!=1){ if(list.Count>1) reason="여러 연결 감지 · 기기 연결 후 재측정"; return null; }
            var n=list[0];
            var stats=n.GetIPv4Statistics();
            bool wifi=n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211;
            reason=(wifi?"Wi-Fi":"유선")+$" {n.Speed/1000000} Mbps"+(routes.Count==0?" · 임시":" · Quest 경로");
            return new(n.Id,n.Speed,wifi,stats.BytesReceived,stats.BytesSent,Environment.TickCount64);
        }
        catch(Exception ex){ reason="어댑터 조회 실패 · "+ex.GetType().Name; return null; }
    }

    internal static async Task<Sample> Measure(string[] hosts, Func<double?> fallback,CancellationToken token)
    {
        var a=Read(hosts,out string first);
        token.ThrowIfCancellationRequested();
        var values=new List<double>();
        using var me=Process.GetCurrentProcess();
        var start=me.TotalProcessorTime;
        var clock=Stopwatch.StartNew();
        bool good=Times(out ulong idle,out ulong kernel,out ulong user);
        for(int i=0;i<5;i++)
        {
            await Task.Delay(1000,token).ConfigureAwait(false);
            bool next=Times(out ulong ni,out ulong nk,out ulong nu);
            if(good && next && nk>=kernel && nu>=user && ni>=idle)
            {
                double total=(nk-kernel)+(nu-user);
                if(total>0 && ni-idle<=total) values.Add(100*(1-(ni-idle)/total));
            }
            good=next; idle=ni; kernel=nk; user=nu;
        }
        double proc=Math.Clamp((me.TotalProcessorTime-start).TotalMilliseconds*100/clock.Elapsed.TotalMilliseconds/Environment.ProcessorCount,0,100);
        var b=Read(hosts,out string reason);
        double? spare=null;
        if(a!=null && b!=null && a.Id==b.Id && a.Speed==b.Speed && b.At>a.At && b.Rx>=a.Rx && b.Tx>=a.Tx)
        {
            double used=Math.Max(b.Rx-a.Rx,b.Tx-a.Tx)*0.008/(b.At-a.At);
            spare=Math.Max(0,b.Speed/1e6*(b.Wifi?0.30:0.65)-used);
        }
        else if(b!=null) reason=a==null?first:"측정 중 연결 변경";
        values.Sort();
        double? cpu=values.Count>=3?values[values.Count/2]:fallback();
        return new(cpu,proc,spare,reason,values.Count>=3?"시스템 중앙값":cpu.HasValue?"최근 CPU 카운터":"CPU 측정 불가",values.Count);
    }
}
