"""Synthetic evidence only. No processes or local network."""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import handoff as h
import run
import policy

def create(folder,name):
    m,n,profile,outage,dark=policy.VIDEO[name]
    duration=m*60
    step=300 if duration>=1800 else 30
    rows=[]
    for t in range(step,duration+1,step):
        targets=[]
        for k in range(n):
            isolated=name=='stage05' and k==1 and (900<=t<2400 or 5400<=t<9000)
            stopped=name=='stage05' and k==1 and 3000<=t<4800
            off=isolated or stopped
            warning=dark and k==12 and 90<=t<180
            targets.append(dict(DeviceId=h.sim(k),IsPlaying=not off,IsFrozen=False,ReceiveBlocked=isolated,
            StreamState="STOPPED" if stopped else "RUNNING",HasVideoOutputEvidence=not off,
            NearBlackWarning=warning,NearBlackSamples=3 if warning else 0,
                BrightSampleAt=185 if t>=210 else 1,ProbeEvents=dict(poll=1,reserved=1,accepted=1,
                callback=1,dark=3,suspect=1,bright=1)))
        rows.append(dict(ElapsedSeconds=t,ManagerPid=51,DeviceSnapshots=targets[::-1],
            CreatedPlayers=n,PendingRecoveries=0,DarkWrites=[0]*12+[int(t>=90)],
            PostDarkWrites=[0]*12+[int(t>=180)]))
    base=folder/"video"/"local-video-runtime"
    base.mkdir(parents=True)
    (folder/"stdout.log").write_text("RESULT total=1 passed=1 failed=0 output=test",encoding="utf-8")
    resources=[dict(ElapsedSeconds=t) for t in range(5,duration,5)]
    run.night.save(base/"checkpoints.json",rows)
    run.night.save(base/"resource-samples.json",resources)
    run.night.save(base/"performance-summary.json",dict(Count=len(resources),ManagerPrivateMaxBytes=1,ManagerCpu=1))
    return base/"checkpoints.json",rows,duration

class Proof(unittest.TestCase):
    def test_schedule(self):
        with TemporaryDirectory() as d:
            for name in run.LONG:
                folder=Path(d)/name
                path,rows,duration=create(folder,name)
                info,_=run.evidence(folder,name,duration)
                self.assertEqual(info['checkpoints'],len(rows))
                with self.assertRaises(ValueError):run.evidence(folder,name,duration-1)
    def test_false_stage05(self):
        with TemporaryDirectory() as d:
            f=Path(d)
            path,rows,duration=create(f,"stage05")
            for row in rows:
                for target in row["DeviceSnapshots"]:target.update(IsPlaying=True,ReceiveBlocked=False)
            run.night.save(path,rows)
            with self.assertRaisesRegex(ValueError,"unexpected device state"):run.evidence(f,"stage05",duration)
    def test_restart(self):
        with TemporaryDirectory() as d:
            f=Path(d)
            path,rows,duration=create(f,"stage06")
            rows[1]["ManagerPid"]=90
            run.night.save(path,rows)
            with self.assertRaisesRegex(ValueError,"manager change"):run.evidence(f,"stage06",duration)
    def test_dark_leak(self):
        with TemporaryDirectory() as d:
            f=Path(d)
            path,rows,duration=create(f,"stage01")
            rows[2]["DeviceSnapshots"][1]["NearBlackWarning"]=True
            run.night.save(path,rows)
            with self.assertRaisesRegex(ValueError,"leaked"):run.evidence(f,"stage01",duration)
    def test_changed_baseline(self):
        with TemporaryDirectory() as d:
            from unittest.mock import patch
            with patch.object(run,'OUT',Path(d)):
                rid='1'*32
                path=Path(d)/rid/'report.json'
                path.parent.mkdir()
                plan=list(policy.FULL+run.available())
                report=dict(run=rid,state='COMPLETE',head='a'*40,plan=plan,
                            steps=[dict(task=t,state='PASS') for t in plan])
                run.night.save(path,report)
                meta=dict(run=rid,head='a'*40,hash=run.sha(path))
                self.assertTrue(run.valid_baseline(meta))
                report['steps'][0]['state']='FAILED'
                run.night.save(path,report)
                self.assertFalse(run.valid_baseline(meta))
