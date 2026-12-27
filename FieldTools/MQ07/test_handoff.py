import unittest
import tempfile
import os
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
import handoff as h
import run
import policy

def snap(t,bad="B",swap=False):
    devices=[dict(DeviceId=h.sim(i),IsPlaying=key!=bad,IsFrozen=False,
                  HasVideoOutputEvidence=key!=bad,
                  ReceiveBlocked=key==bad and not 3000<=t<4845,
                  StreamState="STOPPED" if key==bad else "RUNNING")
             for i,key in enumerate(("A","B"))]
    return [dict(ElapsedSeconds=t,DeviceSnapshots=devices[::-1] if swap else devices)]

class More(unittest.TestCase):
    def test_planned(self):
        for at in (900,1800,2400,2444,5400,9000,9044):
            self.assertEqual(h.observe(snap(at,swap=True)),"PLANNED_B_ISOLATION")
            self.assertEqual(h.observe(snap(at,"A")),"REVIEW_A")
        for at in (899,2445,4845,5399,9045,14400):
            self.assertEqual(h.observe(snap(at)),"REVIEW_B")
            self.assertEqual(h.observe(snap(at,None)),"PLAYING")
        for at in (3000,4800,4844):
            self.assertEqual(h.observe(snap(at)),"PLANNED_B_STOP")
        stop=snap(3000)
        stop[0]["DeviceSnapshots"][1]["StreamState"]="RUNNING"
        self.assertEqual(h.observe(stop),"REVIEW_B")
        isolation=snap(1200,swap=True)
        isolation[0]["DeviceSnapshots"][0]["ReceiveBlocked"]=False
        self.assertEqual(h.observe(isolation),"REVIEW_B")
    def test_missing(self):
        self.assertEqual(h.observe([]),"NO_CHECKPOINT")
        data=snap(1200)
        data[0]["DeviceSnapshots"][0]["DeviceId"]="unknown"
        self.assertEqual(h.observe(data),"UNKNOWN_MAPPING")
    def test_night(self):
        self.assertEqual(len(run.LONG),10)
        self.assertEqual(sum(policy.VIDEO[x][0] for x in run.LONG),720)
        self.assertEqual(policy.VIDEO["stage05"][:2],(240,2))
        self.assertFalse(run.planned(dict(plan=list(run.LONG))))
    def test_resume_safety(self):
        r=dict(plan=["identity"],run="a"*32,fingerprint="key")
        r["planHash"]=run.digest([r["run"],r["plan"],r["fingerprint"]])
        self.assertTrue(run.planned(r))
        for bad in ([],["dark13"],["identity","identity"],["../X"],[{}]):
            self.assertFalse(run.planned(dict(r,plan=bad)))
        overnight=dict(r,plan=list(run.LONG))
        overnight["planHash"]=run.digest([overnight["run"],overnight["plan"],overnight["fingerprint"]])
        self.assertFalse(run.planned(overnight))

    def test_resume_process_gate(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d)
            rid="b"*32
            folder=root/rid
            folder.mkdir()
            report=dict(run=rid,state="FAILED",plan=["identity"],fingerprint="key",pid=os.getpid(),
                steps=[],invalidated=False)
            report["planHash"]=run.digest([rid,report["plan"],"key"])
            run.night.save(folder/"report.json",report)
            with patch.object(run,"OUT",root),patch.object(run,"process_alive",return_value=True):
                with self.assertRaisesRegex(ValueError,"original process"):
                    run.selection(SimpleNamespace(resume=rid,mode="auto",case=None,base=None))
            with patch.object(run,"OUT",root),patch.object(run,"process_alive",return_value=False):
                plan,why,old=run.selection(SimpleNamespace(resume=rid,mode="auto",case=None,base=None))
                self.assertEqual(plan,("identity",))
                self.assertEqual(why,["resume"])
                self.assertIsNotNone(old)
    def test_perf(self):
        log="".join("PASS zip roundtrip %d\n"%i for i in (1,4,8,16))+"PERF PASS 59"
        self.assertEqual(policy.check_text("perf",log),59)
        with self.assertRaises(ValueError):policy.check_text("perf","PERF PASS 59")
        with self.assertRaises(ValueError):policy.check_text("xr","XR03 PASS 17")
        self.assertEqual(policy.check_text("xr","XR03 PASS 18"),18)
        self.assertEqual(policy.impact(["FieldTools/XR03/Unity/Probe.cs"])[0],("virtual","perf","xr"))
    def test_geometry(self):
        for n in range(1,33):
            devices=[dict(id=str(i),name=str(n-i)) for i in range(n)]
            for w,hgt in ((1600,900),(1031,687),(850,1200),(1920,1080)):
                items=h.positions(devices,w,hgt,"0")
                self.assertEqual(len(items),n)
                self.assertTrue(items[-1]["selected"])
                self.assertEqual(sum((r-l)*(b-t) for (l,t,r,b) in [x["rect"] for x in items]),w*hgt)
                for i,x in enumerate(items):
                    l,t,r,b=x["rect"]
                    self.assertTrue(0<=l<r<=w and 0<=t<b<=hgt)
                    for y in items[:i]:
                        a,c,d,e=y["rect"]
                        self.assertTrue(d<=l or a>=r or e<=t or c>=b)
    def test_rename(self):
        devices=[dict(id=str(i),name=v) for i,v in enumerate(["A-10","A-2","", "02","2"])]
        self.assertEqual([d["id"] for d in h.positions(devices,1000,600,"0")],["3","4","1","0","2"])
        devices[0]["name"]="01"
        self.assertTrue(h.positions(devices,1000,600,"0")[0]["selected"])
        with self.assertRaises(ValueError): h.positions(devices+devices,1000,600,"0")
    def test_inventory(self):
        a=h.ui(run.ROOT)
        self.assertIn("Tiles",next(e["names"] for e in a["xaml"] if e["path"].endswith("/MainWindow.xaml")))
        self.assertEqual(a["fixtures"]["32"]["scope"],"layout-only")

class LatestCounts(unittest.TestCase):
    def test_prior_outputs_do_not_meet_current_contract(self):
        zip_lines="".join("PASS zip roundtrip %d\n"%n for n in (1,4,8,16))
        with self.assertRaises(ValueError):
            policy.check_text("perf",zip_lines+"PERF PASS 58")
        with self.assertRaises(ValueError):
            policy.check_text("xr","XR03 PASS 13")
