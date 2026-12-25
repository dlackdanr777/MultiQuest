'use strict';
const $ = id=>document.getElementById(id);
const colors={output:'#4bd7c1',source:'#72bdfa',stopped:'#ada1ff',blocked:'#9082e0',init:'#6196bc',
  player:'#ff8c82',stalled:'#ffc267',inactive:'#bd91d9',missing:'#39435b',response:'#ff886a',
  identity:'#fe788c',unknown:'#8496b6'};
const {clock,names}=MQA;
const time=n=>n==null?'—':n<60?Math.round(n*10)/10+'초':clock(n);
const level=n=>n==null?'—':n+'%';
const pp=n=>n==null?'미확인':n+'%p';
const reportMax=xs=>xs.length?xs.reduce((a,b)=>Math.max(a,b)):null;
let data, example, selected, page, lookup=null, report;
function refreshLabels() {
  if(!data) return;
  report=MQA.summary(data,example,$('includeIds').checked,lookup);
  const rows=report.devices;
  $('matched').textContent=example?'예시 · 식별 정보 없음':!report.identifiersIncluded?'외부 공유용 · 두 항목 제외':
    (lookup?'등록 파일 연결됨 · ':'')+'시리얼 '+rows.filter(d=>d.serial).length+'/'+rows.length+
    ' · 관리 ID '+rows.filter(d=>d.agentId).length+'/'+rows.length;
  const d=rows[selected];
  $('asset').textContent=!report.identifiersIncluded?'': '시리얼  '+(d.serial??'미확인')+
    '    ·    Agent 관리 ID  '+(d.agentId??(d.agentIdSource==='cleared'?'초기화됨':'미확인'))+
    ([d.serialSource,d.agentIdSource].includes('conflict')?'    ·    등록 충돌 확인 필요':'')+
    ([d.serialSource,d.agentIdSource].includes('registry')?'    ·    등록부 참조':'');
}
$('includeIds').onchange=()=>{ $('saveInfo').textContent=''; refreshLabels(); };
$('loadRegistry').onclick=()=>$('registry').click();
function unlink() {
  lookup=null;
  $('unlink').hidden=true;
  $('saveInfo').textContent='';
  refreshLabels();
}
$('unlink').onclick=unlink;
$('registry').onchange=async e=>{
  const f=e.target.files[0];
  if(!f) return;
  const token=data;
  unlink();
  $('save').disabled=true;
  $('loadRegistry').disabled=true;
  try {
    if(f.size>4000000) throw Error();
    const parsed=MQA.registry(JSON.parse(await f.text()));
    if(token!==data) return;
    lookup=parsed;
    $('unlink').hidden=false;
    refreshLabels();
  } catch {
    if(token===data) $('saveInfo').textContent='연결 실패 · 등록 파일 v2 형식과 ID·시리얼 중복을 확인하세요.';
  } finally {
    $('save').disabled=!data;
    $('loadRegistry').disabled=!data||example;
    e.target.value='';
  }
};
function el(tag,value,cls) {
  const node = document.createElement(tag);
  if(value!==undefined) node.textContent=value;
  if(cls) node.className=cls;
  return node;
}
function dot(key) {
  const node = el('i',undefined,'dot');
  node.style.backgroundColor=colors[key];
  return node;
}
function facts(id,entries) {
  $(id).replaceChildren(...entries.map(([k,v])=>{
    const node = el('section',k);
    node.append(el('b',v));
    return node;
  }));
}
function draw(canvas,d) {
  const ratio = Math.min(devicePixelRatio || 1,2);
  const w=canvas.width=Math.max(1,Math.round(canvas.clientWidth*ratio)),h=canvas.height=24*ratio;
  const ctx=canvas.getContext('2d'), x=t=>w*t/data.duration;
  for(const s of d.segments) {
    ctx.fillStyle=colors[s.state];
    ctx.fillRect(Math.floor(x(s.from)),0,Math.max(1, Math.ceil(x(s.to))-Math.floor(x(s.from))),h);
  }
  for(let i=1;i<4;i++){
    ctx.fillStyle='#0b102063';
    ctx.fillRect(Math.round(w*i/4),0,ratio,h);
  }
}
function timeline() {
  const axis=el('div',undefined,'axis'), ticks=el('div');
  for(let i=0;i<=4;i++) ticks.append(el('span',clock(data.duration*i/4)));
  axis.append(el('span','경과'),ticks,el('span',data.field?'잔량 변화':'출력 근거 구간'));
  $('graph').replaceChildren(axis);
  const keys=new Set();
  for(const [i,d] of data.devices.entries()) {
    const row=el('button',undefined,'series'), chart=el('canvas');
    row.onclick=()=>select(i);
    for(const s of d.segments) keys.add(s.state);
    const info=data.field ? level(d.battery[0]?.level)+' → '+level(d.battery.at(-1)?.level)
      : (d.seconds.output || 0) > 0 ? clock(d.seconds.output) : '미확인';
    row.append(el('span',d.name),chart,el('span',info));
    $('graph').append(row);
    draw(chart,d);
  }
  $('legend').replaceChildren(...Array.from(keys,key=>{
    const node=el('span',names[key],'keys');
    node.prepend(dot(key));
    return node;
  }));
}
function rows() {
  const spans=data.devices[selected].segments;
  const pages=Math.max(1,Math.ceil(spans.length/8));
  $('detail').replaceChildren(...spans.slice(page*8,page*8+8).map(s=>{
    const tr=el('tr'), status=el('td',names[s.state]);
    status.prepend(dot(s.state));
    tr.append(el('td',clock(s.from)),el('td',clock(s.to)),el('td',time(s.to-s.from)),status);
    return tr;
  }));
  $('paging').hidden=pages===1;
  $('prev').disabled=!page;
  $('next').disabled=page>=pages-1;
  $('page').textContent=(page+1)+' / '+pages;
}
function lessonTable(id,items) {
  const box=$(id);
  box.replaceChildren();
  if(!items?.length) {
    box.textContent=data.field?'집계 가능한 기록이 없습니다. 앱 활성 신호와 충전하지 않은 연속 미러링 10분이 필요합니다.':'';
    return;
  }
  const table=document.createElement('table');
  const header=table.createTHead().insertRow();
  for(const name of ['앱 이름','기기','합산 사용','잔량 감소','10분당 평균','10%p 사용 시간']) {
    const th=document.createElement('th');
    th.textContent=name;
    header.append(th);
  }
  const body=table.createTBody();
  for(const a of items) {
    const row=body.insertRow();
    const values=[a.app+' · '+a.variant,a.devices+'대',clock(a.seconds),pp(a.dropPp),
      a.ppPer10?pp(a.ppPer10):'변화 미감지',a.dropPp?'약 '+Math.round(a.seconds/6/a.dropPp)+'분':'추정 보류'];
    for(const value of values) row.insertCell().textContent=value;
    row.cells[4].style.color='var(--mint)';
    row.cells[4].style.fontWeight='700';
  }
  box.append(table);
}
function select(i) {
  selected=i;
  refreshLabels();
  page=0;
  const d=data.devices[i];
  document.querySelectorAll('.series').forEach((b,j)=>{
    b.classList.toggle('selected',i===j);
    b.setAttribute('aria-pressed',String(i===j));
  });
  lessonTable('deviceBattery',d.appBattery);
  $('which').textContent=d.name+' · 구간별 기록';
  $('now').textContent='마지막 표본 · '+names[d.lastState];
  $('now').style.color=colors[d.lastState];
  const alerts = [];
  if(data.field) {
    facts('facts', [['100분 잔량 감소',pp(d.delta)],['최저 잔량',level(d.battery.length ?
      d.battery.reduce((min,b)=>Math.min(min,b.level),100):null)],
      ['절전 추정 / 전원 표본',d.sleeping+' / '+d.powerKnown],['중지 중 원본 증가',d.stopConflict+'회']]);
    if(d.reasons.length) alerts.push('100분 해석 제한 · '+d.reasons.join(', '));
    if(d.stopConflict) alerts.push('명시적 중지 중 원본 증가가 관측됐습니다. 중지·정리 시각을 로그와 대조하세요.');
    if(d.wakeDelays.length) alerts.push('화면 활성 관측 후 원본 증가까지 최대 '+time(reportMax(d.wakeDelays))+' (10초 표본)');
    if(d.delta!==null) alerts.push('잔량 차이는 첫 100분 기준입니다. 절감 효과는 같은 조건의 비교 시험이 필요합니다.');
  } else {
    facts('facts',[['송출 세대 변경',d.changes+'회'],['플레이어 세대 변경',d.playerChanges+'회'],
      ['복구 중 진입 관측',d.retries+'회'],['수신 재개 후 출력까지 최대',time(reportMax(d.restore.map(r=>r.seconds)))]]);
    if(d.resuming!=null) alerts.push('수신 재개 후 출력 근거 대기 중');
    if(d.restore.length) alerts.push('수신 중지 해제 → 출력 근거 '+d.restore.slice(0,6).map(x=>clock(x.from)+'에서 '+time(x.seconds)).join(', '));
    if(!alerts.length) alerts.push('동일 세대의 원본 프레임 증가와 제품 타일의 출력 근거를 함께 확인합니다.');
  }
  if(d.longestGap>0) alerts.push('최장 기록 공백 '+time(d.longestGap));
  $('signals').hidden=!data.field;
  if(data.field) {
    $('point').max=d.signals.length-1;
    $('point').value=$('point').max;
    plotSignals();
  }
  $('explain').textContent=alerts.join('  ·  ');
  rows();
}
function plotSignals() {
  const d=data.devices[selected], tick=d.signals[Number($('point').value)];
  const at=d.battery.find(x=>x.t===tick.t);
  const yes=(x,a,b)=>x==null?'미확인':x?a:b;
  $('at').textContent=clock(tick.t);
  $('readout').textContent=[level(at?.level),'화면 '+yes(tick.screen,'활성','비활성'),
    '관리 '+yes(tick.manager,'연결','미연결'),'RTSP '+(tick.clients==null?'미확인':tick.clients+'개')].join('  ·  ');
  for(const key of ['battery','screen','manager','clients']) {
    const canvas=$(key+'Plot'), ratio=Math.min(2,devicePixelRatio||1);
    const w=canvas.width=Math.round(canvas.clientWidth*ratio), h=canvas.height=Math.round(canvas.clientHeight*ratio);
    const ctx=canvas.getContext('2d'), x=t=>(w-1)*t/data.duration;
    ctx.fillStyle=colors.missing;
    ctx.fillRect(0,0,w,h);
    if(key==='battery') {
      ctx.fillStyle='#131d33';
      ctx.fillRect(0,0,w,h);
      ctx.fillStyle='#37435c';
      for(const k of [0.25,0.5,0.75]) ctx.fillRect(0,h*k,w,ratio);
      ctx.strokeStyle=ctx.fillStyle='#ffcb74';
      ctx.lineWidth=2*ratio;
      ctx.beginPath();
      let prev;
      for(const b of d.battery) {
        const y=ratio+(h-2*ratio)*(1-b.level/100);
        if(!prev || b.t-prev.t>16) ctx.moveTo(x(b.t),y);
        else ctx.lineTo(x(b.t),y);
        ctx.fillRect(x(b.t)-ratio,y-ratio,2*ratio,2*ratio);
        prev=b;
      }
      ctx.stroke();
    } else {
      d.signals.forEach((sample,i)=>{
        const next=d.signals[i+1], v=sample[key];
        if(v==null || !next) return;
        const end=next.t-sample.t>16 ? sample.t+10 : next.t;
        ctx.fillStyle=v?colors.output:colors.stalled;
        ctx.fillRect(Math.floor(x(sample.t)),0,Math.ceil(x(end))-Math.floor(x(sample.t)),h);
      });
    }
    ctx.fillStyle='#fff';
    ctx.fillRect(Math.min(w-2*ratio,x(tick.t)),0,ratio*2,h);
  }
}
$('point').oninput=plotSignals;
function show(result,demo=false) {
  lookup=null;
  $('unlink').hidden=true;
  $('saveInfo').textContent='';
  $('loadRegistry').disabled=demo;
  data=result;
  $('lessons').hidden=!data.field;
  lessonTable('fleetBattery',data.appBattery);
  example=demo;
  $('error').hidden=true;
  $('save').disabled=false;
  $('dash').hidden=false;
  $('label').className=demo?'demo':'';
  $('label').textContent=(demo?'모의 데이터 · ':'불러온 기록 · ')+(data.field?'현장 수집 형식':'관리자 ProductTile')+' · '+data.count.toLocaleString()+'개 표본 시점';
  $('fieldDemo').classList.toggle('active',demo&&data.field);
  $('videoDemo').classList.toggle('active',demo&&!data.field);
  const ds=data.devices, ratio=n=>n+' / '+ds.length;
  const summary=[['관측 시간',clock(data.duration)],['기기 수',ds.length+'대']];
  if(data.field) {
    summary.push(['100분 잔량 차이 확인',ratio(ds.filter(d=>d.delta!==null).length)],
      ['명시적 중지 관측',ds.filter(d=>d.seconds.stopped>0||d.lastState==='stopped').length+'대']);
  } else {
    summary.push(['출력 근거 1회 이상',ratio(ds.filter(d=>d.firstGood!==null).length)],
      ['최대 동시 복구 대기',data.maxPending==null?'—':data.maxPending+'건']);
  }
  facts('stats',summary);
  $('plotTitle').textContent=data.field?'기기별 송출 상태':'기기별 수신 상태';
  $('note').textContent=data.field?'Q 번호는 대상 파일 순서입니다. 원본 증가만으로 헤드셋 착용이나 PC 표시 여부를 알 수 없습니다.':
    'D 번호는 최초 등장 순서입니다. PC 수신 중지는 Agent 수동 STOP과 구분합니다. 실제 화면의 움직임은 별도로 확인하세요.';
  $('foot').textContent=data.field?'수집 간격 10초 · 배터리와 화면 상태는 유효한 표본만 사용합니다.':
    '시험 시계 '+clock(data.isolation)+'  ·  UI 지연 최대 '+(data.maxDelay==null?'미확인':data.maxDelay.toFixed(1)+'ms')+
    '  ·  마지막 생성−해제 잔량 (타일 / 플레이어 / 미디어) '+(data.lifetime?.join(' / ')??'미확인')+'  ·  종료 후 자원 정리는 별도 확인이 필요합니다.';
  timeline();
  select(0);
}
function preview(field) {
  const a=MQA.create();
  for(let t=0;t<=(field?6000:600);t+=field?10:1) {
    const Devices=Array.from({length:4},(_,i)=>{
      const pause=i===1&&t>=120&&t<240, stall=i===2&&t>=310&&t<420;
      if(field) {
        if(i===3&&t>3200&&t<3800) return {slot:4,error:'unreachable'};
        const stop=i===1&&t>=1600&&t<2800, off=i===2&&t>4000&&t<5100;
        return {slot:i+1,lessonSince:0,lesson:'com.StoryWing.'+['Solar_System','Solar_System','World_Travel','Jurassic'][i],stopped:stop,state:stop?'STOPPED':'RUNNING',gen:1,
          manager:true,clients:off||stop?0:1,frames:(off?4000:t)*10,age:off?9000:10, battery:90-i*6-Math.floor(t/(115+i*10)),
          batteryTick:t*1000,uptime:t*1000+1,supply:'drain',interactive:!off,idle:off};
      }
      return {DeviceId:String(100+i).padStart(16,'0'),CaptureGeneration:1,StreamState:'RUNNING',
        SourceEncodedFrames:stall?3100:t*10,SourceFrameAgeMs:stall?12000:0,SourceAdvanced:!stall,
        PlayerSessionGeneration:i===1&&t>=240?2:1,ReceiveBlocked:pause,ProductTileCreated:true,
        VideoViewConnected:true,VideoViewVisible:true,VideoViewWidth:340,VideoViewHeight:180,
        IsPlaying:true,IsFrozen:i===3&&t>90&&t<146,HasVideoOutputEvidence:!(i===1&&t<245&&t>=240)};
    });
    a.append(field ? {Format:'MQ-Field-1',Run:'1111111111111111',Interval:10,Seconds:t,Devices} :
      {ManagerPid:1,Mode:'ProductTile',ProductTileStage:'Video',CapturedAtUtc:new Date(1700000000000+t*1000).toISOString(),
        IsolationSeconds:t,DispatcherDelayMs:6,PendingRecoveries:0,Devices});
  }
  show(a.result(),true);
}
$('open').onclick=()=>$('input').click();
$('videoDemo').onclick=()=>preview(false);
$('fieldDemo').onclick=()=>preview(true);
$('prev').onclick=()=>{page--;rows();};
$('next').onclick=()=>{page++;rows();};
$('input').onchange=async e=>{
  const file=e.target.files[0];
  if(!file) return;
  $('error').hidden=true;
  $('dash').hidden=true;
  data=report=lookup=null;
  $('loadRegistry').disabled=true;
  $('unlink').hidden=true;
  $('matched').textContent=$('saveInfo').textContent=$('asset').textContent='';
  const buttons=['open','videoDemo','fieldDemo'];
  for(const id of buttons) { $(id).disabled=true; $(id).classList.remove('active'); }
  $('save').disabled=true;
  $('label').className='';
  try {
    show(await MQA.parse(file,p=>{$('label').textContent='분석 중 '+p+'%';}));
  } catch(err) {
    $('label').textContent='분석 중단';
    $('error').hidden=false;
    $('error').textContent=err.message;
  } finally {
    for(const id of buttons) $(id).disabled=false;
    e.target.value='';
  }
};
$('save').onclick=()=>{
  if(!data) return;
  refreshLabels();
  const url=URL.createObjectURL(new Blob([JSON.stringify(report,null,2)],{type:'application/json'}));
  const a=el('a');
  a.href=url;
  a.download='MQ-'+(example?'DEMO-':'')+(data.field?'field':'video')+'-summary.json';
  a.download=a.download.replace('.json',report.identifiersIncluded?'-internal.json':'-shared.json');
  document.body.append(a);
  a.click();
  a.remove();
  $('saveInfo').textContent='저장을 요청했습니다. 다운로드 목록에서 확인하세요. 파일이 없으면 Edge 또는 Chrome으로 열거나 export.cjs를 사용하세요.';
  setTimeout(()=>URL.revokeObjectURL(url),60000);
};
let redraw;
window.addEventListener('resize',()=>{
  clearTimeout(redraw);
  redraw=setTimeout(()=>{if(data) {
    const old=page, point=$('point').value;
    timeline();
    select(selected);
    page=old;
    rows();
    if(data.field) { $('point').value=point; plotSignals(); }
  }},100);
});
preview(false);
