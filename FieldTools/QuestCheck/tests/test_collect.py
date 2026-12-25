import contextlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import io
import json
from pathlib import Path
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import collect as c

KEY = 'A1B2C3D4E5F67890'
HOST = '127.0.0.1'
GOOD = dict(ok=True, deviceId=KEY, deviceIdAvailable=True, deviceName='do-not-store', serial='SECRET',
            ip=HOST, managerConnected=True, autoCapturePause=dict(paused=False),
            streamGeneration=2, streamState="RUNNING", encodedFrameCount=3, frameAgeMs=100,
            battery=85, batterySampleValid=True, batterySampleAgeMs=10, isCharging=False,
            batterySampleAtElapsedMs=4900, deviceUptimeMs=5000, chargingStatus="Discharging",
            interactive=True, deviceIdle=False, powerSampleValid=True, powerSampleAgeMs=100)


def simulate(minutes=100, poll=None, count=1):
    t = [0]
    def wait(delay):
        t[0] += delay
    def now():
        return t[0]
    def data(_):
        ms = int(now()*1000)
        return c.project(dict(GOOD, deviceUptimeMs=5000+ms, batterySampleAtElapsedMs=4900+ms,
                              battery=85-int(now()//120), encodedFrameCount=ms//100), KEY)
    output = io.StringIO()
    with contextlib.redirect_stdout(io.StringIO()):
        c.record([(HOST,18080,KEY)]*count, output, minutes, now, wait, poll or data)
    return output.getvalue()


class CollectorTests(unittest.TestCase):
    def test_reject_wrong_network_or_port(self):
        for host in ['host', '169.254.0.1', '0.0.0.0', '100.64.1.2', '::1', '1.1.1.1', '127.0.0.1/path']:
            with self.assertRaises(ValueError):
                c.read_targets([dict(ip=host,deviceId=KEY)])
        for port in [True,0,65536,'80']:
            with self.assertRaises(ValueError):
                c.read_targets([dict(ip=HOST,port=port,deviceId=KEY)])

    def test_targets_unique(self):
        a = dict(ip='192.168.1.20',deviceId=KEY.lower())
        self.assertEqual(c.read_targets([a]), [('192.168.1.20',18080,KEY)])
        for b in [dict(a,ip=HOST),dict(a,deviceId='A'*16)]:
            with self.assertRaises(ValueError):
                c.read_targets([a,b])
        for key in ['0'*16,'b2097cdcf576c50c','',None]:
            with self.assertRaises(ValueError):
                c.read_targets([dict(a,deviceId=key)])

    def test_target_limit(self):
        items=[dict(ip='10.1.1.'+str(i),deviceId=f'{i:016X}') for i in range(1,18)]
        self.assertEqual(16,len(c.read_targets(items[:16])))
        for x in [items,[],None]:
            with self.assertRaises(ValueError):
                c.read_targets(x)

    def test_minimized(self):
        sample=c.project(GOOD,KEY)
        self.assertEqual(85,sample['battery'])
        self.assertEqual('drain',sample['supply'])
        for secret in [KEY, HOST, 'do-not-store', 'SECRET', 'deviceId', 'serial', 'ip"', 'deviceName']:
            self.assertNotIn(secret,json.dumps(sample))

    def test_invalid_or_stale(self):
        for invalid in [{'batterySampleAgeMs':30001},{'battery':True},{'battery':101},{'batterySampleValid':1}]:
            self.assertIsNone(c.project(dict(GOOD,**invalid),KEY)['battery'])
        self.assertIsNone(c.project(dict(GOOD,powerSampleAgeMs=30001),KEY)['interactive'])
        self.assertIsNone(c.project(dict(GOOD,deviceIdle=0),KEY)['idle'])
        self.assertEqual('unknown',c.project(dict(GOOD,chargingStatus="Not charging"),KEY)['supply'])
        self.assertEqual('charge',c.project(dict(GOOD,isCharging=True),KEY)['supply'])

    def test_indefinite_stop(self):
        pause=dict(paused=True,indefinite=True,reason='MANUAL_STOP')
        self.assertTrue(c.project(dict(GOOD,autoCapturePause=pause),KEY)['stopped'])
        self.assertIsNone(c.project(dict(GOOD,autoCapturePause=dict(pause,indefinite=False)),KEY)['stopped'])
        self.assertFalse(c.project(GOOD,KEY)['stopped'])

    def test_identity_quarantine(self):
        calls=[]
        def wrong(target):
            calls.append(target)
            return c.project(dict(GOOD,deviceId='B'*16),KEY)
        rows=simulate(1,wrong).splitlines()
        self.assertEqual(len(calls),1)
        self.assertEqual(len(rows),7)
        self.assertTrue(all(json.loads(r)['Devices'][0]['error']=='identity' for r in rows))

    def test_full_class(self):
        rows=list(map(json.loads,simulate().splitlines()))
        self.assertEqual(601,len(rows))
        self.assertEqual(6000,rows[-1]['Seconds'])
        self.assertEqual(35,rows[-1]['Devices'][0]['battery'])

    def test_no_approval_and_existing_output(self):
        with tempfile.TemporaryDirectory() as td:
            f=Path(td)/'targets.json'
            out=Path(td)/'q.jsonl'
            f.write_text(json.dumps([dict(ip=HOST,deviceId=KEY)]))
            for extra in [[],['--approved']]:
                if extra: out.write_text("unchanged")
                with patch.object(sys,'argv',['collect.py',str(f),str(out)]+extra), patch.object(c,'sample') as poll:
                    with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                        c.main()
                    poll.assert_not_called()
                if not extra: self.assertFalse(out.exists())
            self.assertEqual(out.read_text(),"unchanged")

    def test_validate_only_no_network(self):
        with tempfile.TemporaryDirectory() as td:
            f=Path(td)/'targets.json'
            f.write_text(json.dumps([dict(ip=HOST,deviceId=KEY)]), encoding='utf-8-sig')
            with patch.object(sys,'argv',['collect.py',str(f),'--validate-only']), patch.object(c,'record') as run:
                with contextlib.redirect_stdout(io.StringIO()):
                    self.assertEqual(c.main(),0)
                run.assert_not_called()
                self.assertEqual([f], list(Path(td).iterdir()))

    def test_internal_identification(self):
        raw=dict(GOOD,deviceNameSource="custom",deviceName="A-05",serial="QTEST1234")
        row=c.project(raw,KEY,True)
        self.assertEqual((row['deviceId'],row['serial'],row['agentId']),(KEY,'QTEST1234','A-05'))
        self.assertNotIn(HOST,json.dumps(row))
        self.assertEqual(c.project(raw,'B'*16,True),{'error':'identity'})
        self.assertNotIn('agentId',c.project(raw,KEY,False))

    def test_cleared_and_unknown(self):
        row=c.project(dict(GOOD,deviceNameSource="custom",deviceNameExplicitlyCleared=True,serial="UNKNOWN"),KEY,True)
        self.assertIsNone(row["serial"])
        self.assertIsNone(row["agentId"])
        self.assertTrue(row["agentIdCleared"])
        self.assertIsNone(c.project(dict(GOOD,deviceNameSource="generated"),KEY,True)["agentId"])

    def test_real_loopback_http_get_only(self):
        observed=[]
        class Handler(BaseHTTPRequestHandler):
            def log_message(self,*args): pass
            def do_GET(self):
                observed.append((self.path,list(self.headers.keys())))
                code,data=responses.pop(0)
                self.send_response(code)
                self.send_header('Location','http://127.0.0.1:1/command')
                self.end_headers()
                self.wfile.write(data)
        responses=[(200,json.dumps(GOOD).encode()),(302,b''),(503,b''),(200,b'{}'),(200,b'bad'),(200,b'x'*(c.MAX_BODY+1))]
        with HTTPServer((HOST,0),Handler) as server:
            runner=threading.Thread(target=server.serve_forever,daemon=True)
            runner.start()
            try:
                target=(HOST,server.server_port,KEY)
                self.assertEqual(c.sample(target)['frames'],3)
                for result in ['http','http','invalid','invalid','size']:
                    self.assertEqual(c.sample(target),{'error':result})
                self.assertEqual(len(observed),6)
                for path,headers in observed:
                    self.assertEqual(path,'/status')
                    self.assertTrue(set(headers)<= {'Host','Accept','Connection','Accept-Encoding'})
            finally:
                server.shutdown()
                runner.join(timeout=2)


if __name__=='__main__':
    unittest.main()
