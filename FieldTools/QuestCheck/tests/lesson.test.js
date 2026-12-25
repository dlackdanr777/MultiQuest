'use strict';
const test=require('node:test'), assert=require('node:assert/strict');
const {create,summary}=require('../audit.js');
const space='com.StoryWing.Solar_System';
function simulate(seconds=600,change=()=>{},count=1) {
  const session=create();
  for(let t=0;t<=seconds;t+=10) {
    const Devices=Array.from({length:count},(_,i)=>{
      const row={slot:i+1,lesson:space,lessonSince:20,interactive:true,idle:false,clients:1,stopped:false,
        state:'RUNNING',supply:'drain',battery:90-Math.floor(t/100),batteryTick:1000*t+50,
        uptime:1000*t+51,gen:1,frames:t*10+1,age:90};
      change(row,t,i);
      return row;
    });
    session.append({Format:'MQ-Field-1',Run:'1111111111111111',Interval:10,Seconds:t,Devices});
  }
  const first=session.result();
  assert.deepEqual(session.result().appBattery,first.appBattery);
  return first;
}
test('10 minutes at 6pp, zero and short',()=>{
  assert.equal(simulate().appBattery[0].ppPer10,6);
  assert.equal(simulate(590).appBattery.length,0);
  assert.equal(simulate(600,r=>r.battery=90).appBattery[0].ppPer10,null);
});
test('weighted 20 min/12pp and 10 min/3pp',()=>{
  const a=simulate(1200,(r,t,i)=>{if(i){r.battery=90-Math.floor(t/200);if(t>600) r.stopped=true;}},2);
  assert.equal(a.appBattery[0].ppPer10,5);
  assert.equal(a.devices[1].appBattery[0].ppPer10,3);
});
test('app switch, shared output and no identifiers',()=>{
  const a=simulate(1210,(r,t)=>{
    Object.assign(r,{agentId:'A-05',serial:'QDEMO12345',deviceId:'123456789ABCDEF0'});
    if(t>600) r.lesson='com.StoryWing.SpaceAppTest';
  });
  assert.equal(a.appBattery.length,2);
  assert.equal(summary(a).devices[0].agentId,'A-05');
  assert.doesNotMatch(JSON.stringify(summary(a,false,false)),/A-05|QDEMO|123456789ABCDEF0|lessonSince/);
});
test('no bridging invalid intervals',()=>{
  for(const extra of [{lesson:null},{lesson:'<script>'},{lessonSince:99},{supply:'charge'},{idle:true},
    {stopped:true},{clients:0},{frames:1},{gen:4},{battery:97},{batteryTick:1},{error:'identity'}]) {
    assert.equal(simulate(900,(r,t)=>{if(t===400)Object.assign(r,extra);}).appBattery.length,0);
  }
});
test('duplicates excluded, legacy and 16 slots',()=>{
  assert.equal(simulate(600,r=>r.deviceId='123456789ABCDEF0',2).appBattery.length,0);
  assert.equal(simulate(600,r=>delete r.lessonSince).appBattery.length,0);
  assert.equal(simulate(600,()=>{},16).appBattery[0].devices,16);
});
