"""Run the committed 02N in a new directory; never rebuild after start."""
from pathlib import Path
import argparse, datetime, hashlib, importlib.util, json, os, shutil, sqlite3, subprocess, sys, time, uuid

COMMIT="b0b45b9f5881e1454b63d57199790c23bd36e15b"
ROOT=Path(__file__).resolve().parents[2]
TOOL=Path("FieldTools/PerfNight")
SOURCES=[TOOL/name for name in ("night.py","Program.cs","PerfNight.csproj")]+[
    Path("MultiQuest-Management/Performance")/(x+".cs") for x in
    ("PerfReport","PerfVersions","PerfModel","DischargeSeries","PerfCheckpoints")]
EXPECTED=[i for i in range(1,2881) if i%20==0 or i%120==2]

def require(cond,msg):
    if not cond: raise RuntimeError(msg)

def read(p):
    return json.loads(p.read_text(encoding="utf-8-sig"))

def save(p,v):
    temp=p.with_suffix(".tmp")
    temp.write_text(json.dumps(v,indent=2,ensure_ascii=False),encoding="utf8")
    temp.replace(p)

def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def fingerprint(p,g):
    artifact=p/"builds"/g
    files=[p/"src"/x for x in SOURCES]+[p/"ready.txt"]
    files.extend(x for x in artifact.rglob("*") if x.is_file())
    return {x.relative_to(p).as_posix():digest(x) for x in sorted(files)}

def prepare(p):
    require(sys.flags.optimize==0,"do not disable runner assertions")
    require(shutil.which("dotnet") and shutil.which("git"),"dotnet and git required")
    require(not p.exists(),"new run ID and unused directory required")
    p.mkdir(parents=True)
    require(shutil.disk_usage(p).free>=2*1024**3,"need 2 GiB free before starting")
    for name in SOURCES:
        data=subprocess.check_output(["git","-C",str(ROOT),"show",COMMIT+":"+name.as_posix()])
        dest=p/"src"/name
        dest.parent.mkdir(parents=True,exist_ok=True)
        dest.write_bytes(data)
    g=uuid.uuid4().hex
    out=p/"builds"/g
    with (p/"build.log").open("wb") as log:
        rc=subprocess.run(["dotnet","build","PerfNight.csproj","-c","Release",
            "--artifacts-path",str(p/"artifacts"),"-o",str(out),"-p:UseAppHost=false",
            "-p:NuGetAudit=false","--disable-build-servers"],cwd=p/"src"/TOOL,
            stdout=log,stderr=subprocess.STDOUT,timeout=480).returncode
    require(rc==0 and (out/"PerfNight.dll").is_file(),"see build.log")
    (p/"ready.txt").write_text(g,encoding="ascii")
    save(p/"lock.json",dict(commit=COMMIT,build=g,files=fingerprint(p,g)))
    return g

def judge(s,events,g,counts,elapsed):
    require(s["status"]=="SYNTHETIC_PASS" and s["active"]>=43200 and elapsed>=43199.999,"incomplete time or status")
    require(s["ticks"]==2880 and s["checks"]==s["ok"]==168 and s["builds"]=={g:168},"generation or counts")
    require(all(s[k]==0 for k in ("errors","missing","resumes","gaps")),"interrupted evidence")
    require([e["tick"] for e in events]==EXPECTED and all(e["kind"]=="window_ok" and e["build"]==g for e in events),"event history")
    require(counts==[(46080,2880,16,0,2879),(2688,168,16,2,2880)],"SQLite counts")

def verify(p,elapsed):
    m=read(p/"lock.json")
    g=m["build"]
    require(m["commit"]==COMMIT and m["files"]==fingerprint(p,g),"frozen files changed")
    events=[json.loads(x) for x in (p/"events.jsonl").read_text(encoding="utf8").splitlines()]
    db=sqlite3.connect((p/"samples.db").as_uri()+"?mode=ro",uri=True)
    try:
        require(db.execute("pragma integrity_check").fetchall()==[("ok",)],"corrupt database")
        counts=[db.execute("select count(*),count(distinct tick),count(distinct device),min(tick),max(tick) from "+tbl).fetchone()
                for tbl in ("readings","windows")]
        require([r[0] for r in db.execute("select distinct tick from windows order by tick")]==EXPECTED,"window order")
    finally:db.close()
    judge(read(p/"status.json"),events,g,counts,elapsed)

def run(p):
    g=prepare(p)
    spec=importlib.util.spec_from_file_location("frozen_night",p/"src"/TOOL/"night.py")
    night=importlib.util.module_from_spec(spec)
    spec.loader.exec_module(night)
    # Preflight uses a different DB, not counted in the 168 scheduled calls.
    tmp=p/"preflight"
    tmp.mkdir()
    db=night.open_db(":memory:")
    try:
        for i in range(120):
            w=night.tick(db,i,15000*i)
            if i in (1,59,119):
                night.check(p,w,g)
                shutil.move(str(p/"window.json"),str(tmp/f"check-{i+1}.json"))
    finally:db.close()
    m=read(p/"lock.json")
    require(fingerprint(p,g)==m["files"],"preflight changed build")
    original=night.check
    def guarded(folder,w,gen):
        require(gen==g and fingerprint(p,g)==m["files"],"build changed; keep evidence only")
        return original(folder,w,gen)
    night.check=guarded
    sys.argv=["night.py",str(p)]
    begun=time.monotonic()
    save(p/"started.json",dict(utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),pid=os.getpid(),build=g))
    print("Preflight complete. Active 12h started",p,flush=True)
    night.main()
    elapsed=time.monotonic()-begun
    state=read(p/"status.json")
    if state["status"]!="SYNTHETIC_PASS":
        save(p/"verdict.json",dict(result="PARTIAL",reason=state["status"],elapsed=elapsed))
        return 2
    verify(p,elapsed)
    save(p/"verdict.json",dict(result="FROZEN_SYNTHETIC_PASS",commit=COMMIT,build=g,elapsed=elapsed))
    return 0

if __name__=="__main__":
    ap=argparse.ArgumentParser()
    ap.add_argument("folder",type=Path)
    p=ap.parse_args().folder.resolve()
    if p.exists(): raise SystemExit("Refusing to reuse "+str(p))
    print("New run:",p,flush=True)
    raise SystemExit(run(p))
