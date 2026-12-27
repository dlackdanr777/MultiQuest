import json
import tempfile
import time
import unittest
from contextlib import ExitStack
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
import run
import policy
import guards

class Policies(unittest.TestCase):
    def test_plan(self):
        self.assertEqual(set(policy.CASES),{f"{n:02}" for n in range(1,15)})
        for plan in [*policy.CASES.values(),*policy.MODES.values()]:
            self.assertEqual(len(plan),len(set(plan)))
            self.assertLessEqual(set(plan),set(policy.BIN)|set(policy.VIDEO)|set(policy.HTTP))
        for m,minutes in [("integration",18),("stress",78)]:
            self.assertEqual(sum(policy.VIDEO[t][0] for t in policy.MODES[m] if t in policy.VIDEO),minutes)

    def test_impact(self):
        self.assertEqual(policy.impact(["MultiQuest-Management/LessonLedger.cs"])[0],
                         ("virtual","lesson","identity"))
        self.assertIn("dark13",policy.impact(["MultiQuest-Management/PictureDecoder.cs"])[0])
        for path in ["unknown.cs","MultiQuest-Management/MainWindow.xaml","Directory.Build.props"]:
            self.assertEqual(policy.impact(["x.md",path])[0],policy.FULL)

    def test_fail_closed(self):
        for s in ["","RESULT total=0 passed=0 failed=0","RESULT total=16 passed=15 failed=0",
                  "RESULT total=15 passed=15 failed=0","RESULT total=16 passed=16 failed=1"]:
            with self.assertRaises(ValueError): policy.check_text("integration",s)
        for t,s in [("picture","PASS total=27"),("virtual","VIRTUAL PASS 9"),("lesson","TOTAL PASS 37")]:
            with self.assertRaises(ValueError): policy.check_text(t,s)

    def test_reuse(self):
        a=dict(task="virtual",state="PASS",end=100,key="a")
        self.assertTrue(policy.can_reuse(a,"a",100))
        for r,k,t in [(a,"b",101),(a,"a",86500),(a,"a",99),({**a,"state":"FAILED"},"a",101)]:
            self.assertFalse(policy.can_reuse(r,k,t))
        a["task"]="dark13"
        self.assertFalse(policy.can_reuse(a,"a",101))
        self.assertTrue(policy.can_reuse(a,"a",101,resume=True))

    def test_args(self):
        for task,(minutes,n,p,outage,_) in policy.VIDEO.items():
            args,timeout=run.arguments(task,"test.dll",Path("temp dir"),"external path/ffmpeg.exe")
            self.assertEqual(args[args.index("--count")+1],str(n))
            self.assertIn(p,args)
            self.assertGreater(timeout,minutes*60)
            self.assertEqual("--source-outage-seconds" in args,bool(outage))

    def test_invalid_run_id(self):
        for name in ("../old","A"*32,"0"*33,""):
            with self.assertRaises(ValueError): run.run_id(name)

    def test_static_guards(self):
        self.assertEqual(len(guards.inspect(run.ROOT)),2)
        with tempfile.TemporaryDirectory() as d:
            root=Path(d)
            app=root/"MultiQuest-Management"
            app.mkdir()
            for f in ("MainWindow.xaml","SettingWindow.xaml","SettingWindow.xaml.cs"):
                (app/f).write_bytes((run.ROOT/app.name/f).read_bytes())
            for f,old,new in [("MainWindow.xaml","Mode=OneWay","Mode=TwoWay"),
                              ("SettingWindow.xaml.cs","if (!test)","if (test)")]:
                path=app/f
                data=path.read_bytes()
                path.write_bytes(data.replace(old.encode(),new.encode()))
                with self.assertRaises(ValueError): guards.inspect(root)
                path.write_bytes(data)

    def test_git_paths(self):
        with patch.object(run,"git",return_value="a"*40),patch.object(run,"paths",
                side_effect=[["old.cs","renamed.cs","Review/evidence.md"],["new.cs","TestResults/MQ07/a"]]):
            ref,delta=run.changes("HEAD")
            self.assertEqual(delta,["new.cs","old.cs","renamed.cs"])

    def test_missing_baseline(self):
        with tempfile.TemporaryDirectory() as d,patch.object(run,"OUT",Path(d)):
            self.assertEqual(run.selection(SimpleNamespace(mode="auto",case=None,resume=None,base=None))[0],
                             policy.FULL+run.available())

    def test_case_map(self):
        for n in range(1,15):
            plan,_,_=run.selection(SimpleNamespace(case=f"{n:02}",resume=None))
            self.assertTrue(plan)
        self.assertIn("dark13",policy.CASES["05"])
        self.assertIn("identity",policy.CASES["08"])

    def test_gates(self):
        with tempfile.TemporaryDirectory() as d:
            folder=Path(d)
            (folder/"stdout.log").write_text("RESULT total=1 passed=1 failed=0 output=test")
            with self.assertRaises(FileNotFoundError):
                run.evidence(folder,"dark13",301)

class Runner(unittest.TestCase):
    def setUp(self):
        stack=ExitStack()
        self.addCleanup(stack.close)
        self.root=Path(stack.enter_context(tempfile.TemporaryDirectory()))
        self.out=self.root/"out"
        self.out.mkdir()
        self.calls=[]
        self.builds=[]
        self.fail=None
        self.sha="source"
        stack.enter_context(patch.multiple(run,ROOT=self.root,OUT=self.out,
            source=lambda:self.sha, build=self.build,shutil=SimpleNamespace(disk_usage=lambda _:SimpleNamespace(free=10**11))))
        stack.enter_context(patch.object(run.guards,"inspect",return_value=["static"]))
        stack.enter_context(patch.object(run,"subprocess",SimpleNamespace(check_output=lambda *a,**k:b"sdk")))
        stack.enter_context(patch.object(run.night,"execute",side_effect=self.launch))
        stack.enter_context(patch.dict(run.os.environ,{"MQ_RTSP_TEST_ENDPOINT":""}))
        stack.enter_context(patch("builtins.print"))

    def build(self,proj,folder,env):
        self.builds.append(proj)
        name=Path(proj).name
        d=self.root/run.ART/"bin"/name/"debug"
        d.mkdir(parents=True,exist_ok=True)
        f=d/(name+".dll")
        f.write_bytes(b"binary")
        return f,run.binary_stamp(d)

    def launch(self,args,env,log,timeout):
        t=log.parent.name
        self.calls.append(t)
        if t==self.fail: raise ValueError("injected")
        output={"virtual":"SLOTS PASS layouts=128 natural=true collision=true\nVIRTUAL PASS 10","picture":"PASS total=32","lesson":"TOTAL PASS 38"}
        n={"integration":16,"diagnostics":32,"faults":5,"identity":114}.get(t,0)
        log.write_text(output.get(t,f"RESULT total={n} passed={n} failed=0"),encoding="utf-8")

    def batch(self,plan,old=None,fresh=False):
        before=set(self.out.glob("*/report.json"))
        run.execute(plan,["mock"],old,fresh)
        return run.read((set(self.out.glob("*/report.json"))-before).pop())

    def test_cache_and_build_once(self):
        a=self.batch(policy.STANDARD)
        self.assertEqual(a["builds"],5)
        b=self.batch(policy.STANDARD)
        self.assertEqual(b["reused"],["virtual","picture","lesson"])
        self.assertEqual(b["builds"],2)
        c=self.batch(policy.STANDARD,fresh=True)
        self.assertEqual(c["reused"],[])

    def test_resume(self):
        self.fail="diagnostics"
        with self.assertRaises(ValueError): self.batch(policy.HTTP)
        prev=run.read(next(self.out.glob("*/report.json")))
        self.assertEqual(prev["state"],"FAILED")
        self.fail=None
        after=self.batch(policy.HTTP,prev)
        self.assertEqual(after["reused"],["integration"])
        self.assertEqual(self.calls,["integration","diagnostics","diagnostics","faults"])
        self.sha="other"
        with self.assertRaisesRegex(ValueError,"inputs changed"): self.batch(policy.HTTP,prev)

    def test_proof_reject(self):
        a=self.batch(("virtual",))
        (self.out/a["run"]/"virtual"/"stdout.log").write_text("fake")
        self.assertFalse(self.batch(("virtual",))["reused"])
        (self.out/"virtual.json").write_text("{")
        self.assertFalse(self.batch(("virtual",))["reused"])
        self.sha="changed"
        self.assertFalse(self.batch(("virtual",))["reused"])

    def test_edited_dll(self):
        self.batch(("virtual",))
        next(self.root.rglob("*.dll")).write_bytes(b"changed")
        self.assertFalse(self.batch(("virtual",))["reused"])

if __name__=="__main__": unittest.main()
