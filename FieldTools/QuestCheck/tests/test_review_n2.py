import json
from pathlib import Path
import sys
import tempfile
import unittest
from datetime import datetime,timedelta,timezone

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import review_n2 as r

KEYS=["A"*16,"B"*16]
BASE=datetime(2026,1,1,tzinfo=timezone.utc)


def timestamp(t):
    return (BASE+timedelta(seconds=t)).isoformat().replace("+00:00",".1234567Z")


def frames(t):
    paused = 900<=t<2400 or 5400<=t<9000
    stop = 3000<=t<4800
    items=[]
    for i,key in enumerate(KEYS):
        live=not i or not (paused or stop)
        items.append(dict(DeviceId=key,ReceiveBlocked=bool(i and paused),
            StreamState="STOPPED" if i and stop else "RUNNING",
            SourceEncodedFrames=36000 if i and stop else t*12,
            PlayerSessionGeneration=1+int(i and t>=2400),
            IsPlaying=live,IsFrozen=False,HasVideoOutputEvidence=live,
            VideoReadinessEvidence="NativeDecodedAndDisplayed" if live else "",
            DecodedVideoBlocks=t*12,DisplayedPictures=t*10))
    return items if t%2 else items[::-1]


def make_row(t):
    return dict(ManagerPid=42,CapturedAtUtc=timestamp(t),PendingRecoveries=0,
                Devices=frames(t),IsolationSeconds=t,Mode="ProductTile",ProductTileStage="Video")


def cp(t):
    return dict(ElapsedSeconds=t,CapturedAtUtc=timestamp(t),ManagerPid=42,PendingRecoveries=0,
                DeviceSnapshots=frames(t))


def metrics():
    rows=[dict(ElapsedSeconds=t,CapturedAtUtc=timestamp(t),ManagerCpuPercent=2,
        EncoderCpuPercent=6,ManagerHandleCount=110,ManagerThreadCount=12,
        ManagerWorkingSetBytes=2048,ManagerPrivateBytes=1024,EncoderPrivateBytes=250,
        EncoderWorkingSetBytes=270) for t in range(5,14400,5)]
    data=dict(Count=len(rows),ManagerHandleMax=110,ManagerThreadMax=12,
        ManagerWorkingSetMaxBytes=2048,ManagerPrivateMaxBytes=1024,EncoderPrivateMaxBytes=250,
        EncoderWorkingSetMaxBytes=270)
    for k,v in (("ManagerCpu",2),("EncoderCpu",6)):
        data[k]=dict(Average=v,P50=v,P95=v,Maximum=v)
    return rows,data


def fixture(root):
    folder=root/"manager"/"Video"
    folder.mkdir(parents=True)
    def write(name,data):
        (root/name).write_text(json.dumps(data),encoding="utf-8-sig")
    write("manifest.json",dict(kind="multiquest-agent-simulator",seed=303,count=2,
          agents=[dict(index=i,deviceId=k,source="local-rtsp",host="127.0.0.1") for i,k in enumerate(KEYS)]))
    samples,summary=metrics()
    write("resource-samples.json",samples)
    write("performance-summary.json",summary)
    write("checkpoints.json",[cp(t) for t in range(300,14401,300)])
    with (folder/"receive.jsonl").open("w",encoding="utf-8-sig") as f:
        for t in range(14401):
            f.write(json.dumps(make_row(t))+"\n")


class Review(unittest.TestCase):
    def test_full_synthetic_run(self):
        with tempfile.TemporaryDirectory() as td:
            root=Path(td)
            fixture(root)
            result=r.review(root)
            self.assertEqual(result["findings"],[])
            self.assertEqual(result["resources"]["Count"],2879)
            self.assertEqual(result["checkpoints"],48)
            self.assertEqual(result["video"]["B_receiveIsolationSeconds"],[[900,2400],[5400,9000]])
            self.assertEqual(result["video"]["B_nativeResumeSeconds"],[1,1,1])
            self.assertNotIn(KEYS[0],json.dumps(result))
            self.assertNotIn("127.0.0.1",json.dumps(result))
            (root/"manifest.json").write_text('{"count":2,"seed":303,"kind":"other"}')
            with self.assertRaises(ValueError):
                r.review(root)

    def test_nearest_rank(self):
        self.assertEqual(r.cpu([*range(1,21)])["P95"],19)
        self.assertEqual(r.cpu([2,7])["P50"],2)

    def test_resource_inconsistency(self):
        rows,summary=metrics()
        summary["ManagerCpu"]["P95"]=0
        rows[1]["ElapsedSeconds"]=11
        issues=set()
        r.resources(rows,summary,issues)
        self.assertEqual(issues,{"resource_cadence","summary_ManagerCpu"})

    def test_pid_and_identity(self):
        for change in ({"ManagerPid":11},{"Devices":[frames(1)[0]]*2}):
            with self.assertRaises(ValueError):
                r.video([{**make_row(1),**change}],KEYS,42,1,BASE.timestamp(),set())

    def test_checkpoint_and_normal_a(self):
        rows=[cp(i) for i in range(300,14401,300)]
        rows[5]["DeviceSnapshots"][1]["PlayerSessionGeneration"]=8
        rows[-1]["PendingRecoveries"]=1
        issues=set()
        r.checkpoints(rows,KEYS,BASE.timestamp(),issues)
        self.assertEqual(issues,{"A_player_changed","checkpoint_pending"})

    def test_frozen_counters_and_gaps(self):
        rows=[make_row(t) for t in [*range(1,14),24]]
        for row in rows:
            for d in row["Devices"]:
                d["DisplayedPictures"]=20
        issues=set()
        r.video(rows,KEYS,42,1,BASE.timestamp(),issues)
        self.assertTrue({"video_gap","A_native_progress_gap","B_native_progress_gap",
                         "B_receive","B_simulated_stop","video_end_clock"} <= issues)

    def test_stop_and_receive_separate(self):
        issues=set()
        result=r.video([make_row(t) for t in [1,900,2400,3000,4800]],KEYS,42,1,BASE.timestamp()+.123456,issues)
        self.assertEqual(result["B_receiveIsolationSeconds"],[[900,2400]])
        self.assertAlmostEqual(result["B_stoppedRunnerSeconds"][0][0],3000,places=3)
        self.assertIn("B_resume_evidence",issues)

    def test_stop_source_counter_change(self):
        rows=[make_row(t) for t in [1,3000,3001,3002]]
        rows[2]["Devices"][1]["SourceEncodedFrames"]=36001
        issues=set()
        r.video(rows,KEYS,42,1,BASE.timestamp(),issues)
        self.assertIn("B_stop_counter_change",issues)

    def test_bad_clock(self):
        with self.assertRaises(ValueError):
            r.video([make_row(2),make_row(1)],KEYS,42,1,BASE.timestamp(),set())
        with self.assertRaises(ValueError):
            r.utc({"CapturedAtUtc":"2026-01-01T00:00:01"})
