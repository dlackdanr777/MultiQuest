"""Read-only inventory and geometry fixtures. No UI manipulation or process control."""
from pathlib import Path
import hashlib, re
from xml.etree import ElementTree as ET

def key(device):
    label=(device.get("name") or "").strip().casefold()
    parts=tuple((0,int(s)) if s.isascii() and s.isdigit() else (1,s)
                for s in re.split(r"([0-9]+)",label) if s)
    return (not label,parts,device["id"])

def positions(devices,width,height,selected):
    ids=[d["id"] for d in devices]
    if len(set(ids))!=len(ids) or not all(ids) or width<1 or height<1:
        raise ValueError("invalid fixture")
    n=len(ids)
    if not n:return []
    def rows(c):
        r=(n+c-1)//c
        a,b=divmod(n,r)
        return [a+1]*b+[a]*(r-b)
    def video(plan):
        return sum(c*min(width/c,(height/len(plan))*16/9)**2*9/16 for c in plan)
    plan=max((rows(c) for c in range(1,n+1)),key=video)
    order=iter(sorted(devices,key=key))
    result=[]
    for y,c in enumerate(plan):
        for x in range(c):
            d=next(order)
            result.append(dict(id=d["id"],name=d["name"],selected=d["id"]==selected,
                rect=[x*width//c,y*height//len(plan),(x+1)*width//c,(y+1)*height//len(plan)]))
    return result

def ui(root):
    inventory=[]
    ns="{http://schemas.microsoft.com/winfx/2006/xaml}"
    for p in sorted((root/"MultiQuest-Management").rglob("*.xaml")):
        if any(k.lower() in {"obj","bin",".vs","testartifacts"} for k in p.relative_to(root).parts):continue
        tree=ET.parse(p)
        names=[e.get(ns+"Name") or e.get("Name") for e in tree.iter()]
        handlers=sorted({v for e in tree.iter() for k,v in e.attrib.items()
                         if k in {"Click","SelectionChanged","Loaded","Closing","Closed","Checked","Unchecked"}})
        inventory.append(dict(path=p.relative_to(root).as_posix(),sha256=hashlib.sha256(p.read_bytes()).hexdigest(),
                    names=[s for s in names if s],handlers=handlers,
                    bindings=sum("{Binding" in v for e in tree.iter() for v in e.attrib.values())))
    if not inventory:raise ValueError("no XAML")
    fixtures={}
    for n in (1,2,3,4,5,8,9,12,13,14,15,16,20,24,32):
        items=[dict(id="SIM%02d"%i,name=str(i+1)) for i in range(n)]
        before=positions(items,1600,900,"SIM00")
        items[0]["name"]="A-10"
        fixtures[str(n)]=dict(before=before,after=positions(items,1600,900,"SIM00"),
                              scope="layout-only" if n>16 else "synthetic")
    return dict(scope="static-only",xaml=inventory,fixtures=fixtures)

def sim(i):
    return hashlib.sha256(f"mq-simulator:303:{i}".encode()).hexdigest()[:16].upper()

def observe(rows):
    # This is descriptive only. The original C# scenario owns the live verdict.
    if not rows:return "NO_CHECKPOINT"
    row=rows[-1]
    t=row["ElapsedSeconds"]
    devices=row["DeviceSnapshots"]
    lookup={d["DeviceId"].upper():d for d in devices}
    if len(devices)!=2 or set(lookup)!={sim(0),sim(1)}:return "UNKNOWN_MAPPING"
    def live(d):
        return (d.get("IsPlaying") is True and d.get("IsFrozen") is False
                and d.get("HasVideoOutputEvidence") is True and not d.get("ReceiveBlocked"))
    first,second=lookup[sim(0)],lookup[sim(1)]
    if not live(first):return "REVIEW_A"
    if live(second):return "PLAYING"
    if 900<=t<2445 or 5400<=t<9045:
        return "PLANNED_B_ISOLATION" if second.get("ReceiveBlocked") is True else "REVIEW_B"
    if 3000<=t<4845:
        state=str(second.get("StreamState","")).upper()
        return "PLANNED_B_STOP" if second.get("ReceiveBlocked") is not True and state in {
            "STOPPED","STOPPING","IDLE"} else "REVIEW_B"
    return "REVIEW_B"

def explain(task,reason):
    r=reason.lower()
    if "disk" in r or "gib" in r:return "disk"
    if "ffmpeg" in r or "sdk" in r or "dotnet" in r:return "toolchain"
    if "source drift" in r or "inputs changed" in r or "build output" in r:return "input_drift"
    if "timeout" in r or "timed out" in r:return "timeout"
    if "permission" in r or "access is denied" in r:return "permission"
    if "gate" in r or "probe" in r or "dark" in r:return "picture_gate"
    if "build" in r:return "build"
    return "inspect_log"

def validate_isolation(rows):
    """Final evidence only. Never called by the live spectator."""
    if not rows or rows[-1]["ElapsedSeconds"]!=14400:
        raise ValueError("stage05 final checkpoint missing")
    observed=[(r["ElapsedSeconds"],observe([r])) for r in rows]
    if any(reason.startswith(("REVIEW","UNKNOWN")) for _,reason in observed):
        raise ValueError("stage05 unexpected device state; inspect checkpoint")
    for start,stop in ((900,2400),(5400,9000)):
        if not any(start<t<stop and any(d["DeviceId"].upper()==sim(1) and
                    d.get("ReceiveBlocked") is True for d in r["DeviceSnapshots"])
                   for r in rows for t in [r["ElapsedSeconds"]]):
            raise ValueError("stage05 isolation not observed")
    if not any(reason=="PLANNED_B_STOP" for _,reason in observed):
        raise ValueError("stage05 manual STOP not observed")
    for low,high in ((2445,3000),(4845,5400),(9045,14401)):
        if not any(low<=t<high and state=="PLAYING" for t,state in observed):
            raise ValueError("stage05 recovery evidence missing")
