# HF31S Night restart

## 판정

`NIGHT_RUNNING`. 기존 실행은 완료하지 않고 재합산하지 않는다. 새 실행 `mq.hf31s.night.restart-20261228-234846`이 43,200초 6구간을 처음부터 시작했다.

## 이전 시험 종료

- 기존 runner PID 44156과 child 14224는 종료돼 있었고 PID 재사용 충돌이 없었다.
- 4대 첫 구간에서 618초에 Manager exit code 0로 종료됐다. progress는 `BLOCKED_OR_FAILED`, videoSeconds 0이다.
- 종료 시 4대는 IsPlaying true, RTSP client 1, PendingRecoveries 0, Displayed 10,318~10,393, LostPictures 0이었다.
- 현재 Manager `--mq-test-exit-after-ms 3660000`과 불일치하므로 정상 timer 종료가 아니다. AC standby=0, 해당 구간 power event/예외 증거도 없어 원인은 미확인이다.

## 도구

- R4.3.12 공식 Gyan Dev essentials 9.1 pair를 `F:\MQ4312-Tools\ffmpeg-9.1\...\bin`에서 복구했다.
- ZIP SHA `B9BBBB3ACECE000CBEEC994F856649354E52C773807841E78908374B24D658FD`
- ffmpeg SHA `ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07`
- ffprobe SHA `DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08`
- libx264 320×180 12-frame H264 encode → ffprobe → decode PASS.

## Runner 보완

- 신규 외부 `Night31S.py` SHA `747E62473141AB1E652292C6FCBD21A66DFED43717FD139AEF8580B1FCB7DC38`
- 15초 `mid-samples.jsonl`에 익명 slot, Displayed delta, measured FPS, RTSP, IsPlaying/Frozen, LostPictures, VideoEvidenceAge를 기록한다.
- `resources.jsonl`에 CPU, working set, private bytes, handles, threads를 기록한다. GPU sampler는 지원 구현이 없어 `Unknown`.
- `progress.json` heartbeat와 실제 video sample을 분리한다.
- 시험 중에만 `SetThreadExecutionState(SYSTEM_REQUIRED|AWAYMODE_REQUIRED)`를 요청하고 finally에서 해제한다.
- 실패/완료 시 sanitized ZIP을 만들고 `testzip`과 필수 progress 파일을 검사한다.

## 현재 실행

- 출력: `C:\Users\PC\Downloads\MQ-HF31S-NIGHT-20261228-234846`
- Python runner PID 8904, IntegrationTests child PID 44020, current Manager PID 18028.
- 시작 2026-12-28 23:48:46 KST, state `RUNNING`.
- smoke 1대 60초, 2 checkpoints, endMinPictures 1301 PASS.
- 첫 정규 구간 4대/3600초는 실행 중이다.
- 209초 표본: Displayed delta 316/327/314/323, measured FPS 21.07/21.80/20.93/21.53.
- LostPictures 0/0/0/6, RTSP client 1, IsPlaying true, IsFrozen false, pending 0.
- Manager working/private/handles/threads: 357,355,520 / 355,356,672 bytes / 2,256 / 207.
- 예상 최조 종료 2026-12-29 11:49:47 KST, 추정 종료 11:57:47.

## 미확인/미완료

- 12시간 43,200초는 미완료. 현재 결과는 `NIGHT_RUNNING`이다.
- 이전 618초 exit code 0 원인은 확정되지 않았다. 새 실행에서 반복 시 첫 구간을 즉시 중단·증거 보존하고 재분석한다.
- GPU는 Unknown.
- Quest, ADB, sensor, physical sleep, APK는 NOT_RUN.

## Git

- Manager HEAD `854305a402fd5ace2c75bf93a344895279488df0`
- Agent HEAD `015cff7622244c4b58ab514e42d5ab90921bd437`
- working tree clean. 이번 재시작은 외부 runner만 생성했다.

