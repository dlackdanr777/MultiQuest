using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace MultiQuest_Management;

// Additional readings only from an already authorized, explicitly selected local adb server.
internal sealed class PerfProbe
{
    private readonly SemaphoreSlim slots=new(2);
    internal static double? Pss(string text)
    {
        var m=Regex.Match(text,@"(?m)^\s*TOTAL(?: PSS:)?\s+(\d+)\b");
        return long.TryParse(m.Groups[1].Value,out long kb) && kb>0?kb/1024d:null;
    }
    internal static double? Cpu(string text,string pid,string pkg)
    {
        var m=Regex.Match(text,@"(?m)^\s*(\d+(?:\.\d+)?)%\s+"+Regex.Escape(pid+"/"+pkg)+@":");
        return double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)?n:null;
    }
    internal static FrameStats? ParseWindow(string log,long uptime)
    {
        foreach(var line in log.Split('\n').Reverse().Take(12))
        {
            if(line.Length>2048 || !line.StartsWith("{",StringComparison.Ordinal))continue;
            try
            {
                var f=JsonSerializer.Deserialize<FrameStats>(line);
                if(f==null || f.stamp<=0 || uptime-f.stamp is < -9000 or >15000 ||
                    f.schema is not (0 or 3))continue;
                if(f.schema==3 && !(f.seq is >0 && f.frames is >0 and <=512 &&
                    f.windowMs is >=1999 and <=3001 && f.p50Ms is >0 &&
                    f.p50Ms<=f.p95Ms && f.p95Ms<=f.p99Ms && f.p99Ms<=1000 &&
                    f.fps is >0 && Math.Abs(f.fps.Value*f.windowMs.Value/1000-f.frames.Value)<0.02 &&
                    (f.hz is >0 and <=1000 ? f.slow>=0 && f.slow<=f.frames : f.slow==-1)))continue;
                static double? Valid(double? x)=>x>=0 && double.IsFinite(x.Value)?x:null;
                return f with {hz=f.hz is >=1 and <=1000?f.hz:null,fps=Valid(f.fps),
                    cpuMs=Valid(f.cpuMs),gpuMs=Valid(f.gpuMs),mainMs=Valid(f.mainMs),
                    renderMs=Valid(f.renderMs),gcBytes=Valid(f.gcBytes),batches=Valid(f.batches),
                    draws=Valid(f.draws),gpuPct=f.gpuPct is >=0 and <=100?f.gpuPct:null,
                    scale=Valid(f.scale),slow=f.slow>=0?f.slow:null,scene=f.scene>=0?f.scene:null,
                    width=f.width>0?f.width:null,height=f.height>0?f.height:null,
                    marker=int.TryParse(f.marker,out var code)?code.ToString():null,
                    seq=f.schema==3?f.seq:null,windowMs=f.schema==3?f.windowMs:null,
                    p50Ms=f.schema==3?f.p50Ms:null,p95Ms=f.schema==3?f.p95Ms:null,
                    p99Ms=f.schema==3?f.p99Ms:null,seqGap=null};
            }
            catch(JsonException){}
        }
        return null;
    }
    internal async Task<ProbeStats> Read(string adb,string serial,string pkg,long uptime,CancellationToken cancel)
    {
        if (!Regex.IsMatch(serial,@"\A[A-Za-z0-9_-]{5,64}\z") ||
            !Regex.IsMatch(pkg,@"\A[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z0-9_]+)+\z"))
            return new(Error:"매핑 없음");
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        budget.CancelAfter(8500);
        var ct=budget.Token;
        await slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string target=serial;
            string config=Path.Combine(PerfHub.Root,"adb-transports.json");
            if(File.Exists(config) && new FileInfo(config).Length<65536)
            {
                var transports=JsonSerializer.Deserialize<Dictionary<string,string>>(await File.ReadAllTextAsync(config,ct));
                if(transports!=null && transports.TryGetValue(serial,out string? alias) &&
                    !string.IsNullOrEmpty(alias) && Regex.IsMatch(alias,@"\A[A-Za-z0-9_.:-]{3,160}\z")) target=alias;
            }
            async Task<string> Shell(params string[] args)
            {
                var start=new ProcessStartInfo(adb){UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-s",target,"shell"}.Concat(args)) start.ArgumentList.Add(arg);
                using var p=Process.Start(start) ?? throw new IOException();
                try
                {
                    var err=p.StandardError.ReadToEndAsync(ct);
                    var stdout=p.StandardOutput.ReadToEndAsync(ct);
                    await p.WaitForExitAsync(ct).ConfigureAwait(false);
                    await err.ConfigureAwait(false);
                    string result=await stdout.ConfigureAwait(false);
                    return p.ExitCode==0 && result.Length<=1048576 ? result.TrimEnd() : "";
                }
                finally {try {if(!p.HasExited) p.Kill();}catch(InvalidOperationException){}}
            }
            if ((await Shell("getprop","ro.serialno")).Trim()!=serial) return new(Error:"ADB 식별 불가");
            string pid=(await Shell("pidof",pkg)).Trim();
            if (!Regex.IsMatch(pid,@"^[0-9]{1,8}$")) return new(Error:"앱 PID 미확인");
            var mem=await Shell("dumpsys","meminfo",pid);
            var cpu=Cpu(await Shell("dumpsys","cpuinfo"),pid,pkg);
            var pss=mem.Contains("["+pkg+"]",StringComparison.Ordinal)?Pss(mem):null;
            var log=await Shell("logcat","-d","--pid="+pid,"-t","150","-v","raw","-s","XRPerfProbe:I");
            var xr=ParseWindow(log,uptime);
            if ((await Shell("pidof",pkg)).Trim()!=pid) return new(Error:"PID 변경");
            return new(cpu,pss,xr, cpu==null || pss==null || xr==null?"일부 미지원":null);
        }
        finally {slots.Release();}
    }
}
