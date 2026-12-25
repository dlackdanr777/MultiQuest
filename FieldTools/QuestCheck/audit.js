/* Receive-isolation v61de1cc2 and MQ-Field-1. No network, DOM or input string rendering. */
(function (root) {
  'use strict';
  const ok = n => Number.isSafeInteger(n) && n >= 0;
  const finite = n => Number.isFinite(n) && n >= 0;
  const flag = v => v === true || v === false;
  const norm = d => typeof d === 'string' ? d.trim().toUpperCase() : '';
  const idOK = id => /^[A-F0-9]{16}$/.test(id) && !['0000000000000000', 'B2097CDCF576C50C'].includes(id);
  const clock = n => [Math.floor(n / 3600), Math.floor(n / 60) % 60, Math.floor(n) % 60]
    .map(k => String(k).padStart(2,'0')).join(':');
  const names = {
    output:'원본 증가 · PC 출력 근거', source:'원본 프레임 증가', init:'표본 확인 중',
    blocked:'PC 수신 중지', stopped:'명시적 중지', stalled:'원본 증가 미확인',
    player:'PC 표시 확인 필요', inactive:'송출 비활성', missing:'기록 공백',
    response:'응답 확인 실패', identity:'기기 불일치', unknown:'근거 부족'
  };
  function guard(condition, reason) { if (!condition) throw new Error(reason); }
  function slot(key, field, i) {
    return {name:(field?'Q':'D') + String(field?key:i).padStart(2,'0'), segments:[], seconds:{},
      framesAt:null, firstGood:null, lastGood:null, changes:0, playerChanges:0, retries:0,
      advances:0, previous:null, sleeping:0, powerKnown:0, lastPower:null, wake:null,
      wakeDelays:[], restore:[], longestGap:0, battery:[], signals:[], reasons:new Set(), stopConflict:0};
  }
  function span(d, state, from, to) {
    if (to <= from) return;
    const last = d.segments.at(-1);
    if (last && last.state === state && last.to === from) last.to = to;
    else d.segments.push({state, from, to});
    d.seconds[state] = (d.seconds[state] || 0) + to - from;
    if (state === 'missing') {
      d.longestGap = Math.max(d.longestGap, d.segments.at(-1).to - d.segments.at(-1).from);
      d.reasons.add('기록 공백');
    }
  }
  function invalidate(d) {
    d.previous = d.framesAt = d.lastPower = d.wake = d.resuming = null;
    d.lastState = 'missing';
  }
  function power(row, field) {
    if (!field && (row.PowerSampleValid !== true || !finite(row.PowerSampleAgeMs) ||
      row.PowerSampleAgeMs > 30000)) return null;
    const on = field ? row.interactive : row.Interactive, idle = field ? row.idle : row.DeviceIdle;
    return flag(on) && flag(idle) ? on && !idle : null;
  }
  function battery(d, row, t) {
    const prev = d.battery.at(-1);
    if (row.supply !== 'drain') d.reasons.add(row.supply === 'charge'?'충전 구간':'전원 공급 미확인');
    if (!ok(row.battery) || row.battery > 100 || !ok(row.batteryTick) || !ok(row.uptime) ||
      row.uptime - row.batteryTick < -1000 || row.uptime - row.batteryTick > 30000) {
      d.reasons.add('배터리 표본 무효');
      return;
    }
    if (prev) {
      if (prev.tick >= row.batteryTick || prev.boot >= row.uptime) d.reasons.add('표본 중복 또는 기기 재시작');
      if (row.battery > prev.level) d.reasons.add('잔량 상승');
    }
    d.battery.push({t, level:row.battery, tick:row.batteryTick, boot:row.uptime});
  }
  function sample(d, r, t, field) {
    if (!r || (field && Object.hasOwn(r,'error'))) {
      invalidate(d);
      if (field) d.reasons.add('응답 누락');
      return !r ? 'missing' : r.error === 'identity' ? 'identity' : 'response';
    }
    if (field) {
      battery(d,r,t);
      if (d.previous && ok(d.previous.uptime) && ok(r.uptime) && r.uptime < d.previous.uptime)
        invalidate(d);
    }
    const active = power(r,field);
    if (active !== null) {
      d.powerKnown++;
      if (!active) d.sleeping++;
      if (d.lastPower === false && active) d.wake = t;
    }
    if (active !== true) d.wake = null;
    d.lastPower = active;
    const prev = d.previous;
    const cur = field ? {uptime:r.uptime,gen:r.gen, count:r.frames, age:r.age, state:r.state} :
      {gen:r.CaptureGeneration, count:r.SourceEncodedFrames, age:r.SourceFrameAgeMs, state:r.StreamState,
       player:r.PlayerSessionGeneration, recover:r.RecoveryActive};
    if (prev && ok(cur.gen) && ok(prev.gen) && cur.gen !== prev.gen) d.changes++;
    if (prev && ok(prev.player) && ok(cur.player) && cur.player !== prev.player) d.playerChanges++;
    if (cur.recover === true && prev?.recover !== true) d.retries++;
    d.previous = cur;
    const running = cur.state === 'RUNNING', same = prev && prev.state === 'RUNNING' && running &&
      ok(cur.gen) && cur.gen > 0 && cur.gen === prev.gen && ok(cur.count) && ok(prev.count) &&
      cur.count >= prev.count;
    if (!same) d.framesAt = null;
    const advanced = same && cur.count > prev.count;
    if (field && r.stopped === true) {
      if (advanced && prev.stopped) d.stopConflict++;
      cur.stopped = true;
      d.framesAt = null;
      return 'stopped';
    }
    if (prev?.stopped && running) { d.baseline=t; return 'init'; }
    if (!field && r.ReceiveBlocked === true) {
      d.framesAt = null;
      d.baseline = t;
      return 'blocked';
    }
    if (!running) return cur.state && ['IDLE','STOPPED','STOPPING','ERROR'].includes(cur.state)
      ? 'inactive' : cur.state === 'STARTING' ? 'init' : 'unknown';
    if (!ok(cur.gen) || cur.gen === 0 || !ok(cur.count) || !finite(cur.age)) return 'unknown';
    if (cur.age > 8000) { d.framesAt = null; return 'stalled'; }
    if (advanced) {
      d.framesAt = t;
      d.advances++;
    }
    if (!same) { d.baseline = t; return 'init'; }
    if (field && !advanced) return 'stalled';
    if (!field) {
      if (!flag(r.SourceAdvanced) || r.ReceiveBlocked !== false) return 'unknown';
      if (d.framesAt === null) return t - d.baseline < 8 ? 'init' : 'stalled';
      if (!r.SourceAdvanced || t - d.framesAt > 8) return 'stalled';
      const flags = [r.HasVideoOutputEvidence,r.ProductTileCreated,r.VideoViewConnected,r.VideoViewVisible,r.IsPlaying,r.IsFrozen];
      if (!flags.every(flag) || !finite(r.VideoViewWidth) || !finite(r.VideoViewHeight)) return 'unknown';
      if (!r.HasVideoOutputEvidence || !r.ProductTileCreated || !r.VideoViewConnected || !r.VideoViewVisible ||
          !r.IsPlaying || r.IsFrozen || !r.VideoViewWidth || !r.VideoViewHeight) return 'player';
    }
    if (d.wake !== null) { d.wakeDelays.push(t - d.wake); d.wake = null; }
    d.firstGood ??= t;
    d.lastGood = t;
    return field ? 'source' : 'output';
  }

  // Slot order is the first observed order, never a guessed manifest A/B role.
  function create() {
    const slots = new Map();
    let started = null, last = null, field, run, step, count = 0, maxDelay = null, lifetime = null;
    let anchor = null, iso = 0, totalSlots = 0, maxPending = null;
    function append(row) {
      guard(row && typeof row === 'object' && Array.isArray(row.Devices) && row.Devices.length <= 32,
        '기기 목록 형식을 확인해 주세요.');
      const f = row.Format === 'MQ-Field-1';
      const tag = f ? row.Run : row.ManagerPid;
      if (f) {
        guard(typeof tag === 'string' && /^[a-f0-9]{16}$/i.test(tag) && row.Interval === 10 &&
          row.Devices.length > 0 && row.Devices.length <= 16, '현장 기록 형식 오류');
      } else {
        guard(row.Mode === 'ProductTile' && row.ProductTileStage === 'Video' && ok(tag) && tag > 0 &&
          typeof row.CapturedAtUtc === 'string' && /Z$/.test(row.CapturedAtUtc) && finite(row.IsolationSeconds),
          'ProductTile / Video 전용입니다. Probe와 요약 파일은 사용할 수 없습니다.');
      }
      const raw = f ? row.Seconds : Date.parse(row.CapturedAtUtc) / 1000;
      guard(finite(raw), '시간 형식 오류');
      if (started === null) {
        started = raw;
        field = f;
        run = tag;
        step = f ? row.Interval : 1;
        totalSlots = row.Devices.length;
      }
      guard(field === f && tag === run && (!field || totalSlots === row.Devices.length),
        '실행 ID, Manager PID 또는 현장 대상 수가 변경됐습니다. 파일을 분리하세요.');
      const t = Math.round((raw - started)*1000)/1000;
      guard(last === null || t > last, '시간이 역행하거나 행이 중복되었습니다.');
      guard(t <= 86400 && ++count <= (field ? 10000 : 100000), '하루 이내의 단일 실행만 분석합니다.');
      if (!field) {
        guard(row.IsolationSeconds >= iso, '시험 시계가 초기화되었습니다.');
        iso = row.IsolationSeconds;
        if (iso > 0 && anchor === null) anchor = t - iso;
        if (finite(row.DispatcherDelayMs)) maxDelay = Math.max(maxDelay ?? 0, row.DispatcherDelayMs);
        if (ok(row.PendingRecoveries)) maxPending = Math.max(maxPending ?? 0, row.PendingRecoveries);
        const x = row.RtspLifetime;
        lifetime = null;
        if (x) {
          const groups = ['Tiles','Players','Media'];
          if (groups.every(g => ok(x['Created'+g]) && ok(x['Disposed'+g])))
            lifetime = groups.map(g => x['Created'+g] - x['Disposed'+g]);
        }
      }
      const map = new Map();
      for (const r of row.Devices) {
        guard(r && typeof r === 'object', '잘못된 기기 표본');
        const key = field ? r.slot : norm(r.DeviceId);
        guard(field ? ok(key) && key >= 1 && key <= totalSlots : idOK(key),
          '유효하지 않은 기기 식별자입니다. 임의 병합을 중단했습니다.');
        guard(!map.has(key), '동일한 기기가 한 시점에 두 번 기록됐습니다.');
        map.set(key, r);
        if (!slots.has(key)) {
          guard(slots.size < 32, '기기 32대 초과');
          const d = slot(key,field,slots.size + 1);
          slots.set(key,d);
          span(d,'missing',0,t);
        }
      }
      for (const [key,d] of slots) {
        if (last !== null && d.lastState) {
          if (t - last > step * (field ? 1.6 : 4)) {
            span(d,d.lastState,last,last + step);
            span(d,'missing',last + step,t);
            invalidate(d);
          } else span(d,d.lastState,last,t);
        }
        if (field) {
          const r = map.get(key);
          const valid = r && !Object.hasOwn(r,'error');
          // Only store normalized values. Never retain the raw status object.
          d.signals.push({t, screen:valid ? power(r,true) : null,
            manager:valid && flag(r.manager) ? r.manager : null,
            clients:valid && ok(r.clients) ? r.clients : null,
            stopped:valid && flag(r.stopped) ? r.stopped : null});
        }
        if (!d.previous || d.previous.state !== 'RUNNING') d.baseline = t;
        const state = sample(d,map.get(key),t,field);
        if (d.lastState === 'blocked' && state !== 'blocked' && state !== 'missing') d.resuming = t;
        if (state === 'blocked') d.resuming = null;
        if (state === 'output' && d.resuming != null) {
          d.restore.push({from:d.resuming, seconds:t-d.resuming});
          d.resuming = null;
        }
        d.lastState = state;
        if (field && raw >= 6000 && !d.windowReasons)
          d.windowReasons = Array.from(d.reasons);
      }
      last = t;
    }
    function result() {
      guard(count >= 2 && slots.size, '유효한 두 시점 이상의 기기 기록이 필요합니다.');
      const devices = Array.from(slots.values()).map(d => {
        const b = d.battery;
        let delta = null;
        const reasons = new Set(d.windowReasons ?? d.reasons);
        if (field) {
          if (started > 1 || !b.length || b[0].t > 1 || last+started < 6000 || b.at(-1).t+started < 6000) reasons.add('100분 미충족');
          const end = b.find(x=>x.t+started>=6000);
          if (end && (end.t > 6002 || end.t < 5999)) reasons.add('100분 시점 누락');
          if (end && Math.abs((end.boot-b[0].boot)/1000 - end.t)>10)
            reasons.add('기기 경과시간 불일치');
          if (end && !reasons.size) delta = b[0].level - end.level;
        }
        const {previous,framesAt,baseline,wake,lastPower,windowReasons,...view} = d;
        return {...view, delta, reasons:[...reasons], battery:b.map(({t,level})=>({t,level}))};
      });
      return {field, count, duration:last, devices, maxDelay, maxPending, lifetime, anchor, isolation:iso};
    }
    return {append,result};
  }

  async function parse(file, progress = ()=>{}) {
    guard(file.size > 0 && file.size <= 512*1024*1024, '1바이트~512 MiB 파일만 지원합니다.');
    const analysis = create(), decoder = new TextDecoder('utf-8',{fatal:true});
    let partial = '', line = 0;
    function consume(s) {
      if (!s.trim()) return;
      line++;
      guard(s.length <= 1024*1024, '한 행이 너무 깁니다.');
      let row;
      try { row = JSON.parse(s); } catch { throw Error(line+'번째 기록의 JSON이 손상됐습니다.'); }
      try { analysis.append(row); } catch(e) { throw Error(line+'번째 기록 · '+e.message); }
    }
    const stride=256*1024;
    for(let p=0;p<file.size;p+=stride) {
      const chunk=await file.slice(p,p+stride).arrayBuffer();
      const lines=(partial+decoder.decode(chunk,{stream:true})).split('\n');
      partial=lines.pop();
      guard(partial.length <= 1024*1024,'행 구분을 확인해 주세요.');
      lines.forEach(consume);
      progress(Math.min(100,Math.floor((p+stride)*100/file.size)));
    }
    consume(partial+decoder.decode());
    return analysis.result();
  }
  const api = {create,parse,clock,names};
  if (typeof module==='object') module.exports=api;
  else root.MQA = api;
})(globalThis);
