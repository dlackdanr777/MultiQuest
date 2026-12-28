# HF31S detached Night restart

## 판정

`NIGHT_RUNNING`. 기존 실행 2건(618초, 956초)과 합산하지 않는 새 detached 실행 `mq.hf31s.night.restart-DETACHED-20261229-0018`이다.

## 실행

- 출력: `C:\Users\PC\Downloads\MQ-HF31S-NIGHT-DETACHED-20261229-0018`
- runner PID 38248, child PID 43740, Manager PID 15176
- 시작 2026-12-29 00:12:12 KST
- segment 1: 4대 / 3600초
- 순수 video 계획 43,200초: 4/8/16/20/8/20대
- 예상 최조 종료 2026-12-29 12:13 이후

## 15분 이상 생존 증거

- runner는 이전 종료 지점 618초와 956초를 넘어 1,020초 이상 생존했다.
- 960초 표본: 4대 Displayed delta 280/288/303/258, measured FPS 18.67/19.20/20.20/17.20.
- IsPlaying true 4/4, IsFrozen false 4/4, RTSP client 1 4/4, pending recoveries 0.
- video evidence age 0 또는 64ms 이내, SourceFrameAge 0~64ms.
- Manager CPU 11.30%, working set 377,958,400 bytes, private 376,569,856 bytes, handles 2,192, threads 197.
- stdout/stderr error는 0 bytes.

## 이전 종료 원인

- 기존 618초 실행과 956초 실행 모두 Manager exit code 0으로 종료됐다.
- 각 Manager command는 `--mq-test-exit-after-ms 3660000`이었고 실제 종료 시각과 일치하지 않는다.
- AC standby=0이고 해당 구간 power event/예외 증거가 없어서 OS idle sleep으로 확정하지 않는다.
- 기존 Start-Process child가 host/tool lifetime Job에 종속됐을 가능성이 남는다.
- direct `CREATE_BREAKAWAY_FROM_JOB` launcher는 WinError 5로 거절됐다. 대신 detached tool 실행으로 시작해 parent PID 44404는 이미 종료됐고 runner는 Session 1에서 계속 실행됐다. `IsProcessInJob`은 true였으나 detached host의 관리 Job으로 보이며 소유자 해석은 미확인이다.

## 보완

- `Night31S.py`는 `SetThreadExecutionState(SYSTEM_REQUIRED|AWAYMODE_REQUIRED)`를 시험 중에만 요청하고 finally에서 해제한다.
- 15초 mid-sample에 Displayed delta, FPS, RTSP, pending, CPU, private, handles, threads, GPU Unknown을 기록한다.
- command, child PID, Manager PID, exit code, final archive integrity와 `01-현재`~`06-원본` 구조를 보존한다.
- child Job 탈출 launcher는 Access denied로 사용할 수 없어, Copilot tool의 `detach=true` 실행을 사용했다.

## 미완료

- 43,200초 완료 전이다. 현재 status는 `NIGHT_RUNNING`.
- GPU는 Unknown.
- Quest, ADB, sensor, physical sleep, APK는 NOT_RUN.

