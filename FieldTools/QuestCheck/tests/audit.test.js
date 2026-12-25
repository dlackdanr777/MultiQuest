'use strict';
const test = require('node:test');
const eq = require('node:assert/strict');
const {create,parse} = require('../audit.js');
const a='123456789ABCDEF0', b='9876543210ABCDEF';
const device=(t,extra={})=>({
  DeviceId:a, StreamState:'RUNNING', CaptureGeneration:1, SourceEncodedFrames:10*t+1,
  SourceAdvanced:true, SourceFrameAgeMs:200, ReceiveBlocked:false, PlayerSessionGeneration:1,
  IsPlaying:true, IsFrozen:false, HasVideoOutputEvidence:true, RecoveryActive:false,
  ProductTileCreated:true,VideoViewVisible:true,VideoViewConnected:true,
  VideoViewWidth:640,VideoViewHeight:360,...extra
});
const frame=(t,dev=[device(t)])=>({ManagerPid:10, Mode:'ProductTile', ProductTileStage:'Video',
  CapturedAtUtc:new Date(1690000000000+t*1000).toISOString(), IsolationSeconds:t, Devices:dev});
const field=(t,extra={})=>({Format:'MQ-Field-1',Run:'98765abcde000111',Interval:10,Seconds:t,
  Devices:[{slot:1,battery:90-Math.floor(t/100),batteryTick:20000+t*1000,uptime:22000+t*1000,
    gen:2,frames:1+t*10,age:50,supply:'drain',state:'RUNNING',interactive:true,idle:false,...extra}]});
function audit(...rows) {
  const session=create();
  rows.forEach(row=>session.append(row));
  return session.result().devices[0];
}
function lesson(edit=()=>({})) {
  const session=create();
  for(let t=0;t<=6000;t+=10) session.append(field(t,edit(t)));
  return session.result().devices[0];
}

test('first RUNNING is pending, later samples must advance',()=>{
  eq.equal(audit(frame(1),frame(2)).firstGood,1);
  eq.equal(audit(frame(1),frame(2)).seconds.init,1);
});
test('constant count, static replay and moving VLC clock do not establish output',()=>{
  const d=audit(...Array.from({length:11},(_,i)=>frame(i,[device(i,{SourceEncodedFrames:5,TimeChangedCount:i,DisplayedPictures:i})])));
  eq.equal(d.firstGood,null);
  eq.equal(d.lastState,'stalled');
});
test('no carryover on counter rollback or generation change',()=>{
  for(const extra of [{CaptureGeneration:2},{SourceEncodedFrames:0}])
    eq.equal(audit(frame(0),frame(1),frame(2,[device(2,extra)])).lastState,'init');
});
test('stale source and invalid evidence are distinct',()=>{
  for(const [extra,expected] of [[{SourceFrameAgeMs:8001},'stalled'],[{SourceAdvanced:false},'stalled'],
    [{SourceAdvanced:0},'unknown'],[{SourceEncodedFrames:null},'unknown'],[{IsPlaying:null},'unknown'],
    [{StreamState:'STOPPED'},'inactive'],[{HasVideoOutputEvidence:false},'player']])
    eq.equal(audit(frame(0),frame(1,[device(1,extra)])).lastState,expected);
});
test('only visible, sized, attached and unfrozen product tiles count',()=>{
  for(const extra of [{IsFrozen:true},{IsPlaying:false},{VideoViewWidth:0},{VideoViewHeight:0},
    {VideoViewVisible:false},{VideoViewConnected:false},{ProductTileCreated:false}])
    eq.equal(audit(frame(0),frame(1,[device(1,extra)])).lastState,'player');
});
test('reordering devices preserves identity and export is scrubbed',()=>{
  const d=audit(frame(0,[device(0,{Host:'10.0.0.4'}),device(0,{DeviceId:b})]),
    frame(1,[device(1,{DeviceId:b,ReceiveBlocked:true}),device(1,{DeviceId:a.toLowerCase()})]));
  eq.equal(d.lastState,'output');
  for(const x of [a,b,'10.0.0.4']) eq.ok(!JSON.stringify(d).includes(x));
});
test('missing device, unknown interval and fresh baseline after gap',()=>{
  const d=audit(frame(0),frame(1),frame(2,[]),frame(22),frame(23));
  eq.equal(d.seconds.missing,20);
  eq.equal(d.seconds.init,2);
  eq.equal(d.seconds.output,1);
  eq.equal(d.longestGap,20);
  eq.equal(audit(frame(0),frame(1),frame(21)).lastState,'init');
});
test('duplicated and unreliable identities rejected',()=>{
  for(const id of ['0000000000000000','B2097CDCF576C50C','<img/>',''])
    eq.throws(()=>audit(frame(0,[device(0,{DeviceId:id})])));
  eq.throws(()=>audit(frame(0,[device(0),device(0)])));
});
test('PID change, reversed clocks, Probe and mixed formats cannot be combined',()=>{
  for(const r of [{...frame(2),ManagerPid:22}, {...frame(3),IsolationSeconds:0}, frame(1),frame(0),
    {...frame(2),Mode:'Probe'}, {...frame(2),ProductTileStage:'Diagnostic'}, field(10)])
    eq.throws(()=>audit(frame(1),r));
});
test('lifetime gauges have independent last snapshot semantics',()=>{
  const s=create(); s.append(frame(0)); s.append({...frame(1),DispatcherDelayMs:20,PendingRecoveries:2,
    RtspLifetime:{CreatedTiles:4,DisposedTiles:2,CreatedPlayers:6,DisposedPlayers:4,CreatedMedia:6,DisposedMedia:5}});
  eq.deepEqual(s.result().lifetime,[2,2,1]);
  s.append(frame(2));
  eq.equal(s.result().lifetime,null);
  eq.equal(s.result().maxDelay,20);
  eq.equal(s.result().maxPending,2);
});
test('100-min valid discharge has measured delta, no PC output',()=>{
  const d=lesson();
  eq.equal(d.delta,60);
  eq.equal(d.lastState,'source');
  eq.equal(d.seconds.output,undefined);
});
test('excluded battery intervals do not become consumption estimates',()=>{
  for(const change of [{battery:null},{batteryTick:0},{uptime:0},{supply:'charge'},
    {supply:'unknown'},{battery:99},{error:'identity'},{error:'http'}])
    eq.equal(lesson(t=>t===3000?change:{}).delta,null);
  eq.equal(audit(field(0),field(10),field(6000)).delta,null);
  eq.equal(audit(field(0),field(10)).delta,null);
});
test('power transitions and wake delays are sampled independently',()=>{
  const d=audit(field(0),field(10,{interactive:false}),field(20,{frames:101}),field(30));
  eq.deepEqual(d.wakeDelays,[10]);
  eq.equal(d.sleeping,1);
  eq.equal(d.lastState,'source');
});
test('stop evidence requires a second stopped observation to flag activity',()=>{
  const d=audit(field(0),field(10,{stopped:true}),field(20,{stopped:true}),field(30));
  eq.equal(d.stopConflict,1);
  eq.equal(d.seconds.stopped,20);
  eq.equal(d.lastState,'init');
});
test('read errors do not prove sleep or STOP',()=>{
  eq.equal(audit(field(0),field(10,{error:'invalid'})).lastState,'response');
  eq.equal(audit(field(0),field(10,{error:'identity'})).lastState,'identity');
});
test('stream parser accepts BOM, CRLF, multiline chunks and incomplete final newline',async()=>{
  const blob=new Blob(['\ufeff'+JSON.stringify({...frame(0),note:'반'.repeat(95000)})+'\r\n'+JSON.stringify(frame(1))]);
  eq.equal((await parse(blob)).count,2);
  await eq.rejects(parse(new Blob(['{}broken'])));
  await eq.rejects(parse(new Blob([JSON.stringify(frame(0))])));
  await eq.rejects(parse(new Blob([new Uint8Array([255,255])])));
});
test('240 minutes synthetic, ordering changes, A uninterrupted, B held 25 + 60 min',()=>{
  const s=create();
  for(let t=0;t<=14400;t++){
    const held=(t>=900&&t<2400)||(t>=5400&&t<9000);
    const pair=[device(t),device(t,{DeviceId:b,ReceiveBlocked:held,
      IsPlaying:!(held||t===2400||t===9000),PlayerSessionGeneration:1+Number(t>=2400)+Number(t>=9000)})];
    s.append(frame(t,t%2?pair.reverse():pair));
  }
  const r=s.result(),[x,y]=r.devices;
  eq.equal(r.count,14401);
  eq.equal(x.seconds.output,14399);
  eq.equal(x.playerChanges,0);
  eq.equal(y.seconds.blocked,5100);
  eq.equal(y.seconds.stopped,undefined);
  eq.equal(y.playerChanges,2);
  eq.deepEqual(y.restore,[{from:2400,seconds:1},{from:9000,seconds:1}]);
  for(const d of [x,y]) eq.equal(Object.values(d.seconds).reduce((sum,v)=>sum+v,0),14400);
});
test('post-lesson charging does not invalidate the first 100 minutes',()=>{
  const s=create();
  for(let t=0;t<=6000;t+=10) s.append(field(t));
  s.append(field(6010,{supply:'charge',battery:34}));
  eq.equal(s.result().devices[0].delta,60);
});
test('screen, management, RTSP and source evidence stay independent',()=>{
  const d=audit(field(0),field(10,{interactive:false,manager:true,clients:0,stopped:false}),
    field(20,{error:'invalid',manager:true}),field(30,{clients:'private',manager:'sensitive'}));
  eq.deepEqual(d.signals[1],{t:10,screen:false,manager:true,clients:0,stopped:false});
  eq.equal(d.segments[1].state,'source');
  eq.equal(d.signals[2].manager,null);
  eq.equal(d.signals[3].manager,null);
  eq.equal(d.signals[3].clients,null);
  eq.equal(d.stopConflict,0);
});
test('battery delta requires a matching elapsed time on the device',()=>{
  eq.equal(lesson(t=>({uptime:22000+t*500,batteryTick:20000+t*500})).delta,null);
});

const {summary,registry}=require('../audit.js');
const makeLookup=(rows)=>registry({FormatVersion:2,Registrations:rows});
const binding={DeviceId:a,TrustedSerial:'QTEST1234',UserId:'A-05',LastKnownIp:'192.168.0.5',LastGoodUserId:'OLD'};
function output(c={},last=c,lookup=null) {
  const s=create();
  s.append(frame(0,[device(0,c)]));
  s.append(frame(1,[device(1,last)]));
  return summary(s.result(),false,true,lookup).devices[0];
}
test('registry uses stable identity only',()=>{
  const d=output({}, {},makeLookup([binding]));
  eq.equal(d.serial,'QTEST1234');
  eq.equal(d.agentId,'A-05');
  eq.equal(d.agentIdSource,'registry');
  eq.equal(output({}, {},makeLookup([{...binding,DeviceId:b}])).serial,null);
  for(const secret of [a,'192.168.0.5','OLD']) eq.ok(!JSON.stringify(d).includes(secret));
});
test('field labels and shared export',()=>{
  const s=create();
  for(const t of [0,10])s.append(field(t,{deviceId:a,agentId:'서울 05',serial:'QTEST1234'}));
  const result=s.result(), d=summary(result).devices[0];
  eq.equal(d.agentId,'서울 05');
  eq.equal(d.serial,'QTEST1234');
  for(const payload of [result,summary(result,false,false),summary(result,true)])
    for(const secret of [a,'서울 05','QTEST1234']) eq.ok(!JSON.stringify(payload).includes(secret));
});
test('clear and name conflicts never use previous names',()=>{
  const map=makeLookup([binding]);
  eq.equal(output({AgentId:'A-05'},{AgentIdCleared:true},map).agentId,null);
  eq.equal(output({},{},makeLookup([{...binding,NameExplicitlyCleared:true}])).agentId,null);
  eq.equal(output({},{AgentId:'A-08'},map).agentIdSource,'conflict');
  eq.equal(output({AgentId:'01'},{AgentId:'05'}).agentId,'05');
});
test('serial mismatch, duplicates and placeholders',()=>{
  eq.throws(()=>makeLookup([binding,{...binding,DeviceId:b}]));
  eq.throws(()=>makeLookup([binding,binding]));
  eq.equal(output({Serial:'OTHER789'},{},makeLookup([binding])).serial,null);
  for(const Serial of ['MQSIM000001','UNKNOWN','UnknownSerial','192.168.1.1',a])
    eq.equal(output({Serial}).serial,null);
  const s=create();
  for(let t=0;t<=1;t++)s.append(frame(t,[a,b].map(DeviceId=>device(t,{DeviceId,Serial:'QTEST1234',AgentId:'01'}))));
  eq.ok(summary(s.result()).devices.every(d=>d.serial===null && d.agentId===null));
});
test('field slot reuse or identity failure discards labels',()=>{
  for(const change of [{deviceId:b},{error:'identity'}]){
    const s=create();
    s.append(field(0,{deviceId:a,agentId:'01',serial:'QTEST1234'}));
    s.append(field(10,change));
    eq.equal(summary(s.result()).devices[0].serialSource,'conflict');
  }
});
