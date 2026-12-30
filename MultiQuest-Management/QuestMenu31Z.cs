using System;
using System.Linq;
using System.Xml;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net;
using System.Text;

namespace MultiQuest_Management;

internal sealed class RepairSetup31Z(string message) : Exception(message) { }
internal enum Overlay31Z { Unknown, Hidden, Desktop, App, EndPanel, AppHidden }

internal static class QuestMenu31Z
{
    private const string Kiosk = "com.oculus.panelapp.kiosk";
    private const string Shell = "com.oculus.vrshell";
    private const string Placeholder = Shell+"/"+Shell+".FocusPlaceholderActivity";
    private const string Quick = "com.oculus.panelapp.settings/com.oculus.panelapp.quicksettings.QuickSettingsActivity";
    private static readonly string[] Allowed =
    {
        Shell+"/.HomeActivity", Shell+"/.FocusPlaceholderActivity",
        Shell+"/com.oculus.panelapp.controlbar.ControlBarActivity",
        Shell+"/com.oculus.panelapp.toasts.ToastsActivity",
        Kiosk+"/.KioskHomeActivity", Kiosk+"/.KioskDuiActivity",
        Quick, "com.oculus.panelapp.settings/.SettingsActivity",
        "tdg.MultiquestAgent/tdg.oculuswirelessadb.KeepAwakeActivity"
    };

    internal static Overlay31Z Read(string activities,string windows,string surfaces,string processes,
        string[] catalog,out string? active)
    {
        active=null;
        var top = activities.Split('\n').Where(l=>l.Contains("topResumedActivity=")).ToArray();
        var focus = windows.Split('\n').Where(l=>l.Contains("mCurrentFocus=Window")).ToArray();
        if (top.Length==0 || focus.Length!=1 || !surfaces.Contains("HomeActivity") ||
            !processes.Contains("com.oculus.vrshell") ||
            Regex.IsMatch(string.Join("\n",top)+"\n"+surfaces,
                "ShutdownConfirm|vralertservice|guardianactivity|permissioncontroller|trackinglost|thermalwarning|oc_dialog|trackinglostdialog",
                RegexOptions.IgnoreCase)) return Overlay31Z.Unknown;
        var components=top.Select(l=>Regex.Match(l,@"\bu0 (\S+) t\d+").Groups[1].Value).ToArray();
        var apps=components.Where(c=>!Allowed.Contains(c)).ToArray();
        if (apps.Length>1 || components.Distinct().Count()!=components.Length ||
            (apps.Length==0 && !components.Contains(Shell+"/.HomeActivity"))) return Overlay31Z.Unknown;
        string? activity=apps.SingleOrDefault();
        string? package=activity?.Split('/')[0];
        if (activity!=null && (!activity.Contains('/') || !catalog.Contains(package))) return Overlay31Z.Unknown;
        var processesByName=processes.Split('\n').Select(line=>line.Trim().Split(' ', '\t').Last().Split(':')[0])
            .Where(name=>catalog.Contains(name)).Distinct().ToArray();
        if (processesByName.Any(name=>name!=package)) return Overlay31Z.Unknown;
        if (package!=null && !Regex.IsMatch(processes,@"(?m)(?:^|\s)"+Regex.Escape(package)+@"\s*$"))
            return Overlay31Z.Unknown;
        active=package;
        string f=Regex.Match(focus[0],@"\bu0 (\S+)\}").Groups[1].Value;
        bool desktopFocus=f==Placeholder || f==Shell+"/"+Shell+".HomeActivity" ||
                          f==Kiosk+"/"+Kiosk+".KioskHomeActivity";
        bool bar=Regex.IsMatch(surfaces,@"AndroidPanelLayer-com\.oculus\.vrshell-controlbar\d+");
        bool quick=components.Contains(Quick), home=components.Contains(Kiosk+"/.KioskHomeActivity");
        bool panel=components.Contains(Kiosk+"/.KioskDuiActivity"), live=activity!=null;
        if (components.Contains("com.oculus.panelapp.settings/.SettingsActivity"))
            return !live && !home && !panel && desktopFocus && quick && bar ? Overlay31Z.Desktop : Overlay31Z.Unknown;
        if (activity!=null) activity=activity.Replace("/.","/"+package+".");
        if (!bar && !quick && !home && !panel && ((!live && desktopFocus) || (live && f==activity)))
            return live ? Overlay31Z.AppHidden : Overlay31Z.Hidden;
        if (!bar || !quick || !desktopFocus) return Overlay31Z.Unknown;
        if (live && (f==Placeholder || home)) return Overlay31Z.App;
        if (live || (!home && !panel)) return Overlay31Z.Unknown;
        if (!panel) return Overlay31Z.Desktop;
        return f==Placeholder ? Overlay31Z.EndPanel : Overlay31Z.Unknown;
    }

    internal sealed record Restart(string Package,int X,int Y);
    private readonly record struct Box(int L,int T,int R,int B)
    {
        public bool Contains(Box b)=>L<=b.L && T<=b.T && R>=b.R && B>=b.B;
        public static Box? Parse(XmlNode? n)
        {
            var m=Regex.Match(n?.Attributes?["bounds"]?.Value??"", @"^\[(\d{1,4}),(\d{1,4})\]\[(\d{1,4}),(\d{1,4})\]$");
            if (!m.Success) return null;
            int V(int i)=>int.Parse(m.Groups[i].Value,System.Globalization.CultureInfo.InvariantCulture);
            return V(1)<V(3) && V(2)<V(4) ? new Box(V(1),V(2),V(3),V(4)) : null;
        }
    }

    internal static Restart? RestartTarget(string xml,string[] catalog)
    {
        var doc=new XmlDocument { XmlResolver=null };
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit, MaxCharactersInDocument=2000000 });
        doc.Load(reader);
        string prefix="//node[@package='"+Kiosk+"'";
        var hits=doc.SelectNodes(prefix+" and @text='다시 시작' and @enabled='true']")!;
        if (hits.Count!=1) return null;
        var window=hits[0]!.SelectSingleNode("ancestor::window[1]");
        if (window==null) return null;
        var stops=window.SelectNodes("."+prefix+" and @text='중단' and @enabled='true']")!;
        if (stops.Count!=1) return null;
        Box? Bounds(XmlNode label)
        {
            var b=label.SelectSingleNode("ancestor::node[@clickable='true'][1]");
            if (b==null || b.Attributes?["package"]?.Value!=Kiosk || b.Attributes?["enabled"]?.Value!="true" ||
                b.SelectSingleNode("ancestor-or-self::node[@resource-id='end_session']")!=null ||
                Box.Parse(b) is not Box rect || Box.Parse(label) is not Box text || !rect.Contains(text) ||
                Box.Parse(b.SelectSingleNode("ancestor::node[last()]")) is not Box root ||
                !root.Contains(rect) || root.L!=0 || root.T!=0 || rect.R-rect.L>root.R/2 ||
                rect.B-rect.T>root.B/3) return null;
            return rect;
        }
        if (Bounds(hits[0]!) is not Box restart || Bounds(stops[0]!) is not Box stop ||
            restart.R>stop.L || Math.Max(restart.T,stop.T)>=Math.Min(restart.B,stop.B)) return null;

        // The kiosk app grid emits a package tile followed by a sibling TextView.
        var labels=window.SelectNodes("."+prefix+" and @class='android.widget.TextView' and @text!='']")!
            .Cast<XmlNode>().Where(n=>Box.Parse(n) is Box b && b.B<=restart.T)
            .Select(n=>n.Attributes!["text"]!.Value).ToArray();
        var matches=doc.SelectNodes(prefix+" and @class='android.widget.TextView' and @text!='']")!
            .Cast<XmlNode>().Where(n=>n.SelectSingleNode("ancestor::window[1]")!=window &&
                labels.Contains(n.Attributes!["text"]!.Value)).ToArray();
        if (matches.Length!=1 || labels.Count(x=>x==matches[0].Attributes!["text"]!.Value)!=1) return null;
        var tile=matches[0].SelectSingleNode("preceding-sibling::node[1]");
        string? pkg=tile?.Attributes?["resource-id"]?.Value;
        if (string.IsNullOrEmpty(pkg) || !catalog.Contains(pkg) ||
            tile?.Attributes?["package"]?.Value!=Kiosk || tile.Attributes?["clickable"]?.Value!="true" ||
            tile.Attributes?["enabled"]?.Value!="true" || Box.Parse(tile) is not Box icon ||
            Box.Parse(matches[0]) is not Box caption || caption.T<icon.B ||
            (caption.L+caption.R)/2<icon.L || (caption.L+caption.R)/2>icon.R) return null;
        return new Restart(pkg,(restart.L+restart.R)/2,(restart.T+restart.B)/2);
    }

    // Only an explicit menu request can start this sequence. Neither input is retried.
    internal static async Task<string> Run(Func<Task<Overlay31Z>> sample,
        Func<Task<Restart?>> checkButton, Func<Task<bool>> current, Func<string[],Task> send,
        Func<Task> settle, Func<Task<bool>> confirmRestart,
        Func<int, Task>? waitHidden = null)
    {
        const string changed="기기나 메뉴가 바뀌어 추가 입력을 취소했어요.";
        const string pending="다시 시작을 한 번 눌렀지만 프로그램 실행을 확인하지 못했어요. 헤드셋을 확인하세요.";
        var state=await sample();
        if (state is Overlay31Z.Hidden or Overlay31Z.AppHidden) return "이미 메뉴가 닫혀 있어요.";
        bool restart=state==Overlay31Z.EndPanel;
        if (restart)
        {
            var target=await checkButton();
            if (target==null || !await current() || await sample()!=Overlay31Z.EndPanel ||
                !await confirmRestart() || await checkButton()!=target || !await current() ||
                await sample()!=Overlay31Z.EndPanel)
                return "프로그램을 다시 시작하지 않았어요. 종료창과 등록된 앱을 확인하세요.";
            await send(new[]{"input","-d","0","tap",target.X.ToString(),target.Y.ToString()});
            // A temporary return to desktop is not proof of an app launch.
            for (int n=0;n<5;n++)
            {
                await settle();
                if (!await current()) return changed;
                state=await sample();
                if (state is not (Overlay31Z.AppHidden or Overlay31Z.App)) continue;
                if (await sample()!=state) return changed;
                if (state==Overlay31Z.AppHidden) return "프로그램이 다시 시작됐고 메뉴가 닫혀 있어요.";
                break;
            }
            if (state!=Overlay31Z.App) return pending;
        }
        if (state is not (Overlay31Z.Desktop or Overlay31Z.App))
            return "메뉴를 확인할 수 없어요. 헤드셋에서 진행 중인 작업과 경고를 확인하세요.";
        if (!await current() || await sample()!=state) return changed;
        await send(new[]{"input","-d","0","keyevent","125"});
        var expected = state == Overlay31Z.App ? Overlay31Z.AppHidden : Overlay31Z.Hidden;
        const string unconfirmed = "메뉴 숨김을 한 번 요청했어요. 헤드셋 화면을 확인하세요.";
        // 125는 토글이다. 지연된 창은 읽기만 반복하고 입력은 재전송하지 않는다.
        foreach (int delay in new[] { 450, 450, 750, 1350 })
        {
            if (waitHidden == null) await settle();
            else await waitHidden(delay);
            if (!await current()) return changed;
            var observed = await sample();
            if (observed == expected)
            {
                if (await sample() != expected) return unconfirmed;
                break;
            }
            if (observed != state || waitHidden == null || delay == 1350) return unconfirmed;
        }
        return restart ? "프로그램이 다시 시작됐고 메뉴가 닫혔어요." : "메뉴가 닫혔어요.";
    }

    private static string FindAdb()
    {
        foreach (string? root in new[]{ Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Android","Sdk") })
        {
            if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(root)) continue;
            string path=Path.Combine(root,"platform-tools","adb.exe");
            if (File.Exists(path)) return path;
        }
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string dir=entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(dir) || !string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)),
                "platform-tools", StringComparison.OrdinalIgnoreCase)) continue;
            string path=Path.Combine(dir,"adb.exe");
            if (File.Exists(path)) return path;
        }
        throw new RepairSetup31Z("관리자에게 Android SDK의 ADB 설치 경로를 확인해 달라고 요청하세요.");
    }

    internal static async Task<string> Repair(
        string host,
        string[] catalog,
        Func<Task<bool>> current,
        Func<Task<bool>> confirmRestart,
        CancellationToken token,
        string intent="menu",
        Action<Reality31Z>? observe=null,
        string? expectedPackage=null,
        Action<BackgroundEvidence31Z>? observeBackground=null,
        Action<BackgroundEvidence31Z>? trace = null,
        Action<Overlay31Z>? showMenu = null,
        Action<Reality31Z>? showPass = null)
    {
        if (!IPAddress.TryParse(host,out var ip) || ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)
            return "헤드셋의 Wi-Fi 주소를 확인할 수 없어요.";
        string adb=FindAdb();
        Task<string> Call(params string[] args)=>Execute(token,args);
        async Task<string> Execute(CancellationToken ct,params string[] args)
        {
            ct.ThrowIfCancellationRequested();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(6500);
            using var proc=new Process {StartInfo=new ProcessStartInfo(adb) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8 }};
            foreach (var arg in args) proc.StartInfo.ArgumentList.Add(arg);
            proc.Start();
            try
            {
                var stdout=proc.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderr=proc.StandardError.ReadToEndAsync(timeout.Token);
                await Task.WhenAll(stdout,stderr,proc.WaitForExitAsync(timeout.Token));
                if (proc.ExitCode!=0) throw new IOException();
                return await stdout;
            }
            finally { if (!proc.HasExited) proc.Kill(); }
        }
        async Task<bool> Matches(string serial) =>
            Regex.IsMatch(await Call("-s",serial,"shell","ip","-4","addr","show","wlan0"),
                @"\binet\s+"+Regex.Escape(ip.ToString())+@"/\d+\b");
        var devices=(await Call("devices")).Split('\n').Select(x=>x.Trim().Split('\t'))
            .Where(x=>x.Length==2 && x[1]=="device" && Regex.IsMatch(x[0],@"^[\w.:\-]+$")).ToArray();
        if (devices.Length>20) return "ADB 기기가 너무 많아 대상을 확인할 수 없어요.";
        string? found=null;
        foreach (var batch in devices.Chunk(2))
        {
            var matched = await Task.WhenAll(batch.Select(row => Matches(row[0])));
            for (int i = 0; i < batch.Length; i++)
            {
                if (!matched[i]) continue;
                if (found != null) return "같은 주소의 ADB 연결이 여러 개예요. 중복 연결을 확인하세요.";
                found = batch[i][0];
            }
        }
        if (found==null) return "이 기기의 ADB 연결을 찾지 못했어요. 관리 PC의 연결 승인을 확인하세요.";
        string id=found;
        Task<string> ShellCmd(params string[] words)=>Call(new[]{"-s",id,"shell"}.Concat(words).ToArray());
        string? pinned=null;
        async Task<(Overlay31Z State, string? Active)> ReadWindows()
        {
            // 기기별로 읽기 전용 조회 두 개만 겹친다. 확인 전후의 표본은 공유하지 않는다.
            var first = await Task.WhenAll(ShellCmd("dumpsys","activity","activities"),
                ShellCmd("dumpsys","window","displays"));
            var second = await Task.WhenAll(ShellCmd("dumpsys","SurfaceFlinger","--list"),
                ShellCmd("ps","-A"));
            var state = Read(first[0], first[1], second[0], second[1], catalog, out var app);
            return (state, app);
        }
        async Task<Overlay31Z> Snapshot()
        {
            showMenu?.Invoke(Overlay31Z.Unknown);
            var (state, active) = await ReadWindows();
            if (state == Overlay31Z.Desktop)
            {
                if (!SafePanel(await PanelXml(),false)) return Overlay31Z.Unknown;
                var final = await ReadWindows();
                if (final.State != state || final.Active != active) return Overlay31Z.Unknown;
            }
            if (intent=="launch" && (active==null || active!=expectedPackage)) return Overlay31Z.Unknown;
            if (intent=="stop" && active!=null) return Overlay31Z.Unknown;
            if (active!=null)
            {
                pinned??=active;
                if (pinned!=active) throw new OperationCanceledException();
            }
            showMenu?.Invoke(state);
            return state;
        }
        async Task<string> PanelXml()
        {
            string path="/data/local/tmp/MQ-"+Guid.NewGuid().ToString("N")+".xml";
            try
            {
                await ShellCmd("uiautomator","dump","--windows",path);
                return await Call("-s",id,"exec-out","cat",path);
            }
            finally
            {
                using var cleanup=new CancellationTokenSource(2000);
                await Execute(cleanup.Token,"-s",id,"shell","rm","-f",path);
            }
        }
        async Task<Restart?> Target()
        {
            if (intent is not ("menu" or "diagnose")) return null;
            var plan=RestartTarget(await PanelXml(),catalog);
            if (plan!=null) pinned??=plan.Package;
            return plan;
        }
        async Task<bool> Valid()=>await Matches(id) && await current();
        async Task<string> Hide(Action<Overlay31Z>? initial = null)
        {
            async Task<Overlay31Z> Observe()
            {
                var value = await Snapshot();
                initial?.Invoke(value);
                initial = null;
                return value;
            }
            return await Run(Observe,Target,Valid,
            async words=>{
                if (!await Valid()) throw new OperationCanceledException();
                await ShellCmd(words);
            },()=>Task.Delay(3000,token),confirmRestart,ms => Task.Delay(ms,token));
        }

        if (intent is "launch" or "connect" or "stop") return await Hide();
        if (intent=="menu") return await Hide();
        string prefix="";
        if (intent=="diagnose")
        {
            var start = Overlay31Z.Unknown;
            prefix = await Hide(value => start = value);
            if (start is not (Overlay31Z.Desktop or Overlay31Z.Hidden) ||
                await Snapshot()!=Overlay31Z.Hidden) return prefix;
            prefix+="\n";
        }
        const string unclear="패스스루 상태를 확인하지 못해 배경을 변경하지 않았어요. 헤드셋 홈에서 확인하세요.";
        var homeState=await Snapshot();
        bool buildSafe=(await ShellCmd(
            "getprop",
            "ro.build.version.incremental")).Trim()==
            "53145330044500520";
        bool valid=await Valid();
        async Task<(BackgroundEvidence31Z State,string Wake,long Now,string Log)> ReadPass()
        {
            string log=await Call("-s",id,"logcat","-b","main","-b","system","-d","-t","15000","-v","epoch",
                "CompositorVR:I","PreferenceListener:I","IStateMachineRecordKeeper:I","FullPassthroughController:V","[CT]:I","*:S");
            string power=await ShellCmd("dumpsys","power");
            var wake=Regex.Match(power,@"mLastWakeTime=(\d+) \((\d+) ms ago\)");
            if (!power.Contains("mWakefulness=Awake") || !wake.Success ||
                !long.TryParse(wake.Groups[2].Value,out long age) ||
                !long.TryParse((await ShellCmd("date","+%s")).Trim(),out long now))
                return (
                    Pass31Z.ReadEvidence("",0,0),
                    "",
                    0,
                    "");
            long pcNow=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var evidence=Pass31Z.ReadEvidence(log,now,age);
            return (evidence.WithSourceClock31Z(
                now,
                pcNow),wake.Groups[1].Value,now,log);
        }
        var a=await ReadPass();
        trace?.Invoke(a.State.WithMenuState31Z(homeState.ToString(),
            valid && buildSafe && (homeState is Overlay31Z.Hidden or Overlay31Z.Desktop)));
        if (intent=="query")
        {
            bool stable=await Valid() &&
                await Snapshot()==homeState;
            bool controlSafe=valid &&
                buildSafe &&
                stable &&
                homeState is Overlay31Z.Hidden or Overlay31Z.Desktop;
            var evidence=a.State.WithMenuState31Z(
                homeState.ToString(),
                controlSafe);
            if (valid && buildSafe)
            {
                observe?.Invoke(evidence.State);
                observeBackground?.Invoke(evidence);
            }
            return "";
        }
        if (homeState is not (Overlay31Z.Hidden or Overlay31Z.Desktop) ||
            (intent=="diagnose" && homeState!=Overlay31Z.Hidden) ||
            !valid || !buildSafe)
            return prefix+unclear;
        if (!Pass31Z.ShouldSend(intent,a.State,a.State))
        {
            if(a.State.CanControl)showPass?.Invoke(a.State.State);
            return prefix + (a.State.State == Reality31Z.Unknown ? unclear + "\n" + a.State.Reason :
                !a.State.CanControl ? "배경 전환을 보류했어요. " + a.State.Reason :
                a.State.State == Reality31Z.On ? "패스스루가 이미 켜져 있어요." : "가상 배경을 유지했어요.");
        }
        if (!SafePanel(await PanelXml(),homeState==Overlay31Z.Hidden) || !await Valid() || await Snapshot()!=homeState)
            return prefix+unclear;
        if (await Snapshot()!=homeState || !await Valid()) return prefix+unclear;
        var b=await ReadPass();
        trace?.Invoke(b.State.WithMenuState31Z(homeState.ToString(), valid && buildSafe));
        if (a.Wake!=b.Wake || b.Now<a.Now || b.Now-a.Now>15 ||
            !Pass31Z.ShouldSend(intent,a.State,b.State) || !await Valid()) return prefix+unclear;
        string reply=await ShellCmd("am","broadcast","-a","com.oculus.vrshell.intent.action.UPDATE_FULL_PASSTHROUGH",
            "-n","com.oculus.vrshell/.ShellControlBroadcastReceiver","--es","toggle_point","QuickActionMenu");
        await Task.Delay(4000,token);
        var after=await ReadPass();
        trace?.Invoke(after.State with { MenuState = "post-read", CanControl = false });
        var goal=b.State.State==Reality31Z.On ? Reality31Z.Off : Reality31Z.On;
        string transition=goal==Reality31Z.On ? "from 0 to value 1" : "from 1 to value 0";
        bool changed=after.Log.Split('\n').Except(b.Log.Split('\n')).Any(line=>
            line.Contains("isInFullPassthrough is updated "+transition) && line.Contains("QuickActionMenu"));
        if (!changed || after.Wake!=b.Wake || after.State.State!=goal || !await Valid() ||
            !reply.Contains("Broadcast completed")) return prefix+"전환을 한 번 요청했어요. 헤드셋에서 결과를 확인하세요.";
        showPass?.Invoke(goal);
        string result=goal==Reality31Z.On ? "패스스루를 켰어요." : "가상배경을 켰어요.";
        if (intent=="diagnose" && await Snapshot()==Overlay31Z.Desktop)
            result+="\n"+await Hide();
        return prefix+result;
    }

    internal static bool SafePanel(string xml,bool hidden)
    {
        var doc=new XmlDocument { XmlResolver=null };
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit, MaxCharactersInDocument=2000000 });
        doc.Load(reader);
        if (doc.SelectSingleNode("//window//node")==null ||
            Regex.IsMatch(xml,"oc_dialog|primary_button_short|룸에서 위치 찾기|추적 없이|과열|전원 끄기|Tracking Lost|PermissionController|ShutdownConfirm|KioskDuiActivity",RegexOptions.IgnoreCase))
            return false;
        if (hidden) return doc.SelectSingleNode("//node[@resource-id='passthrough_tile' or @resource-id='end_session']")==null;
        return doc.SelectNodes("//node[@package='com.oculus.panelapp.settings' and @resource-id='passthrough_tile']")!.Count==1 ||
            doc.SelectSingleNode("//node[@package='com.oculus.panelapp.kiosk' and @resource-id='kiosk_view']")!=null;
    }
}
