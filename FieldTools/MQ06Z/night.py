"""Windows-only integration supervisor. No ADB, runtime setup, firewall or live LAN operations."""
import argparse, ctypes, datetime, hashlib, json, os, re, shutil, subprocess, sys, time, uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
LESSON="800x448-8"
# minutes, tile count, profile, simulated outage length (seconds), dark source 13
PLAN=[
 (5,13,LESSON,0,True),
 (4,2,LESSON,5,False),(4,2,LESSON,30,False),(5,2,LESSON,120,False),
 (240,2,"640x360-12",0,False),(180,4,LESSON,0,False),
 (80,8,LESSON,0,False),(40,13,LESSON,0,False),
 (27,16,"480x270-10",0,False),(15,16,LESSON,0,False)]
TARGET=hashlib.sha256(b"mq-simulator:303:12").hexdigest()[:16].upper()

def require(ok,msg):
    if not ok: raise ValueError(msg)

def validate(rows,resources,metrics,stage,elapsed,console):
    minutes,n,profile,outage,dark=stage
    seconds=minutes*60
    require(elapsed>=seconds,"wall duration short")
    require(re.search(r"RESULT total=1 passed=1 failed=0 output=.",console),"scenario result missing")
    require(rows and rows[-1]["ElapsedSeconds"]==seconds,"wrong final checkpoint")
    require(len(resources)>=seconds//6 and metrics["Count"]==len(resources),"resource sample count")
    require(resources[-1]["ElapsedSeconds"]>=seconds-15,"missing end of samples")
    for series,limit in ((resources,25),(rows,330 if seconds>=1800 else 55)):
        last=-1
        for point in series:
            at=point["ElapsedSeconds"]
            require(last<=at<=seconds and at-last<=limit,"gap or clock regression")
            last=at
    hit=False
    restored=False
    before=-1
    ids=None
    created=None
    for row in rows:
        devices=row["DeviceSnapshots"]
        current={d["DeviceId"] for d in devices}
        require(len(devices)==n and len(current)==n and all(current),"device coverage")
        if ids is None: ids=current
        require(ids==current,"unexpected identity change")
        if dark:
            require(TARGET in current,"source 13 missing")
            if created is None: created=row["CreatedPlayers"]
            require(row["PendingRecoveries"]==0,"unexpected recovery during dark test")
            require(created==row["CreatedPlayers"],"unexpected player creation during black-only input")
            for d in devices:
                if d["DeviceId"]!=TARGET:
                    require(d["NearBlackWarning"] is False,"warning leaked to healthy tile")
                elif d["NearBlackWarning"]:
                    require(d["NearBlackSamples"]>=3 and d["IsPlaying"] and not d["IsFrozen"],"invalid dark evidence")
                    hit=True
                    before=max(before,d["BrightSampleAt"])
                elif hit and d["BrightSampleAt"]>max(0,before):
                    restored=True
    end=rows[-1]
    require(end["PendingRecoveries"]==0,"pending recovery")
    for d in end["DeviceSnapshots"]:
        require(d["IsPlaying"] and not d["IsFrozen"] and d["HasVideoOutputEvidence"],"final playback lost")
        require(d["NearBlackWarning"] is False,"warning still active")
    if dark and not (hit and restored):
        raise MissingPicture("dark interval or visible recovery unproven")
    return dict(checkpoints=len(rows),samples=len(resources),darkRecovery=restored,
                maxPrivate=metrics["ManagerPrivateMaxBytes"],cpu=metrics["ManagerCpu"])

def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))

def save(path,data):
    tmp=path.with_suffix(".new")
    tmp.write_text(json.dumps(data,indent=2,ensure_ascii=False),encoding="utf-8")
    os.replace(tmp,path)

def execute(cmd,env,log,timeout):
    # Wrap the owned launcher in a unique job. No process-name lookup or shared service termination.
    from ctypes import wintypes as w
    k=ctypes.WinDLL("kernel32",use_last_error=True)
    for name,args,result in [
        ("CreateJobObjectW",[w.LPVOID,w.LPCWSTR],w.HANDLE),
        ("AssignProcessToJobObject",[w.HANDLE,w.HANDLE],w.BOOL),
        ("TerminateJobObject",[w.HANDLE,w.UINT],w.BOOL),
        ("CloseHandle",[w.HANDLE],w.BOOL),
        ("QueryInformationJobObject",[w.HANDLE,ctypes.c_int,w.LPVOID,w.DWORD,w.LPVOID],w.BOOL)]:
        fn=getattr(k,name); fn.argtypes=args; fn.restype=result
    job=k.CreateJobObjectW(None,None)
    if not job: raise ctypes.WinError(ctypes.get_last_error())
    try:
        # The child waits for one byte until assigned; no unowned launch on job failure.
        gate="import sys,subprocess; sys.exit(subprocess.call(sys.argv[1:],stdin=subprocess.DEVNULL) if sys.stdin.buffer.read(1)==b'1' else 3)"
        with log.open("xb") as out:
            p=subprocess.Popen([sys.executable,"-c",gate,*cmd],cwd=ROOT,env=env,stdin=subprocess.PIPE,
                stdout=out,stderr=subprocess.STDOUT)
            if not k.AssignProcessToJobObject(job,int(p._handle)):
                err=ctypes.get_last_error()
                p.stdin.close()
                p.wait(timeout=10)
                raise ctypes.WinError(err)
            try:
                p.stdin.write(b"1"); p.stdin.close()
                rc=p.wait(timeout=timeout)
                require(rc==0,"launcher exit "+str(rc))
                for _ in range(20):
                    # JOBOBJECT_BASIC_ACCOUNTING_INFORMATION.ActiveProcesses at byte 40.
                    info=ctypes.create_string_buffer(48)
                    if not k.QueryInformationJobObject(job,1,info,48,None):
                        raise ctypes.WinError(ctypes.get_last_error())
                    if int.from_bytes(info.raw[40:44],"little")==0: return
                    time.sleep(.5)
                raise ValueError("owned processes still running")
            finally:
                if not k.TerminateJobObject(job,125): raise ctypes.WinError(ctypes.get_last_error())
                p.wait(timeout=10)
    finally:
        k.CloseHandle(job)

# The original plan remains available. The gate is counted exactly once.
NIGHT12=[(m+(60 if n in (4,8) else 0),n,p,o,d) for m,n,p,o,d in PLAN]

class MissingPicture(ValueError):
    pass

def probe_summary(rows):
    final=rows[-1]
    events=[d.get("ProbeEvents") or {} for d in final["DeviceSnapshots"]]
    target=next((d.get("ProbeEvents") or {} for d in final["DeviceSnapshots"]
                 if d["DeviceId"]==TARGET),{})
    return dict(target=target,brightTiles=sum(e.get("bright",0)>0 for e in events),
                darkWrites=final.get("DarkWrites"),postDarkWrites=final.get("PostDarkWrites"))

def verify_gate(rows,summary):
    for key in ("darkWrites","postDarkWrites"):
        data=summary[key]
        if not data or len(data)!=13 or data[12]<=0 or any(data[:12]):
            raise MissingPicture("source evidence missing or misplaced: "+key)
    e=summary["target"]
    if not e.get("poll"): raise MissingPicture("no target status poll or trace")
    if not e.get("reserved"): raise MissingPicture("not admitted: inspect eligibility, output and FIFO")
    if not e.get("accepted"): raise MissingPicture("snapshot not accepted")
    if not e.get("callback"): raise MissingPicture("no matching snapshot callback")
    if e.get("dark",0)<3 or not e.get("suspect"):
        raise MissingPicture("dark series incomplete: inspect decoder, stale and reset counts")
    if summary["brightTiles"]!=13:
        raise MissingPicture("missing bright probe on one or more tiles")
    prior=None
    for r in rows:
        d=next(d for d in r["DeviceSnapshots"] if d["DeviceId"]==TARGET)
        if d["NearBlackWarning"] and r["DarkWrites"][12]>0 and r["PostDarkWrites"][12]==0:
            prior=d["BrightSampleAt"]
        if (prior is not None and r["PostDarkWrites"][12]>0 and not d["NearBlackWarning"]
                and d["NearBlackSamples"]==0 and d["BrightSampleAt"]>max(0,prior)):
            return
    raise MissingPicture("warning and fresh bright sample not aligned with source phases")

def run(correlation,quick,extended=False):
    require(os.name=="nt","Windows required")
    require(str(uuid.UUID(correlation))==correlation,"use canonical correlation UUID")
    require(shutil.which("dotnet"),"dotnet missing")
    agent=Path(os.environ.get("MQ_AGENT_ROOT",ROOT.parent/"MultiQuestAgent")).resolve()
    require((agent/"gradlew.bat").is_file(),"check MQ_AGENT_ROOT")
    require((ROOT/"18-RunLocalVideoIntegration.cmd").is_file(),"test runner missing")
    require(not os.environ.get("MQ_RTSP_TEST_ENDPOINT"),"external endpoint must be unset for this test")
    stamp=datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")+"-"+uuid.uuid4().hex[:6]
    local=ROOT/"Review"/correlation/"local"/stamp
    local.mkdir(parents=True,exist_ok=False)
    ignore=local.parent/".gitignore"
    if not ignore.exists(): ignore.write_text("*\n",encoding="ascii")
    print("local",local,flush=True)
    started=time.monotonic()
    result=dict(run=stamp,scope="smoke" if quick else "overnight",status="RUNNING",phases=[])
    if extended: result.update(scope="night12",gate="PENDING",plannedMinutes=720)
    report=local/"night.json"
    save(report,result)
    try:
        stages=NIGHT12 if extended else (PLAN[:1] if quick else PLAN)
        for i,stage in enumerate(stages,1):
            minutes,n,profile,outage,dark=stage
            require(shutil.disk_usage(local).free>=3*1024**3,"less than 3 GiB free")
            sub=local/("%02d"%i)
            sub.mkdir()
            env=os.environ.copy()
            env.update(MQ_MANAGER_ROOT=str(ROOT),MULTIQUEST_REPO=str(ROOT),MQ_AGENT_ROOT=str(agent),
                MQ_LOCAL_VIDEO_COUNT=str(n),MQ_LOCAL_VIDEO_PROFILE=profile,MQ_RESULTS_ROOT=str(sub),
                MQ_LOCAL_VIDEO_OUTPUT=str(sub/"video"),MQ_LOCAL_VIDEO_DURATION_MINUTES=str(minutes),
                MQ06Z_TEST_DARK_13="1" if dark else "0",MQ_RUN_ID=stamp+"-"+str(i))
            if extended: env["MQ06Z1_TRACE"]="1"
            env.pop("MQ_LOCAL_VIDEO_DURATION_SECONDS",None)
            args=["cmd.exe","/d","/c","18-RunLocalVideoIntegration.cmd"]
            if outage: args+=["--source-outage-seconds",str(outage)]
            print(i,stage,flush=True)
            row=dict(index=i,settings=stage,status="RUNNING")
            if extended:
                row["scope"]="gate" if dark else ("diagnostic" if result["gate"]=="FAIL" else "qualification")
            result["phases"].append(row)
            save(report,result)
            begin=time.monotonic()
            limit=min(minutes*60+420,(13 if extended else 11)*3600-(begin-started))
            require(limit>=minutes*60,"night budget exhausted")
            log=sub/"launcher.log"
            execute(args,env,log,limit)
            elapsed=time.monotonic()-begin
            base=sub/"video"/"local-video-runtime"
            rows=load(base/"checkpoints.json")
            row["elapsed"]=round(elapsed,3)
            if extended: row["probe"]=probe_summary(rows)
            try:
                row.update(validate(rows,load(base/"resource-samples.json"),
                    load(base/"performance-summary.json"),stage,elapsed,log.read_text(encoding="utf-8",errors="replace")))
                if extended and dark:
                    verify_gate(rows,row["probe"])
                    result["gate"]="PASS"
            except MissingPicture as error:
                if not (extended and i==1 and dark): raise
                try:
                    verify_gate(rows,row["probe"])
                except MissingPicture as detail:
                    row["detail"]=str(detail)
                row.update(status="FAIL",reason=str(error))
                result.update(gate="FAIL",status="DIAGNOSTICS_RUNNING")
                save(report,result)
                print("Gate failed. Independent non-dark diagnostics only.",row,flush=True)
                continue
            row.update(status="PASS",elapsed=round(elapsed,3))
            save(report,result)
        if extended and result["gate"]!="PASS":
            result.update(status="PARTIAL",reason="dark gate failed; non-dark diagnostics completed")
            return 2
        result["status"]="SMOKE_ONLY" if quick else "PASS"
        return 0
    except BaseException as e:
        result["status"]="INTERRUPTED" if isinstance(e,KeyboardInterrupt) else "FAILED"
        result["reason"]=str(e)[:400]
        if result["phases"] and result["phases"][-1]["status"]=="RUNNING":
            result["phases"][-1]["status"]=result["status"]
        raise
    finally:
        result["elapsed"]=round(time.monotonic()-started,3)
        save(report,result)
        print(result["status"],report,flush=True)

if __name__=="__main__":
    a=argparse.ArgumentParser()
    a.add_argument("--correlation")
    x=a.add_mutually_exclusive_group(required=True)
    x.add_argument("--plan",action="store_true")
    x.add_argument("--smoke",action="store_true")
    x.add_argument("--night",action="store_true")
    x.add_argument("--night12",action="store_true")
    x.add_argument("--plan12",action="store_true")
    b=a.parse_args()
    if b.plan:
        print(*PLAN,sep="\n")
        print(sum(p[0] for p in PLAN),"minutes")
    elif b.plan12:
        print(*NIGHT12,sep="\n")
        print(sum(p[0] for p in NIGHT12),"minutes")
    elif b.correlation: sys.exit(run(b.correlation,b.smoke,b.night12))
    else: a.error("--correlation required")
