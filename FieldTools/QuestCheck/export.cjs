'use strict';
// Standalone Node 20+. Do not launch Code.exe to emulate a Node runtime.
const fs=require('node:fs/promises');
const path=require('node:path');
const MQA=require('./audit.js');
async function main([input,out,...args]) {
  const shared=args[0]==='--shared';
  const file=args[0]==='--registry' && args[1];
  if(!input || !out || !/\.jsonl$/i.test(input) || !/\.json$/i.test(out) ||
     (args.length && !(shared && args.length===1) && !(file && args.length===2)))
    throw Error('usage');
  const handle=await fs.open(input,'r');
  let result;
  try {
    const {size}=await handle.stat();
    result=await MQA.parse({size,slice:(a,b)=>({arrayBuffer:async()=>{
      const bytes=Buffer.alloc(Math.min(size,b)-a);
      let pos=0;
      while(pos<bytes.length){
        const read=await handle.read(bytes,pos,bytes.length-pos,a+pos);
        if(!read.bytesRead) throw Error('truncated');
        pos+=read.bytesRead;
      }
      return bytes;
    }})});
    if((await handle.stat()).size!==size) throw Error('active');
  } finally { await handle.close(); }
  let lookup=null;
  if(file){
    if((await fs.stat(file)).size>4000000) throw Error('registry');
    lookup=MQA.registry(JSON.parse((await fs.readFile(file,'utf8')).replace(/^\uFEFF/,'')));
  }
  const summary=MQA.summary(result,false,!shared,lookup);
  const bytes=JSON.stringify(summary,null,2);
  const temp=path.resolve(out)+'.'+require('node:crypto').randomUUID()+'.tmp';
  const h=await fs.open(temp,'wx',0o600);
  try {
    try {await h.writeFile(bytes); await h.sync();} finally {await h.close();}
    if(await fs.readFile(temp,'utf8')!==bytes) throw Error('verify');
    await fs.link(temp,out);
    const saved=await fs.readFile(out,'utf8');
    if(saved!==bytes || JSON.parse(saved).devices.length!==result.devices.length) throw Error('verify');
    console.log(JSON.stringify({verified:true,devices:result.devices.length,bytes:Buffer.byteLength(saved),
      serials:summary.devices.filter(d=>d.serial).length,agentIds:summary.devices.filter(d=>d.agentId).length}));
  } finally {await fs.unlink(temp);}
}
main(process.argv.slice(2)).catch(err=>{
  console.error(err.code==='EEXIST'?'출력 파일이 이미 있습니다. 새 이름을 사용하세요.':
    '저장 미확인 · 완료된 JSONL, 등록부, 쓰기 가능한 로컬 NTFS 경로를 확인하세요. node export.cjs input.jsonl new.json [--registry registry.json | --shared]');
  process.exitCode=1;
});
