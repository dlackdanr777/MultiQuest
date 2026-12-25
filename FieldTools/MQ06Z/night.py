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
    if dark: require(hit and restored,"dark interval or visible recovery unproven")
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

def run(correlation,quick):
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
    report=local/"night.json"
    save(report,result)
    try:
        for i,stage in enumerate(PLAN[:1] if quick else PLAN,1):
            minutes,n,profile,outage,dark=stage
            require(shutil.disk_usage(local).free>=3*1024**3,"less than 3 GiB free")
            sub=local/("%02d"%i)
            sub.mkdir()
            env=os.environ.copy()
            env.update(MQ_MANAGER_ROOT=str(ROOT),MULTIQUEST_REPO=str(ROOT),MQ_AGENT_ROOT=str(agent),
                MQ_LOCAL_VIDEO_COUNT=str(n),MQ_LOCAL_VIDEO_PROFILE=profile,MQ_RESULTS_ROOT=str(sub),
                MQ_LOCAL_VIDEO_OUTPUT=str(sub/"video"),MQ_LOCAL_VIDEO_DURATION_MINUTES=str(minutes),
                MQ06Z_TEST_DARK_13="1" if dark else "0",MQ_RUN_ID=stamp+"-"+str(i))
            env.pop("MQ_LOCAL_VIDEO_DURATION_SECONDS",None)
            args=["cmd.exe","/d","/c","18-RunLocalVideoIntegration.cmd"]
            if outage: args+=["--source-outage-seconds",str(outage)]
            print(i,stage,flush=True)
            row=dict(index=i,settings=stage,status="RUNNING")
            result["phases"].append(row)
            save(report,result)
            begin=time.monotonic()
            limit=min(minutes*60+420,11*3600-(begin-started))
            require(limit>=minutes*60,"night budget exhausted")
            log=sub/"launcher.log"
            execute(args,env,log,limit)
            elapsed=time.monotonic()-begin
            base=sub/"video"/"local-video-runtime"
            row.update(validate(load(base/"checkpoints.json"),load(base/"resource-samples.json"),
                load(base/"performance-summary.json"),stage,elapsed,log.read_text(encoding="utf-8",errors="replace")))
            row.update(status="PASS",elapsed=round(elapsed,3))
            save(report,result)
        result["status"]="SMOKE_ONLY" if quick else "PASS"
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
    b=a.parse_args()
    if b.plan:
        print(*PLAN,sep="\n")
        print(sum(p[0] for p in PLAN),"minutes")
    elif b.correlation: run(b.correlation,b.smoke)
    else: a.error("--correlation required")
