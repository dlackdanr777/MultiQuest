"""Accelerated control tests. They cannot certify an overnight run."""
import tempfile, unittest, sys, sqlite3, json, uuid
from unittest.mock import patch
from pathlib import Path
import night

class Checks(unittest.TestCase):
    def test_rolling(self):
        db=night.open_db(':memory:')
        for i in range(120): w=night.tick(db,i,i*15000)
        self.assertEqual(len(w['Tracks']),16)
        self.assertEqual(sum(r!=None for r in w['Expected'].values()),4)
        self.assertEqual(db.execute('select count(*) from readings').fetchone()[0],1920)
        self.assertRaises(sqlite3.IntegrityError,night.tick,db,119,1785000)
        db.close()

    def test_block(self):
        with tempfile.TemporaryDirectory() as tmp:
            p=Path(tmp)
            (p/'ready.txt').write_text(uuid.uuid4().hex)
            with patch.object(sys,'argv',['night',tmp]),patch.object(night,'TOTAL',610),patch.object(
                night.time,'monotonic',side_effect=range(0,700)),patch.object(night.time,'sleep'),patch.object(
                night,'check',side_effect=RuntimeError('injected')) as run:
                night.main()
                self.assertEqual(run.call_count,1)
                s=json.loads((p/'status.json').read_text())
                self.assertEqual((s['status'],s['errors'],s['missing']),('PARTIAL',1,2))
                self.assertTrue((p/'failed-2.json').exists())

    def test_replace(self):
        with tempfile.TemporaryDirectory() as tmp:
            p=Path(tmp)
            ready=p/'ready.txt'
            old,new=uuid.uuid4().hex,uuid.uuid4().hex
            ready.write_text(old)
            def simulate(folder,w,gen):
                if gen==old:
                    ready.write_text(new)
                    raise RuntimeError('failed build')
            with patch.object(sys,'argv',['night',tmp]),patch.object(night,'TOTAL',610),patch.object(
                night.time,'monotonic',side_effect=range(0,700)),patch.object(night.time,'sleep'),patch.object(
                night,'check',side_effect=simulate):night.main()
            s=json.loads((p/'status.json').read_text())
            self.assertEqual((s['errors'],s['ok'],s['blocked']),(1,2,[old]))
            self.assertEqual(s['status'],'PARTIAL')

    def test_resume(self):
        with tempfile.TemporaryDirectory() as tmp:
            p=Path(tmp)
            (p/'STOP').touch()
            with patch.object(sys,'argv',['night',tmp]):night.main()
            self.assertEqual(json.loads((p/'status.json').read_text())['status'],'STOPPED')
            (p/'STOP').unlink()
            with patch.object(sys,'argv',['night',tmp,'--resume']),patch.object(night,'TOTAL',40),patch.object(
                night.time,'monotonic',side_effect=range(0,60)),patch.object(night.time,'sleep'):night.main()
            s=json.loads((p/'status.json').read_text())
            self.assertEqual((s['status'],s['resumes'],s['ticks']),('PARTIAL',1,3))

if __name__=='__main__':unittest.main()
