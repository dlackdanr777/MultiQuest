import unittest
from night import PLAN, TARGET, validate

def evidence(stage):
    minutes,n,profile,outage,dark=stage
    seconds=minutes*60
    step=300 if seconds>=1800 else 30
    rows=[]
    for t in [*range(step,seconds,step),seconds]:
        devices=[]
        for i in range(n):
            warning=dark and i==12 and 100<t<200
            devices.append(dict(DeviceId=TARGET if i==12 else str(i),IsPlaying=True,IsFrozen=False,
                HasVideoOutputEvidence=True,NearBlackWarning=warning,NearBlackSamples=3 if warning else 0,
                BrightSampleAt=20 if t<200 else 250))
        rows.append(dict(ElapsedSeconds=t,DeviceSnapshots=devices,PendingRecoveries=0,CreatedPlayers=n))
    samples=[dict(ElapsedSeconds=t) for t in range(5,seconds,5)]
    return [rows,samples,dict(Count=len(samples),ManagerPrivateMaxBytes=10,ManagerCpu={}),
            stage,seconds,"RESULT total=1 passed=1 failed=0 output=fixture"]

class Checks(unittest.TestCase):
    def test_plan(self):
        self.assertEqual(sum(s[0] for s in PLAN),600)
        for s in PLAN:
            self.assertEqual(validate(*evidence(s))["darkRecovery"],s[-1])

    def test_false_success(self):
        for name in ("skip","short","pending","partial","gap","missing","stuck","restart","cross","freeze","no_bright","ids"):
            with self.subTest(name=name):
                args=evidence(PLAN[0])
                rows=args[0]
                last=rows[-1]
                if name=="skip": args[-1]="RESULT total=1 passed=0 failed=0 output=fixture"
                if name=="short": args[-2]-=1
                if name=="pending": last["PendingRecoveries"]=1
                if name=="partial": rows.pop()
                if name=="gap": rows.pop(1)
                if name=="missing":
                    for row in rows: row["DeviceSnapshots"][12]["NearBlackWarning"]=False
                if name=="stuck": last["DeviceSnapshots"][12]["NearBlackWarning"]=True
                if name=="restart": last["CreatedPlayers"]+=1
                if name=="cross": rows[2]["DeviceSnapshots"][0]["NearBlackWarning"]=True
                if name=="freeze": last["DeviceSnapshots"][1]["IsFrozen"]=True
                if name=="no_bright":
                    for row in rows: row["DeviceSnapshots"][12]["BrightSampleAt"]=20
                if name=="ids": last["DeviceSnapshots"][0]["DeviceId"]="changed"
                with self.assertRaises(ValueError):validate(*args)

if __name__=="__main__": unittest.main()
