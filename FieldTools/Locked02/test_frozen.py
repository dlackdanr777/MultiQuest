import json, sys, unittest, tempfile, sqlite3
from pathlib import Path
from unittest.mock import patch
import frozen as f

class TestRun(unittest.TestCase):
    def test_evidence(self):
        g="one"
        s=dict(status="SYNTHETIC_PASS",active=43200,ticks=2880,checks=168,ok=168,builds={g:168},
            errors=0,missing=0,resumes=0,gaps=0)
        e=[dict(kind="window_ok",tick=t,build=g) for t in f.EXPECTED]
        c=[(46080,2880,16,0,2879),(2688,168,16,2,2880)]
        f.judge(s,e,g,c,43200)
        for bad in [dict(status="STOPPED"),dict(active=30920),dict(builds={g:167,"two":1}),
                    dict(gaps=1),dict(resumes=1),dict(missing=1),dict(errors=1)]:
            with self.assertRaises(RuntimeError):f.judge(dict(s,**bad),e,g,c,43200)
        for altered in (e[:-1],e[::-1],[dict(e[0],build="two")]+e[1:]):
            with self.assertRaises(RuntimeError):f.judge(s,altered,g,c,43200)
    def test_simulation(self):
        # Disposable, accelerated control test. No production PASS evidence.
        with tempfile.TemporaryDirectory() as folder:
            p=Path(folder)/"mock"
            gen="a"*32
            def fake_prepare(p):
                for x in f.SOURCES:
                    dest=p/"src"/x
                    dest.parent.mkdir(parents=True,exist_ok=True)
                    dest.write_bytes((f.ROOT/x).read_bytes())
                (p/"ready.txt").write_text(gen)
                dll=p/"builds"/gen/"PerfNight.dll"
                dll.parent.mkdir(parents=True)
                dll.write_bytes(b"not a DLL")
                f.save(p/"lock.json",dict(commit=f.COMMIT,build=gen,files=f.fingerprint(p,gen)))
                return gen
            def fake_run(cmd,**kwargs):
                rows=f.read(Path(cmd[-1]))['Tracks']
                return f.subprocess.CompletedProcess(cmd,0,stdout='WINDOW OK '+str(sum(map(len,rows.values()))),stderr='')
            with patch.object(f,'prepare',fake_prepare),patch.object(f.subprocess,'run',side_effect=fake_run) as proc,patch.object(
                f.time,'monotonic',side_effect=range(0,43400)),patch.object(f.time,'sleep'),patch.object(sys,'argv',[]):
                self.assertEqual(f.run(p),0)
                self.assertEqual(proc.call_count,171)
            (p/"builds"/gen/"PerfNight.dll").write_bytes(b"changed")
            with self.assertRaises(RuntimeError):f.verify(p,43200)
    def test_no_reuse(self):
        with tempfile.TemporaryDirectory() as folder,patch.object(f.shutil,'which',return_value='mock'):
            with self.assertRaisesRegex(RuntimeError,"unused"):f.prepare(Path(folder))
if __name__=="__main__":unittest.main()
