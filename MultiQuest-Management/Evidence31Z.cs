using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MultiQuest_Management;

internal readonly record struct VideoPoint31Z(long Ms,int Session,long Generation,long Lost,long Bytes,long Frames,int Fps);

internal sealed class VideoWatch31Z
{
    private VideoPoint31Z? previous;
    private long since, losses, firstFrame;
    private long cooldown;
    private bool attempted;
    private long cleanSince;
    public bool Suspect { get; private set; }

    internal void Reset()
    {
        previous=null;
        Suspect=false;
        since=losses=0;
    }

    // Samples use statistics time. Only the monotonic clock measures the lockout.
    private long priorTick;
    internal bool Add(VideoPoint31Z p) => Add(p,p.Ms);

    internal bool Add(VideoPoint31Z p,long now)
    {
        var prior=previous;
        long tick=priorTick;
        priorTick=now;
        if (attempted && tick>=cooldown && now-tick is >=500 and <=6500 &&
            prior is {} clean && p.Session==clean.Session && p.Generation==clean.Generation &&
            p.Ms-clean.Ms is >=500 and <=6500 && p.Lost==clean.Lost && p.Bytes>clean.Bytes &&
            p.Frames>clean.Frames && p.Fps==clean.Fps && p.Fps is >0 and <=120)
        {
            if (cleanSince==0) cleanSince=tick;
            if (now-cleanSince>=30000) attempted=false;
        }
        else cleanSince=0;
        if (prior is not {} a || p.Session!=a.Session || p.Generation!=a.Generation ||
            p.Fps!=a.Fps || p.Ms-a.Ms is <500 or >6500 || p.Bytes<=a.Bytes ||
            p.Frames<a.Frames || p.Lost<=a.Lost || p.Fps is <=0 or >120)
        {
            Reset();
            previous=p;
            return false;
        }
        previous=p;
        if (since==0) { since=a.Ms; firstFrame=a.Frames; }
        losses+=p.Lost-a.Lost;
        long elapsed=p.Ms-since;
        Suspect=elapsed>=4800 && p.Frames>firstFrame && losses*1000d>=0.70*p.Fps*elapsed;
        return Suspect;
    }

    internal bool CanProbe(long now) => Suspect && !attempted && now>=cooldown;

    internal bool Reserve(long now) => CanProbe(now) && MarkStarting(now);

    // The monitor may clear the sample window while waiting for the recovery gate.
    // Only the owner of the captured, revalidated session calls this on the dispatcher.
    internal bool MarkStarting(long now)
    {
        if (attempted || now<cooldown) return false;
        cleanSince=0;
        attempted=true;
        cooldown=now+120000;
        return true;
    }
}

internal enum Reality31Z { Unknown, On, Off }
internal enum BackgroundBasis31Z
{
    Unknown,
    Confirmed,
    LayerCorroborated,
    LayerOnly
}

internal readonly record struct BackgroundEvidence31Z(
    Reality31Z State,
    BackgroundBasis31Z Basis,
    bool CanControl,
    int LayerSamples,
    long LayerAgeMs,
    int? Pid,
    string Source,
    string Reason,
    long DeviceNowSeconds=0,
    long PcNowSeconds=0,
    long ClockSkewMs=0,
    string MenuState="")
{
    internal BackgroundEvidence31Z WithoutControl(string reason) =>
        this with
        {
            CanControl = false,
            Reason = reason
        };

    internal BackgroundEvidence31Z WithSourceClock31Z(
        long deviceNow,
        long pcNow) =>
        this with
        {
            DeviceNowSeconds=deviceNow,
            PcNowSeconds=pcNow,
            ClockSkewMs=(deviceNow-pcNow)*1000L
        };

    internal BackgroundEvidence31Z WithMenuState31Z(
        string menuState,
        bool controlSafe) =>
        this with
        {
            CanControl=CanControl && controlSafe,
            MenuState=menuState,
            Reason=controlSafe
                ? Reason
                : "메뉴 또는 홈 안전 조건 확인 필요"
        };
}

internal static class Pass31Z
{
    private readonly record struct Signal31Z(long AtMs,Reality31Z State);
    private readonly record struct Layer31Z(long AtMs,int Pid,int Layers);

    internal static Reality31Z Read(string log,long now,long awakeMs)
    {
        var evidence=ReadEvidence(log,now,awakeMs);
        return evidence.Basis==BackgroundBasis31Z.Confirmed
            ? evidence.State
            : Reality31Z.Unknown;
    }

    internal static BackgroundEvidence31Z ReadEvidence(
        string log,
        long now,
        long awakeMs)
    {
        if (awakeMs<4000 || now<1000000000)
        {
            return Unknown31Z("기상 상태를 아직 확인하지 못함");
        }

        // logcat is collected before date +%s. Use the upper bound of
        // that second for expiry, including the last partial second.
        long upperMs=now*1000L+999L;
        var latest=new Dictionary<string,Signal31Z>(
            StringComparer.Ordinal);
        var layers=new List<Layer31Z>();
        bool reverse=false;
        long transientAt = -1;
        long lastUsage = -1;
        int sourcePid = 0;
        bool blocked = false;
        long? previousLayerMs=null;
        foreach (string raw in log.Split('\n'))
        {
            string line=raw.Trim();
            if (!TryHeader31Z(line,out long atMs,out int pid) ||
                atMs>upperMs || upperMs-atMs>90000L ||
                now*1000L-atMs+1000L>=awakeMs)
                continue;

            if (line.Contains(
                    "CompositorVR: Passthrough usage state changed:",
                    StringComparison.Ordinal))
            {
                // 경계, 마스크, 투사 또는 알 수 없는 사용자는 홈 복귀로 해제하지 않는다.
                if (atMs <= lastUsage || (sourcePid != 0 && pid != sourcePid))
                    blocked = true;
                sourcePid = pid;
                lastUsage = atMs;
                if (!TryShell31Z(line, out _))
                {
                    if (Regex.IsMatch(line, @"usage state changed: (?:app 1, guardian 0, shell 0, system 0|app 0, guardian 0, shell 0, system 1), mask 0, surface_proj 0$"))
                        transientAt = atMs;
                    else
                        blocked = true;
                }
                if (TryShell31Z(line,out Reality31Z shell))
                    KeepLatest31Z(latest,"shell",new(atMs,shell));
            }
            if (line.Contains(
                    "PreferenceListener: Preference 'is_displaying_passthrough_content'",
                    StringComparison.Ordinal) &&
                TrySuffix31Z(line,"set to ",out Reality31Z pref))
                KeepLatest31Z(latest,"pref",new(atMs,pref));
            if (line.Contains(
                    "EnvironmentLoad: Transition",
                    StringComparison.Ordinal) &&
                TryScene31Z(line,out Reality31Z scene))
                KeepLatest31Z(latest,"scene",new(atMs,scene));
            if (line.Contains(
                    "isInFullPassthrough is updated from",
                    StringComparison.Ordinal) &&
                TryChange31Z(line,out Reality31Z change))
                KeepLatest31Z(latest,"change",new(atMs,change));

            if (!line.Contains(
                    "GetUpdatedLayerState",
                    StringComparison.Ordinal))
                continue;
            var match=Regex.Match(
                line,
                @"PT is:\s+([A-Z]+)\s+numLayers:\s+(\d+)\s*$",
                RegexOptions.CultureInvariant);
            if (!match.Success ||
                !int.TryParse(
                    match.Groups[2].Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int layerCount) || pid<=0)
                return Unknown31Z("레이어 표본 형식 또는 PID 미확인");
            if (!string.Equals(
                    match.Groups[1].Value,
                    "ON",
                    StringComparison.Ordinal))
            {
                return Unknown31Z("PT OFF 독립 표본");
            }
            if (previousLayerMs.HasValue &&
                atMs<previousLayerMs.Value)
                reverse=true;
            previousLayerMs=atMs;
            if (layers.Any(x=>x.AtMs==atMs && x.Pid==pid &&
                x.Layers==layerCount))
                continue;
            layers.Add(new(atMs,pid,layerCount));
        }

        Reality31Z independent=Independent31Z(latest);
        bool confirmed=latest.TryGetValue("shell",out var shellSignal) &&
            latest.TryGetValue("pref",out var prefSignal) &&
            latest.TryGetValue("scene",out var sceneSignal) &&
            shellSignal.State!=Reality31Z.Unknown &&
            shellSignal.State==prefSignal.State &&
            shellSignal.State==sceneSignal.State &&
            (!latest.TryGetValue("change",out var changeSignal) ||
                changeSignal.State==shellSignal.State);
        if (blocked)
            return Unknown31Z(
                "시스템 또는 혼합현실 레이어 사용 신호");

        var layer=LayerCandidate31Z(
            layers,
            reverse,
            now,
            out string layerReason);
        if (transientAt >= 0)
        {
            // 과거 앱/시스템 사용 기록은 복귀 후 켜짐 판단에만 예외를 허용한다.
            if (!confirmed || shellSignal.State != Reality31Z.On ||
                shellSignal.AtMs <= transientAt || shellSignal.AtMs != lastUsage ||
                !latest.TryGetValue("scene", out var homeScene) ||
                homeScene.AtMs < shellSignal.AtMs ||
                sourcePid <= 0 || layer is not { Layers: 1 } current || current.Pid != sourcePid ||
                layers.TakeLast(3).Any(x => x.AtMs <= homeScene.AtMs || x.Layers != 1))
                return Unknown31Z("앱 또는 시스템 사용 후 홈 복귀 확인 대기");
        }
        if (layer==null)
        {
            // Invalid samples must veto older transition evidence.
            if (confirmed && layers.Count==0)
                return new(
                    shellSignal.State,
                    BackgroundBasis31Z.Confirmed,
                    true,
                    0,
                    -1,
                    null,
                    "confirmed",
                    "확정 패스스루 신호");
            return Unknown31Z(layerReason);
        }

        var point=layer.Value;
        Reality31Z candidate=point.Layers==0
            ? Reality31Z.Off
            : Reality31Z.On;
        long age=Math.Max(0L,upperMs-point.AtMs);
        if (point.Layers is <0 or >1)
            return Unknown31Z("레이어 수가 0/1이 아님");
        if (independent!=Reality31Z.Unknown &&
            independent!=candidate)
        {
            return Unknown31Z(
                "최신 독립 신호와 레이어 후보가 충돌");
        }
        if (confirmed)
        {
            return new(
                shellSignal.State,
                BackgroundBasis31Z.Confirmed,
                true,
                LayerSamples:layers
                    .Count(x=>x.Pid==point.Pid &&
                        x.AtMs<=point.AtMs),
                LayerAgeMs:age,
                Pid:point.Pid,
                Source:transientAt >= 0 ? "home-return" : "confirmed",
                Reason:"확정 신호와 레이어 후보가 일치");
        }
        if (independent!=Reality31Z.Unknown)
        {
            return new(
                candidate,
                BackgroundBasis31Z.LayerCorroborated,
                true,
                LayerSamples:Math.Min(3,layers.Count(
                    x=>x.Pid==point.Pid)),
                LayerAgeMs:age,
                Pid:point.Pid,
                Source:"ct-independent",
                Reason:"레이어 후보와 독립 신호가 일치");
        }
        return new(
            candidate,
            BackgroundBasis31Z.LayerOnly,
            false,
            LayerSamples:Math.Min(3,layers.Count(
                x=>x.Pid==point.Pid)),
            LayerAgeMs:age,
            Pid:point.Pid,
            Source:"ct-layers",
            Reason:"레이어 후보만 있고 독립 확인 필요");
    }

    private static BackgroundEvidence31Z Unknown31Z(string reason) =>
        new(
            Reality31Z.Unknown,
            BackgroundBasis31Z.Unknown,
            false,
            0,
            -1,
            null,
            "unknown",
            reason);

    private static bool TryHeader31Z(
        string line,
        out long atMs,
        out int pid)
    {
        atMs=0;
        pid=0;
        var match=Regex.Match(
            line,
            @"^\s*(\d+\.\d+)\s+(\d+)\s+\d+");
        if (match.Success)
        {
            return decimal.TryParse(
                    match.Groups[1].Value,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out decimal epoch) &&
                int.TryParse(
                    match.Groups[2].Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out pid) &&
                (atMs=(long)(epoch*1000m))>0;
        }
        match=Regex.Match(
            line,
            @"^\s*(\d+\.\d+)\s+");
        pid=-1;
        return match.Success &&
            decimal.TryParse(
                match.Groups[1].Value,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal epochWithoutPid) &&
            (atMs=(long)(epochWithoutPid*1000m))>0;
    }

    private static bool TryShell31Z(
        string line,
        out Reality31Z state)
    {
        var match=Regex.Match(
            line,
            @"app 0, guardian 0, shell ([01]), system 0, mask 0, surface_proj 0$",
            RegexOptions.CultureInvariant);
        state=match.Success
            ? match.Groups[1].Value=="1"
                ? Reality31Z.On
                : Reality31Z.Off
            : Reality31Z.Unknown;
        return match.Success;
    }

    private static bool TrySuffix31Z(
        string line,
        string token,
        out Reality31Z state)
    {
        state=line.EndsWith(
                token+"1",
                StringComparison.Ordinal)
            ? Reality31Z.On
            : line.EndsWith(
                token+"0",
                StringComparison.Ordinal)
                ? Reality31Z.Off
                : Reality31Z.Unknown;
        return state!=Reality31Z.Unknown;
    }

    private static bool TryScene31Z(
        string line,
        out Reality31Z state)
    {
        state=Reality31Z.Unknown;
        if (line.Contains(
                "ShowingNoneOrEnvironment -> ShowingPassthrough",
                StringComparison.Ordinal))
            state=Reality31Z.On;
        else if (line.Contains(
                "ShowingPassthrough -> ShowingNoneOrEnvironment",
                StringComparison.Ordinal))
            state=Reality31Z.Off;
        return state!=Reality31Z.Unknown;
    }

    private static bool TryChange31Z(
        string line,
        out Reality31Z state)
    {
        var match=Regex.Match(
            line,
            @"to value ([01])\b",
            RegexOptions.CultureInvariant);
        state=match.Success
            ? match.Groups[1].Value=="1"
                ? Reality31Z.On
                : Reality31Z.Off
            : Reality31Z.Unknown;
        return match.Success;
    }

    private static void KeepLatest31Z(
        IDictionary<string,Signal31Z> values,
        string key,
        Signal31Z value)
    {
        if (!values.TryGetValue(key,out var current) ||
            value.AtMs>=current.AtMs)
            values[key]=value;
    }

    private static Reality31Z Independent31Z(
        IReadOnlyDictionary<string,Signal31Z> values)
    {
        var present=values.Values
            .Where(x=>x.State!=Reality31Z.Unknown)
            .Select(x=>x.State)
            .Distinct()
            .ToArray();
        return present.Length==1
            ? present[0]
            : Reality31Z.Unknown;
    }

    private static Layer31Z? LayerCandidate31Z(
        IReadOnlyList<Layer31Z> values,
        bool reverse,
        long now,
        out string reason)
    {
        if (reverse)
        {
            reason="레이어 표본 시각 역순";
            return null;
        }
        if (values.Count<3)
        {
            reason="레이어 표본 3개 미만";
            return null;
        }
        int pid=values[^1].Pid;
        if (values.Any(x=>x.Pid!=pid))
        {
            reason="레이어 PID 변경";
            return null;
        }
        var recent=values
            .Where(x=>x.Pid==pid)
            .TakeLast(3)
            .ToArray();
        var distinct=recent
            .Select(x=>x.Layers)
            .Distinct()
            .ToArray();
        if (distinct.Length!=1 || distinct[0] is <0 or >1)
        {
            reason="레이어 값 혼합 또는 범위 초과";
            return null;
        }
        for (int index=1;index<recent.Length;index++)
        {
            long gap=recent[index].AtMs-recent[index-1].AtMs;
            if (gap is <1000 or >3500)
            {
                reason="레이어 표본 간격이 1~3.5초 범위 밖";
                return null;
            }
        }
        if (now*1000L+999L-recent[^1].AtMs is <0 or >4000)
        {
            reason="마지막 레이어 표본이 4초 초과";
            return null;
        }
        reason="레이어 연속 표본 일치";
        return recent[^1];
    }

    internal static bool ShouldSend(string intent, Reality31Z a, Reality31Z b) =>
        a==b && ((a==Reality31Z.Off && intent is "diagnose" or "real") ||
                  (a==Reality31Z.On && intent=="virtual"));

    internal static bool ShouldSend(
        string intent,
        BackgroundEvidence31Z a,
        BackgroundEvidence31Z b) =>
        a.CanControl && b.CanControl && a.Pid==b.Pid &&
        ShouldSend(intent,a.State,b.State);
}

internal sealed class AutoPlayer31Z
{
    private readonly Func<bool> _current;
    private readonly VideoWatch31Z _video;
    private readonly Action<string> _log;
    internal bool Started { get; private set; }
    internal bool Verified { get; set; }
    internal long? ValidatedAt { get; set; }
    internal string Reason { get; set; } = "preflight";

    internal AutoPlayer31Z(Func<bool> current, VideoWatch31Z video, Action<string> log)
    {
        _current = current;
        _video = video;
        _log = log;
    }

    internal bool Current() => _current();

    internal bool Begin(long now)
    {
        if (Started || !Current()) return false;
        if (ValidatedAt is not long at || now-at is <0 or >3500)
        {
            Reason="expired_preflight";
            return false;
        }
        if (!_video.MarkStarting(now)) return false;
        Started=true;
        Reason="player";
        _log("starting");
        return true;
    }

    internal string Result => !Started ? "deferred" : Verified ? "verified" : "failed";
}
