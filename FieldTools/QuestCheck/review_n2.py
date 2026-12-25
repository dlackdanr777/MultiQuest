"""Offline review of the two-device 240 min local-video-runtime folder (dce3b62e)."""
import argparse
from datetime import datetime
import json
import math
from pathlib import Path
import re
import sys


def require(condition):
    if not condition:
        raise ValueError("unsupported, incomplete or inconsistent evidence")


def number(value, integer=False):
    require((type(value) is int or (not integer and type(value) is float))
            and 0 <= value <= 2**53-1)
    return value


def utc(row):
    # .NET may write 1..7 fractional digits. Python 3.9 accepts 3 or 6.
    raw = row["CapturedAtUtc"].replace("Z", "+00:00")
    require(re.fullmatch(r"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?\+00:00", raw))
    stamp = datetime.fromisoformat(re.sub(r"\.(\d+)",lambda m:"."+(m[1]+"000000")[:6],raw))
    require(stamp.tzinfo is not None)
    return stamp.timestamp()


def read(path):
    require(0 < path.stat().st_size <= 64*1024*1024)
    return json.loads(path.read_text(encoding="utf-8-sig"))


def cpu(values):
    ordered = sorted(values)
    return {"P50": ordered[math.ceil(len(values)*0.50)-1],
            "P95": ordered[math.ceil(len(values)*0.95)-1],
            "Average": sum(values)/len(values), "Maximum": ordered[-1]}


def resources(rows, summary, issues):
    require(isinstance(rows, list) and 0 < len(rows) <= 10000)
    elapsed = [number(r["ElapsedSeconds"], True) for r in rows]
    times = list(map(utc,rows))
    require(all(b >= a for a,b in zip(times,times[1:])))
    if elapsed != list(range(5,14400,5)):
        issues.add("resource_cadence")
    if any(abs((t-times[0])-(s-elapsed[0])) > 5 for t,s in zip(times,elapsed)):
        issues.add("resource_clock_drift")
    calc = {"Count":len(rows)}
    for role in ("Manager","Encoder"):
        calc[role+"Cpu"] = cpu([number(r[role+"CpuPercent"]) for r in rows])
        for metric in ("WorkingSet", "Private"):
            calc[role+metric+"MaxBytes"] = max(number(r[role+metric+"Bytes"],True) for r in rows)
    for metric in ("Handle","Thread"):
        calc["Manager"+metric+"Max"] = max(number(r["Manager"+metric+"Count"],True) for r in rows)
    for key,value in calc.items():
        if isinstance(value,dict):
            if any(not math.isclose(number(summary[key][k]),v,rel_tol=1e-9,abs_tol=1e-8)
                   for k,v in value.items()):
                issues.add("summary_"+key)
        elif number(summary[key],True) != value:
            issues.add("summary_"+key)
    return calc, times[0]-elapsed[0]


def pair(devices, keys):
    require(isinstance(devices,list) and len(devices)==2)
    mapped = {d["DeviceId"].upper():d for d in devices}
    require(set(mapped)==set(keys))
    return [mapped[k] for k in keys]


def native(d):
    return (d.get("IsPlaying") is True and d.get("IsFrozen") is False
            and d.get("HasVideoOutputEvidence") is True
            and d.get("VideoReadinessEvidence")=="NativeDecodedAndDisplayed")


def counters(d):
    return tuple(number(d[k],True) for k in
                 ("PlayerSessionGeneration","DecodedVideoBlocks","DisplayedPictures"))


def checkpoints(rows,keys,origin,issues):
    require(isinstance(rows,list) and 0 < len(rows) <= 200)
    pid = number(rows[0]["ManagerPid"],True)
    require(pid > 0)
    if [number(r["ElapsedSeconds"],True) for r in rows] != list(range(300,14401,300)):
        issues.add("checkpoint_cadence")
    generation = None
    for row in rows:
        require(row["ManagerPid"]==pid)
        sec = row["ElapsedSeconds"]
        if abs(utc(row)-origin-sec)>5:
            issues.add("checkpoint_clock")
        a,b = pair(row["DeviceSnapshots"],keys)
        if generation is None:
            generation = counters(a)[0]
        if counters(a)[0] != generation:
            issues.add("A_player_changed")
        if number(row["PendingRecoveries"],True):
            issues.add("checkpoint_pending")
        if not native(a):
            issues.add("A_checkpoint_output")
        if not (900<=sec<2445 or 3000<=sec<4845 or 5400<=sec<9045) and not native(b):
            issues.add("B_checkpoint_output")
    return pid,generation


def stream(path):
    require(0 < path.stat().st_size <= 512*1024*1024)
    with path.open(encoding="utf-8-sig") as file:
        for line in file:
            require(len(line)<=1024*1024)
            if line.strip():
                yield json.loads(line)


def video(rows,keys,pid,generation,origin,issues):
    # The manager isolation clock and runner clock start independently.
    spans, resume, stops = [], [], []
    start = last = prev_iso = None
    prev = [None,None]
    silence = [0,0]
    longest = [0,0]
    waiting = None
    blocked = stopped = False
    missing = peak = 0
    progress = [0,0]
    prior_stop_count = None
    last_pair = None
    for count,row in enumerate(rows,1):
        require(count <= 100000 and row["ManagerPid"]==pid and row["Mode"]=="ProductTile"
                and row["ProductTileStage"]=="Video")
        iso = number(row["IsolationSeconds"])
        t = utc(row)-origin
        if last is not None:
            require(t>last and iso>=prev_iso)
            if t-last>4:
                issues.add("video_gap")
                prev = [None,None]
                waiting = None
        prev_iso,last = iso,t
        if iso == 0 and start is None:
            continue
        if start is None:
            start = t-iso
            if abs(start)>45 or iso>5:
                issues.add("baseline_clock")
        if abs((t-start)-iso)>5:
            issues.add("isolation_clock")
        peak = max(peak,number(row["PendingRecoveries"],True))
        if len(row["Devices"]) != 2:
            missing += 1
            issues.add("missing_pair")
            prev = [None,None]
            waiting = None
            continue
        a,b = pair(row["Devices"],keys)
        last_pair = [a,b]
        require(type(b["ReceiveBlocked"]) is bool)
        if a.get("ReceiveBlocked") is not False:
            issues.add("A_receive_not_clear")
        if counters(a)[0] != generation:
            issues.add("A_player_changed")
        if b["ReceiveBlocked"] != blocked:
            blocked = not blocked
            if blocked:
                spans.append([iso,None])
                waiting = None
            else:
                spans[-1][1] = iso
                waiting = t
        if (b.get("StreamState")=="STOPPED") != stopped:
            stopped = not stopped
            if stopped:
                stops.append([t,None])
            else:
                stops[-1][1] = t
                waiting = t
        if stopped:
            value = b.get("SourceEncodedFrames")
            if value is None:
                issues.add("B_stop_source_unknown")
            else:
                value = number(value,True)
                if prior_stop_count is not None and value!=prior_stop_count:
                    issues.add("B_stop_counter_change")
            prior_stop_count = value
        else:
            prior_stop_count = None
        for i,d in enumerate((a,b)):
            now = counters(d)
            old = prev[i]
            active = not (i and (stopped or blocked))
            advancing = (active and native(d) and old is not None and old[0]==now[0]
                         and now[1]>old[1] and now[2]>old[2])
            if advancing:
                progress[i] += 1
            if i and advancing and waiting is not None:
                delay = t-waiting
                resume.append(round(delay,3))
                if delay>45:
                    issues.add("B_slow_resume")
                waiting = None
            if not active or advancing or old is None:
                silence[i] = t
            longest[i] = max(longest[i],t-silence[i])
            prev[i] = now if active else None
    require(start is not None)
    if not last_pair or not all(map(native,last_pair)) or row["PendingRecoveries"] != 0:
        issues.add("video_last_snapshot")
    if last < 14395 or last > 14460:
        issues.add("video_end_clock")
    for label,actual,expected,tolerance in (
            ("B_receive",spans,[(900,2400),(5400,9000)],15),
            ("B_simulated_stop",stops,[(3000,4800)],20)):
        if len(actual)!=len(expected) or any(
                z is None or abs(x-y)>tolerance or abs(z-w)>tolerance
                for (x,z),(y,w) in zip(actual,expected)):
            issues.add(label)
    if len(resume)!=3:
        issues.add("B_resume_evidence")
    for role,gap,advances in zip("AB",longest,progress):
        if gap>8 or not advances:
            issues.add(role+"_native_progress_gap")
    return dict(rows=count,missingPair=missing,peakPending=peak,nativeAdvanceObservationsAB=progress,
                B_receiveIsolationSeconds=spans,B_stoppedRunnerSeconds=stops,
                B_nativeResumeSeconds=resume,activeNativeGapSecondsAB=[round(x,3) for x in longest])


def review(root):
    issues = set()
    manifest = read(root/"manifest.json")
    require(manifest["count"]==2 and manifest["seed"]==303)
    require(manifest["kind"]=="multiquest-agent-simulator")
    require(all(r["source"]=="local-rtsp" and r["index"]==i and r["host"]=="127.0.0.1"
                for i,r in enumerate(manifest["agents"])))
    keys = [r["deviceId"].upper() for r in manifest["agents"]]
    require(len(keys)==len(set(keys))==2 and all(re.fullmatch("[0-9A-F]{16}",k)
            and k not in ("0"*16,"B2097CDCF576C50C") for k in keys))
    metrics,origin = resources(read(root/"resource-samples.json"),read(root/"performance-summary.json"),issues)
    rows = read(root/"checkpoints.json")
    pid,gen = checkpoints(rows,keys,origin,issues)
    evidence = video(stream(root/"manager"/"Video"/"receive.jsonl"),keys,pid,gen,origin,issues)
    return dict(scope="N2_LOCAL_ONLY",status="REVIEW" if issues else "CONSISTENT",
                findings=sorted(issues),resources=metrics,checkpoints=len(rows),video=evidence)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path,help="Completed local-video-runtime directory")
    args = parser.parse_args()
    try:
        result = review(args.root)
    except (OSError,ValueError,TypeError,KeyError,IndexError,AttributeError,OverflowError,RecursionError):
        print('{"scope":"N2_LOCAL_ONLY","status":"INCOMPLETE"}')
        return 2
    print(json.dumps(result,indent=2,allow_nan=False))
    return 1 if result["findings"] else 0


if __name__=="__main__":
    sys.exit(main())
