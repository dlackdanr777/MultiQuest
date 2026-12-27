"""MQ-07 local runner. No installation, ADB, LAN discovery or mutation of MQ-06Z."""
import argparse
import contextlib
import ctypes
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import time
import uuid
from policy import BIN, INTEGRATION, HTTP, VIDEO, MODES, CASES, impact, check_text, can_reuse

ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/"TestResults"/"MQ07"
ART=Path("TestArtifacts/mq07")
sys.path.insert(0,str(ROOT/"FieldTools"/"MQ06Z"))
import night
import guards
import handoff

LONG=tuple("stage%02d"%n for n in range(1,11))
VIDEO.update(zip(LONG,night.NIGHT12,strict=True))
MODES["overnight"]=LONG
def available():
    return ("perf","xr") if (ROOT/(BIN["xr"]+".csproj")).is_file() else ("perf",)

def planned(old):
    plan=old["plan"]
    if not isinstance(plan,list) or not plan or not all(isinstance(t,str) for t in plan):return False
    if len(set(plan))!=len(plan) or not set(plan)<=set(MODES["stress"]+("perf","xr")):return False
    if plan==list(LONG):return False
    return old.get("planHash")==digest([old["run"],plan,old["fingerprint"]])

def process_alive(pid):
    if os.name!="nt":return True
    if not isinstance(pid,int) or pid<=0:return True
    kernel=ctypes.WinDLL("kernel32",use_last_error=True)
    kernel.OpenProcess.argtypes=[ctypes.c_ulong,ctypes.c_int,ctypes.c_ulong]
    kernel.OpenProcess.restype=ctypes.c_void_p
    kernel.CloseHandle.argtypes=[ctypes.c_void_p]
    handle=kernel.OpenProcess(0x1000,False,pid)
    if handle:
        kernel.CloseHandle(handle)
        return True
    return ctypes.get_last_error()!=87


def digest(data):
    return hashlib.sha256(json.dumps(data,sort_keys=True,separators=(",",":")).encode()).hexdigest()

def sha(file):
    h=hashlib.sha256()
    with file.open("rb") as f:
        for block in iter(lambda:f.read(1048576),b""):
            h.update(block)
    return h.hexdigest()

def git(*args):
    return subprocess.check_output(["git",*args],cwd=ROOT).decode("utf-8")

def paths(*args):
    return [p for p in git(*args).split("\0") if p]

def relevant(p):
    return p.split("/")[0].lower() not in {"testresults","testartifacts","review",".vs"}

def changes(base):
    ref=git("rev-parse","--verify","--end-of-options",base+"^{commit}").strip()
    delta=paths("diff","--no-renames","--name-only","-z",ref,"--")
    delta+=paths("ls-files","--others","--exclude-standard","-z")
    return ref,sorted(set(p for p in delta if relevant(p)))

def source():
    items=paths("ls-files","-z","--cached","--others","--exclude-standard")
    stamp=[]
    for p in sorted(set(items)):
        if not relevant(p): continue
        f=ROOT/p
        if f.is_symlink() or f.is_dir(): raise ValueError("untracked dependency boundary: "+p)
        stamp.append((p,sha(f) if f.is_file() else "missing"))
    if not stamp: raise ValueError("empty source set")
    return digest([git("rev-parse","HEAD").strip(),stamp])

def binary_stamp(folder):
    return digest([(p.relative_to(folder).as_posix(),sha(p))
                   for p in sorted(folder.rglob("*")) if p.is_file()])

def read(path):
    try: return night.load(path)
    except (OSError,ValueError): return None

def run_id(s):
    if not re.fullmatch("[a-f0-9]{32}",s): raise ValueError("expected 32 hex run id")
    return s

def valid_baseline(prior):
    try:
        if not re.fullmatch("[a-f0-9]{40}",prior["head"]):return False
        path=OUT/run_id(prior["run"])/"report.json"
        state=read(path)
        return (sha(path)==prior["hash"] and state["state"]=="COMPLETE" and
                state["run"]==prior["run"] and state["head"]==prior["head"] and
                set(MODES["integration"]+available())<=set(state["plan"]) and
                [s["task"] for s in state["steps"] if s["state"]=="PASS"]==state["plan"])
    except (KeyError,ValueError,TypeError,OSError):return False

def selection(opts):
    if opts.resume:
        old=read(OUT/run_id(opts.resume)/"report.json")
        if not old or old["state"] not in ("FAILED","INTERRUPTED","RUNNING"):
            raise ValueError("resume requires an incomplete MQ07 run")
        if old.get("plan")==list(LONG):
            raise ValueError("overnight 720-minute runs cannot resume")
        if "pid" not in old or process_alive(old["pid"]):
            raise ValueError("original process is still running or PID evidence is unavailable")
        if old.get("invalidated") or old.get("run")!=opts.resume or not old.get("fingerprint"):
            raise ValueError("checkpoint not reusable; create a new plan")
        plan=old["plan"]
        if not planned(old):
            raise ValueError("invalid prior plan")
        return tuple(plan),["resume"],old
    if opts.case: return CASES[opts.case],["case-"+opts.case],None
    if opts.mode=="auto":
        base=opts.base
        if not base:
            prior=read(OUT/"baseline.json")
            if not valid_baseline(prior):
                return MODES["integration"]+available(),["no-verified-clean-baseline"],None
            base=prior["head"]
        ref,delta=changes(base)
        plan,why=impact(delta)
        if "shared-or-unknown" in why: plan=tuple(dict.fromkeys(plan+available()))
        if "xr" in plan and "xr" not in available():
            if any(p.lower().startswith("fieldtools/xr03/") for p in delta):
                raise ValueError("XR03 files changed but check project missing")
            plan=tuple(t for t in plan if t!="xr")
        return plan,[ref,*why],None
    return MODES[opts.mode],[opts.mode],None

@contextlib.contextmanager
def exclusive():
    import msvcrt
    OUT.mkdir(parents=True,exist_ok=True)
    if not (OUT/".gitignore").exists(): (OUT/".gitignore").write_text("*\n",encoding="ascii")
    with (OUT/"run.lock").open("a+b") as f:
        if not f.tell(): f.write(b"x"); f.flush()
        f.seek(0)
        msvcrt.locking(f.fileno(),msvcrt.LK_NBLCK,1)
        try: yield
        finally:
            f.seek(0)
            msvcrt.locking(f.fileno(),msvcrt.LK_UNLCK,1)

def evidence(folder,task,elapsed):
    text=(folder/"stdout.log").read_text(encoding="utf-8",errors="replace")
    files=[folder/"stdout.log"]
    if task not in VIDEO:
        data={"passed":check_text(task,text)}
        if task=="picture" and hasattr(night,"verify_gate") and data["passed"]<32:
            raise ValueError("missing Z1 ownership tests")
    else:
        base=folder/"video"/"local-video-runtime"
        files.extend(base/x for x in ("checkpoints.json","resource-samples.json","performance-summary.json"))
        rows,resources,metrics=[night.load(p) for p in files[1:]]
        data=night.validate(rows,resources,metrics,VIDEO[task],elapsed,text)
        if any(row.get("ManagerPid",0)<=0 or row.get("PendingRecoveries")!=0 for row in rows):
            raise ValueError("invalid manager or pending recovery")
        if len({row["ManagerPid"] for row in rows})!=1:
            raise ValueError("unexpected manager change")
        if task in ("dark13","stage01"):
            data["probe"]=night.probe_summary(rows)
            night.verify_gate(rows,data["probe"])
        if task=="stage05":
            data["phase_counts"]={}
            for row in rows:
                label=handoff.observe([row])
                data["phase_counts"][label]=data["phase_counts"].get(label,0)+1
            handoff.validate_isolation(rows)
    return data,digest([sha(p) for p in files])

def recover(entry,task,key,resume):
    if not can_reuse(entry,key,time.time(),resume=resume) or entry.get("task")!=task:
        return None
    try:
        folder=OUT/run_id(entry["origin"])/task
        if not 0<=entry["elapsed"]<86400: return None
        data,stamp=evidence(folder,task,entry["elapsed"])
        if stamp==entry["proof"] and data==entry["data"]: return entry
    except (OSError,KeyError,IndexError,TypeError,ValueError,StopIteration):
        pass
    return None

def arguments(task,dll,folder,ffmpeg):
    args=["dotnet",str(dll)]
    timeout=300
    if task in HTTP:
        args+=["--suite",task,"--count","16","--output",str(folder/"http")]
        timeout=900
    if task in VIDEO:
        m,count,profile,outage,_=VIDEO[task]
        args+=["--suite","local-video","--count",str(count),"--profile",profile,
               "--duration-minutes",str(m),"--output",str(folder/"video"),"--ffmpeg",ffmpeg]
        if outage: args+=["--source-outage-seconds",str(outage)]
        timeout=m*60+420
    return args,timeout

def build(project,folder,env):
    # Only repository constants are passed through cmd. User paths go to direct argv.
    args=["cmd.exe","/d","/c","TestTools\\BuildDotNet.cmd",project+".csproj",
          "--configuration","Debug","--artifacts-path",str(ART),"--nologo","--disable-build-servers"]
    night.execute(args,env,folder/"build.log",1200)
    name=Path(project).name
    directory=ROOT/ART/"bin"/name/"debug"
    dll=directory/(name+".dll")
    if not dll.is_file(): raise FileNotFoundError(dll)
    if project==INTEGRATION and not (directory/"MultiQuest-Management.exe").is_file():
        raise ValueError("missing test manager")
    return dll,binary_stamp(directory)

def execute(plan,why,old,fresh):
    rid=uuid.uuid4().hex
    run=OUT/rid
    run.mkdir()
    report=run/"report.json"
    started=time.monotonic()
    state=dict(run=rid,plan=list(plan),selection=why,state="RUNNING",steps=[],builds=0,
               prior=old["run"] if old else None,pid=os.getpid())
    print(report,flush=True)
    night.save(report,state)
    try:
        if os.environ.get("MQ_RTSP_TEST_ENDPOINT"): raise ValueError("unset external endpoint")
        state["static"]=guards.inspect(ROOT)
        env=os.environ.copy()
        env.update(MQ_MANAGER_ROOT=str(ROOT),MULTIQUEST_REPO=str(ROOT),MQ06Z_TEST_DARK_13="0")
        video=bool(set(plan)&set(VIDEO))
        ff=""
        if video:
            ff=shutil.which(env.get("MQ_LOCAL_VIDEO_FFMPEG") or "ffmpeg") or ""
            if not ff: raise ValueError("FFmpeg missing")
            if ("dark13" in plan or "stage01" in plan) and not hasattr(night,"verify_gate"):
                raise ValueError("Z1 gate unavailable; preserve ongoing Z1 and retry after integration")
        for k in ("MQ_LOCAL_VIDEO_DURATION_MINUTES","MQ_LOCAL_VIDEO_DURATION_SECONDS","MQ_LOCAL_VIDEO_OUTPUT","MQ_LOCAL_VIDEO_COUNT","MQ_LOCAL_VIDEO_PROFILE"):
            env.pop(k,None)
        sdk=subprocess.check_output(["dotnet","--info"],cwd=ROOT)
        baseline=source()
        fingerprint=digest([baseline,platform.platform(),platform.node(),sys.version,
                            hashlib.sha256(sdk).hexdigest(),str(ROOT),ff,sha(Path(ff)) if ff else "",
                            {k:v for k,v in env.items() if k.startswith(("MQ_","DOTNET_","NUGET_","LANG"))}])
        state["fingerprint"]=fingerprint
        state["planHash"]=digest([rid,list(plan),fingerprint])
        state["head"]=git("rev-parse","HEAD").strip()
        if old and old.get("fingerprint")!=fingerprint:
            state["invalidated"]=True
            raise ValueError("inputs changed; new plan required")
        previous={s["task"]:s for s in old["steps"]} if old else {}
        built={}
        for task in plan:
            if shutil.disk_usage(run).free<3*1024**3: raise ValueError("less than 3 GiB free")
            folder=run/task
            folder.mkdir()
            step=dict(task=task,state="RUNNING",origin=rid)
            state["steps"].append(step)
            night.save(report,state)
            print(task,flush=True)
            project=BIN.get(task,INTEGRATION)
            # A cached pure result never launches a prior binary. Check it and its
            # log before skipping a build. Real runners are built at least once.
            if not fresh and not old and task in ("virtual","picture","lesson"):
                prior=read(OUT/(task+".json"))
                directory=ROOT/ART/"bin"/Path(project).name/"debug"
                if prior and directory.is_dir():
                    prior_key=digest([fingerprint,binary_stamp(directory),task,None])
                    hit=recover(prior,task,prior_key,False)
                    if hit:
                        step.update(hit)
                        step["reuse"]="cache"
                        night.save(report,state)
                        print(task,"REUSED",hit["origin"],flush=True)
                        continue
            cache=OUT/(task+".json")
            if task in ("virtual","lesson","picture") and not old:
                night.save(cache,{"state":"INVALIDATED"})
            step["operation"]="build"
            night.save(report,state)
            if project not in built:
                built[project]=build(project,folder,env)
                state["builds"]+=1
            dll,stamp=built[project]
            if binary_stamp(dll.parent)!=stamp: raise ValueError("build output changed")
            key=digest([fingerprint,stamp,task,VIDEO.get(task)])
            if not fresh and old:
                entry=previous.get(task)
                hit=recover(entry,task,key,True)
                if hit:
                    step.update(hit)
                    step["reuse"]="checkpoint"
                    night.save(report,state)
                    print(task,"REUSED",hit["origin"],flush=True)
                    continue
            if old and task in ("virtual","lesson","picture"):
                night.save(cache,{"state":"INVALIDATED"})
            args,timeout=arguments(task,dll,folder,ff)
            settings=dict(env,MQ_RUN_ID=rid+"-"+task,MQ_RESULTS_ROOT=str(folder),
                          MQ06Z_TEST_DARK_13="1" if task in ("dark13","stage01") else "0",
                          MQ06Z1_TRACE="1" if task in VIDEO else "0")
            step["operation"]="execute"
            night.save(report,state)
            begin=time.monotonic()
            night.execute(args,settings,folder/"stdout.log",timeout)
            elapsed=time.monotonic()-begin
            step["operation"]="validate"
            data,proof=evidence(folder,task,elapsed)
            if binary_stamp(dll.parent)!=stamp: raise ValueError("modified build during run")
            step["operation"]="complete"
            step.update(state="PASS",key=key,end=time.time(),elapsed=elapsed,data=data,proof=proof)
            night.save(report,state)
        if any(binary_stamp(built[t][0].parent)!=built[t][1] for t in built):
            state["invalidated"]=True
            raise ValueError("build output changed before completion")
        if baseline!=source():
            state["invalidated"]=True
            raise ValueError("source drift; invalid batch")
        for step in state["steps"]:
            if step["task"] in ("virtual","lesson","picture") and not step.get("reuse"):
                night.save(OUT/(step["task"]+".json"),step)
        if plan==LONG:
            if state["builds"]!=1 or sum(t["elapsed"] for t in state["steps"])<43200:
                raise ValueError("incomplete 720-minute sequence")
            state["scope"]="10 distinct video stages, not continuous playback"
        state["state"]="COMPLETE"
        state["reused"]=[s["task"] for s in state["steps"] if s.get("reuse")]
        state["executed"]=[s["task"] for s in state["steps"] if not s.get("reuse")]
    except BaseException as e:
        state["state"]="INTERRUPTED" if isinstance(e,KeyboardInterrupt) else "FAILED"
        state["reason"]=("user interrupted" if isinstance(e,KeyboardInterrupt) else str(e)[:300])
        last=state["steps"][-1] if state["steps"] else {}
        state["issue"]=dict(task=last.get("task"),operation=last.get("operation","prepare"),
            category=handoff.explain(last.get("task"),str(e)),exception=type(e).__name__,
            prior_success=[s["task"] for s in state["steps"] if s["state"]=="PASS"],
            remaining=[t for t in plan if t not in [s["task"] for s in state["steps"] if s["state"]=="PASS"]])
        night.save(run/"failure.json",dict(reason=state["reason"],**state["issue"]))
        if state["steps"] and state["steps"][-1]["state"]=="RUNNING":
            state["steps"][-1]["state"]=state["state"]
        raise
    finally:
        state["seconds"]=round(time.monotonic()-started,3)
        night.save(report,state)
        if (state["state"]=="COMPLETE" and not old and set(MODES["integration"]+available())<=set(plan)
                and not changes("HEAD")[1]):
            night.save(OUT/"baseline.json",{"head":state["head"],"run":rid,"hash":sha(report)})
        print(state["state"],report,flush=True)

def main():
    p=argparse.ArgumentParser()
    g=p.add_mutually_exclusive_group()
    g.add_argument("--handoff",action="store_true")
    g.add_argument("--observe",metavar="RUN_ID")
    g.add_argument("--mode",choices=["auto",*MODES],default="auto")
    g.add_argument("--case",choices=CASES)
    g.add_argument("--resume")
    p.add_argument("--base")
    p.add_argument("--fresh",action="store_true")
    p.add_argument("--run",action="store_true")
    a=p.parse_args()
    if a.resume and a.fresh:
        p.error("--fresh and --resume cannot be combined")
    if a.handoff:
        info=handoff.ui(ROOT)
        OUT.mkdir(parents=True,exist_ok=True)
        target=OUT/("ui-"+uuid.uuid4().hex+".json")
        night.save(target,info)
        print("STATIC ONLY",len(info["xaml"]),target)
        return
    if a.observe:
        root=OUT/run_id(a.observe)
        report=read(root/"report.json") or {}
        rows=read(root/"stage05/video/local-video-runtime/checkpoints.json")
        try: label=handoff.observe(rows)
        except (TypeError,KeyError,IndexError,AttributeError):label="UNKNOWN"
        print(json.dumps(dict(observationOnly=True,state=report.get("state"),stage05=label)))
        return
    plan,why,old=selection(a)
    print(json.dumps(dict(plan=plan,why=why,videoMinutes=sum(VIDEO[t][0] for t in plan if t in VIDEO))))
    if not a.run: return
    if os.name!="nt": p.error("Windows interactive desktop required")
    with exclusive(): execute(plan,why,old,a.fresh)

if __name__=="__main__": main()
