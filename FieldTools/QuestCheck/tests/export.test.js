'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const os=require('node:os');
const {spawnSync}=require('node:child_process');

test('standalone verified summary, shared mode, malformed file and no overwrite',()=>{
  assert.match(path.basename(process.execPath),/^node(?:\.exe)?$/i,'Use a standalone Node runtime');
  const root=fs.mkdtempSync(path.join(os.tmpdir(),'mq-export-'));
  try {
    const input=path.join(root,'field.jsonl'), output=path.join(root,'out.json');
    const run=(...args)=>spawnSync(process.execPath,[path.join(__dirname,'../export.cjs'),input,output,...args],
      {encoding:'utf8',timeout:10000,windowsHide:true});
    const rows=[0,10].map(Seconds=>JSON.stringify({Format:'MQ-Field-1',Run:'123456789ABCDEF0',
      Seconds,Interval:10,Devices:[{slot:1,deviceId:'123456789ABCDEF0',serial:'QTEST1234',
        agentId:'A-05',agentIdCleared:false,frames:Seconds+1,gen:1,state:'RUNNING',age:0}]}));
    fs.writeFileSync(input,rows.join('\n'));
    const saved=run();
    assert.equal(saved.status,0,saved.stderr);
    assert.equal(JSON.parse(saved.stdout).verified,true);
    const payload=fs.readFileSync(output,'utf8');
    assert.equal(JSON.parse(payload).devices[0].agentId,'A-05');
    assert.equal(JSON.parse(payload).devices[0].serial,'QTEST1234');
    assert.ok(!payload.includes('123456789ABCDEF0'));
    assert.equal(run('--shared').status,1);
    assert.equal(fs.readFileSync(output,'utf8'),payload);
    fs.unlinkSync(output);
    assert.equal(run('--shared').status,0);
    assert.doesNotMatch(fs.readFileSync(output,'utf8'),/QTEST1234|A-05/);
    fs.unlinkSync(output);
    fs.writeFileSync(input,'broken');
    assert.equal(run().status,1);
    assert.deepEqual(fs.readdirSync(root),['field.jsonl']);
  } finally { fs.rmSync(root,{recursive:true,force:true}); }
});
