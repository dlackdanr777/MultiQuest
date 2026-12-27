"""Fast selection is deliberately conservative. No automatic real-device activity."""
from pathlib import Path
import re

BIN = {
    "virtual": "FieldTools/MQ07/VirtualChecks",
    "picture": "FieldTools/MQ06Z/PictureChecks",
    "lesson": "FieldTools/LessonChecks/LessonChecks",
    "identity": "MultiQuest-Management.IdentityTests/MultiQuest-Management.IdentityTests",
}
INTEGRATION = "MultiQuest-Management.IntegrationTests/MultiQuest-Management.IntegrationTests"
HTTP = ("integration", "diagnostics", "faults")
FAST = ("virtual", "picture", "lesson", "identity")
STANDARD = FAST + HTTP
VIDEO = {
    "dark13": (5,13,"800x448-8",0,True),
    "loss5": (4,2,"800x448-8",5,False),
    "loss30": (4,2,"800x448-8",30,False),
    "loss120": (5,2,"800x448-8",120,False),
    "load4": (20,4,"800x448-8",0,False),
    "load8": (20,8,"800x448-8",0,False),
    "load16": (20,16,"480x270-10",0,False),
}
FULL = STANDARD + tuple(VIDEO)[:4]
MODES = {"quick": ("virtual","picture"), "standard": STANDARD, "integration": FULL,
         "stress": FULL+tuple(VIDEO)[4:]}
# Direct, runnable regression coverage. Device-only limitations are documented separately.
CASES = {
    "01": ("integration","diagnostics","faults"),
    "02": ("identity","integration"),
    "03": ("identity","integration","faults"),
    "04": ("integration","faults"),
    "05": ("virtual","picture","dark13"),
    "06": ("integration","faults"),
    "07": ("picture","dark13"),
    "08": ("identity",),
    "09": ("virtual","picture"),
    "10": ("picture","dark13"),
    "11": ("picture","dark13"),
    "12": ("integration","diagnostics"),
}

BIN.update(perf="FieldTools/PerfChecks/PerfChecks",xr="FieldTools/XR03/XR03")
MODES["perf"]=("perf",)
MODES["xr"]=("perf","xr")
MODES["ui"]=("virtual","picture","identity","integration","diagnostics","faults","dark13")
CASES.update({"13":("perf",),"14":("xr",)})
def impact(paths):
    tests={"virtual"}
    reasons=[]
    broad=False
    for name in paths:
        path=name.replace(chr(92),"/").lower()
        if path.endswith(".md") or path.startswith("review/"):
            continue
        if path.startswith(("fieldtools/xr03/","fieldtools/perfchecks/","multiquest-management/performance/")):
            tests.update(("perf","xr"))
            reasons.append("perf-xr")
            if "panel" in path or path.endswith(".xaml"):broad=True
        elif path.startswith("fieldtools/lessonchecks/") or path in {
            "multiquest-management/"+n+".cs" for n in ("lessonstore","lessonledger","lessonobservation")}:
            tests.update(("lesson","identity"))
            reasons.append("lesson")
        elif path.startswith("multiquest-management.identitytests/"):
            tests.add("identity")
            reasons.append("identity-tests")
        elif path.startswith("multiquest-management/picture") or path.startswith("fieldtools/mq06z/"):
            tests.update(("picture","dark13"))
            reasons.append("picture")
        else:
            broad=True
            reasons.append("shared-or-unknown")
    if broad: tests.update(FULL)
    return tuple(t for t in FULL+("perf","xr") if t in tests),sorted(set(reasons)) or ["no-code-delta"]

def check_text(task, text):
    if task in ("perf","xr"):
        tag,floor=("PERF",59) if task=="perf" else ("XR03",18)
        matches=re.findall("^"+tag+r" PASS (\d+)\s*$",text,re.M)
        if len(matches)!=1 or int(matches[0])<floor: raise ValueError("short "+task)
        if task=="perf" and sorted(re.findall(r"^PASS zip roundtrip (\d+)\s*$",text,re.M))!=["1","16","4","8"]:
            raise ValueError("incomplete ZIP evidence")
        return int(matches[0])
    if task=="virtual" and text.splitlines().count("SLOTS PASS layouts=128 natural=true collision=true")!=1:
        raise ValueError("missing slot coverage")
    floors={"virtual":10,"picture":28,"lesson":38}
    if task in floors:
        pattern={"virtual":"VIRTUAL PASS ","picture":"PASS total=","lesson":"TOTAL PASS "}[task]
        hits=re.findall("^"+pattern+r"([0-9]+)\s*$",text,re.M)
        if len(hits)!=1 or int(hits[0])<floors[task]:
            raise ValueError("missing or short summary: "+task)
        return int(hits[0])
    floors={"identity":114,"integration":16,"diagnostics":32,"faults":5}
    hits=re.findall(r"^RESULT total=(\d+) passed=(\d+) failed=(\d+)(?: output=.+)?\s*$",text,re.M)
    if len(hits)!=1:
        raise ValueError("expected one scenario summary")
    total,passed,failed=map(int,hits[0])
    if failed or total!=passed or total<floors[task]:
        raise ValueError("failed, skipped or missing scenarios")
    return total

def can_reuse(record, key, now, *, resume=False):
    if not isinstance(record,dict) or record.get("state")!="PASS" or record.get("key")!=key:
        return False
    if not isinstance(record.get("end"),(float,int)) or not 0<=now-record["end"]<86400:
        return False
    return resume or record.get("task") in ("virtual","picture","lesson")
