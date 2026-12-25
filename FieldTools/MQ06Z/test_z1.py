"""Portable orchestration tests. No real process, device, video, or clock wait."""
import json
import os
import tempfile
import unittest
import uuid
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
import night
from test_night import evidence

def fixture(stage):
    data=evidence(stage)
    for r in data[0]:
        t=r["ElapsedSeconds"]
        r["DarkWrites"]=[int(i==12 and 50<t and stage[-1]) for i in range(stage[1])]
        r["PostDarkWrites"]=[int(i==12 and t>=195 and stage[-1]) for i in range(stage[1])]
        for i,d in enumerate(r["DeviceSnapshots"]):
            d["ProbeEvents"]=dict(poll=20,reserved=9,accepted=9,callback=9,bright=2,
                dark=4 if i==12 and stage[-1] and t>100 else 0,suspect=int(t>100 and i==12))
    return data

class Z1(unittest.TestCase):
    def test_duration_and_limits(self):
        self.assertEqual(sum(s[0] for s in night.NIGHT12),720)
        self.assertEqual([s for s in night.NIGHT12 if s[4]],[night.PLAN[0]])
        self.assertEqual([s[3] for s in night.NIGHT12 if s[3]],[5,30,120])
        for stage in night.NIGHT12:
            night.validate(*fixture(stage))

    def test_trace(self):
        for key in ["poll","reserved","accepted","callback","bright","dark","suspect"]:
            with self.subTest(key=key):
                rows=fixture(night.PLAN[0])[0]
                rows[-1]["DeviceSnapshots"][12]["ProbeEvents"][key]=0
                with self.assertRaises(night.MissingPicture):
                    night.verify_gate(rows,night.probe_summary(rows))

    def test_source(self):
        for key in ("DarkWrites","PostDarkWrites"):
            for index in (0,12):
                rows=fixture(night.PLAN[0])[0]
                rows[-1][key][index]=int(index==0)
                with self.assertRaises(night.MissingPicture):
                    night.verify_gate(rows,night.probe_summary(rows))

    def test_misaligned(self):
        rows=fixture(night.PLAN[0])[0]
        for row in rows:
            if row["ElapsedSeconds"]>=90: row["PostDarkWrites"][12]=1
        with self.assertRaises(night.MissingPicture):
            night.verify_gate(rows,night.probe_summary(rows))

    def simulate(self,mode):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            for name in ["gradlew.bat","18-RunLocalVideoIntegration.cmd"]:
                (root/name).touch()
            clock=[0]
            calls=[]
            def launch(args,env,log,limit):
                stage=night.NIGHT12[len(calls)]
                calls.append(stage)
                self.assertEqual(int(env["MQ_LOCAL_VIDEO_DURATION_MINUTES"]),stage[0])
                self.assertEqual(int(env["MQ06Z_TEST_DARK_13"]),int(stage[-1]))
                self.assertGreaterEqual(limit,stage[0]*60)
                clock[0]+=stage[0]*60+1
                rows,res,metrics,_,_,console=fixture(stage)
                if stage[-1]:
                    if mode=="missing":
                        for row in rows: row["DeviceSnapshots"][12].update(NearBlackWarning=False,BrightSampleAt=-1)
                    if mode=="cross": rows[1]["DeviceSnapshots"][1]["NearBlackWarning"]=True
                    if mode=="noSource": rows[-1]["DarkWrites"][12]=0
                    if mode=="abort": raise KeyboardInterrupt()
                log.write_text(console,encoding="utf-8")
                base=log.parent/"video"/"local-video-runtime"
                base.mkdir(parents=True)
                for key,obj in zip(["checkpoints","resource-samples","performance-summary"],[rows,res,metrics]):
                    night.save(base/(key+".json"),obj)
            env=dict(os.environ,MQ_AGENT_ROOT=str(root),MQ_RTSP_TEST_ENDPOINT="")
            with patch.multiple(night,ROOT=root,execute=launch,
                os=SimpleNamespace(name="nt",environ=env,replace=os.replace),
                shutil=SimpleNamespace(which=lambda _:True,disk_usage=lambda _:SimpleNamespace(free=10**11)),
                time=SimpleNamespace(monotonic=lambda:clock[0])),patch("builtins.print"):
                try: rc=night.run(str(uuid.uuid4()),False,True)
                except (KeyboardInterrupt,ValueError): rc=-1
            return rc,night.load(next(root.rglob("night.json")))

    def test_success(self):
        rc,data=self.simulate("ok")
        self.assertEqual((rc,data["status"],len(data["phases"])),(0,"PASS",10))

    def test_partial(self):
        for mode in ("missing","noSource"):
            rc,data=self.simulate(mode)
            self.assertEqual((rc,data["status"],data["gate"]),(2,"PARTIAL","FAIL"))
            self.assertEqual([r["scope"] for r in data["phases"]],["gate"]+["diagnostic"]*9)

    def test_stop(self):
        for mode,status in [("cross","FAILED"),("abort","INTERRUPTED")]:
            rc,data=self.simulate(mode)
            self.assertEqual((rc,data["status"],len(data["phases"])),(-1,status,1))

if __name__=="__main__": unittest.main()
