"""12 active hours, synthetic samples only. No device commands, automatic edits or retries."""
import argparse, datetime, json, os, pathlib, shutil, sqlite3, subprocess, time, uuid
from decimal import Decimal, ROUND_HALF_EVEN
P=pathlib.Path
TOTAL=43200
STEP=15
def write(p,v):
    tmp=p.with_suffix('.tmp')
    tmp.write_text(json.dumps(v,ensure_ascii=False,allow_nan=False),encoding='utf8')
    os.replace(tmp,p)

def sample(i,j,ms):
    # Every half-hour cycle rotates faults among the 16 device identities.
    k=(j+i//120)%16
    pos=i%120
    fault=pos==55
    ver='1.0 ('+str(120+j%3)+')'
    level=90-(pos//(9+j%4))
    if k==5 and fault:level+=3
    if k==6:level=88
    if k==7 and pos==0:level=100
    return dict(Ms=ms,Utc=(datetime.datetime(2020,1,1,tzinfo=datetime.timezone.utc)+
        datetime.timedelta(milliseconds=ms)).isoformat(),App='demo.other' if k==4 and fault else 'demo.space',
        Version='1.0 (125)' if k==3 and fault else ver,Battery=None if k==8 and fault else level,
        Temp=31+pos/45+j/50,Discharge=(None if k==2 else False) if k in (1,2) and fault else True,
        Power='unknown' if k==2 and fault else 'external' if k==1 and fault else 'discharging',
        Thermal=0,Mirror=not(k==9 and fault),Active=not(k==10 and fault),Probe=None,
        Gap='disconnect' if k==0 and fault else None,AppStart=1,Generation=2 if k==11 and fault else 1,
        Stream='960x540')

def oracle(rows):
    a,b=rows[0],rows[-1]
    dt=b['Ms']-a['Ms']
    if dt<1200000:return None
    fields=('App','Version','Generation','AppStart','Mirror','Stream')
    for r in rows:
        if (r['Gap'] or r['Discharge'] is not True or not r['Active'] or
            not (0<(r['Battery'] or 0)<100) or any(r[f]!=a[f] for f in fields)):return None
    if any(not 0<y['Ms']-x['Ms']<=22500 or y['Battery']>x['Battery'] for x,y in zip(rows,rows[1:])):return None
    drop=a['Battery']-b['Battery']
    if drop<=0:return None
    return float((Decimal(3600000*drop)/dt).quantize(Decimal('.01'),rounding=ROUND_HALF_EVEN))

def window(db,i):
    tracks={}
    start=(i//120)*120
    for key,data in db.execute('select device,row from readings where tick>=? order by tick,device',(start,)):
        tracks.setdefault(key,[]).append(json.loads(data))
    assert len(tracks)==16 and all(len(x)==i-start+1 for x in tracks.values())
    return dict(Tracks=tracks,Expected={k:oracle(v) for k,v in tracks.items()})

def tick(db,i,ms):
    with db:
        db.executemany('insert into readings values(?,?,?)',
            ((i,'PRIVATE_%02d'%j,json.dumps(sample(i,j,ms))) for j in range(16)))
    return window(db,i) if i%20==19 or i%120==1 else None

def open_db(p):
    db=sqlite3.connect(p)
    db.execute('create table if not exists readings(tick integer,device text,row text,primary key(tick,device))')
    return db

def ledger(db,i,w):
    # Independent persistent reference ledger; never reads a classroom database.
    with db:
        db.execute("""create table if not exists windows(
            tick integer, device text, version text, seconds real, drop_pct real, rate real,
            primary key(tick,device))""")
        for key,l in w['Tracks'].items():
            ver=l[0]['Version'] if all(x['Version']==l[0]['Version'] for x in l) else 'mixed'
            db.execute('insert into windows values(?,?,?,?,?,?)',
                (i,key,ver,(l[-1]['Ms']-l[0]['Ms'])/1000,l[0]['Battery']-l[-1]['Battery'],w['Expected'][key]))
    # Use only disjoint end windows for version trends.
    return db.execute("""select version,count(*),round(3600*sum(drop_pct)/sum(seconds),2)
        from windows where tick%120=0 and rate is not null group by version order by version""").fetchall()

def check(p,w,gen):
    dll=p/'builds'/gen/'PerfNight.dll'
    tmp=p/'window.json'
    write(tmp,w)
    r=subprocess.run(['dotnet',str(dll),str(tmp)],cwd=p,capture_output=True,timeout=45,
                     encoding='utf8',errors='replace')
    total=sum(map(len,w['Tracks'].values()))
    if r.returncode or r.stdout.strip().splitlines()[-1:]!=['WINDOW OK '+str(total)]:
        raise RuntimeError(str(r.returncode)+' '+(r.stdout+r.stderr)[-2500:])

def main():
    a=argparse.ArgumentParser()
    a.add_argument('folder',type=P)
    a.add_argument('--resume',action='store_true')
    opt=a.parse_args()
    p=opt.folder.resolve()
    p.mkdir(exist_ok=True,parents=True)
    # OS lock is released on crash, without terminating any other process.
    lock=open(p/'run.lock','a+b')
    if os.name=='nt':
        import msvcrt
        lock.seek(0)
        msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
    else:
        import fcntl
        fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
    state=p/'status.json'
    if state.exists()!=opt.resume:raise SystemExit('new folder required, or --resume an interrupted run')
    if opt.resume:
        s=json.loads(state.read_text(encoding='utf8'))
        if s['active']>=TOTAL:raise SystemExit('already finished')
        s['resumes']+=1
    else:
        if (p/'samples.db').exists():raise SystemExit('existing evidence')
        s=dict(active=0,resumes=0,gaps=0,ok=0,errors=0,missing=0,blocked=[],valid=0,checks=0,builds={})
    db=open_db(p/'samples.db')
    n=db.execute('select count(*) from readings').fetchone()[0]
    if n%16 or n<16*s.get('ticks',0):raise SystemExit('inspect database before resume')
    i=n//16
    if opt.resume and i!=s.get('ticks',0):s['gaps']+=1
    s.setdefault('builds',{})
    def status(label):
        s.update(status=label,utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),ticks=i,pid=os.getpid())
        write(state,s)
    def log(kind,**kw):
        with (p/'events.jsonl').open('a',encoding='utf8') as f:
            print(json.dumps(dict(tick=i,active=s['active'],kind=kind,**kw),ensure_ascii=False),file=f)
    start=time.monotonic()
    last=start
    base=s['active']
    due=base if not i else base+STEP
    status('RUNNING')
    try:
        while s['active']<TOTAL:
            if (p/'STOP').exists():status('STOPPED');return
            now=time.monotonic()
            delta=now-last
            last=now
            if delta>60:
                s['gaps']+=1
                start+=delta
                log('clock_gap',seconds=delta)
            s['active']=round(base+now-start,3)
            if s['active']>=TOTAL:break
            if s['active']<due:
                time.sleep(min(1,due-s['active']))
                continue
            if shutil.disk_usage(p).free<512*1024**2:
                status('DISK_LOW');return
            if s['active']-due>7.5:s['gaps']+=1
            w=tick(db,i,round(s['active']*1000))
            i+=1
            due=max(due+STEP,s['active']+8)
            if w:
                s['checks']+=1
                s['synthetic_trends']=ledger(db,i,w)
                s['valid']+=sum(v is not None for v in w['Expected'].values())
                gen='none'
                try:
                    if (p/'ready.txt').exists():
                        gen=(p/'ready.txt').read_text(encoding='ascii').strip()
                        uuid.UUID(hex=gen)
                        if len(gen)!=32 or not gen.isalnum():raise ValueError('invalid build id')
                    if gen=='none' or gen in s['blocked']:
                        s['missing']+=1
                        log('reference_only',build=gen)
                    else:
                        check(p,w,gen)
                        s['ok']+=1
                        s['builds'][gen]=s['builds'].get(gen,0)+1
                        log('window_ok',build=gen)
                except Exception as e:
                    s['errors']+=1
                    if gen not in s['blocked']:s['blocked'].append(gen)
                    log('check_failed',build=gen,error=str(e)[:3000])
                    write(p/f'failed-{i}.json',w)
            status('RUNNING')
        integrity=db.execute('pragma integrity_check').fetchall()
        count=db.execute('select count(*) from readings').fetchone()[0]
        clean=(i==2880 and count==46080 and integrity==[('ok',)] and s['ok']==s['checks']==168
               and not any(s[k] for k in ('resumes','gaps','errors','missing')) and s['valid']>0 and
               len(s['builds'])==1 and sum(s['builds'].values())==168)
        s['integrity']=integrity
        s['ledger_rows']=db.execute('select count(*) from windows').fetchone()[0] if s['checks'] else 0
        clean=clean and s['ledger_rows']==2688 and len(s.get('synthetic_trends',[]))==3
        status('SYNTHETIC_PASS' if clean else 'PARTIAL')
    except BaseException as e:
        log('interrupted',error=repr(e))
        status('INTERRUPTED')
        raise
    finally:
        db.close()
        lock.close()
if __name__=='__main__':main()
