# HF31S exit diagnostics and guarded preflight

## 판정

`PRECHECK_RUNNING`. 새 60분 4대 종료 원인 검증이 실행 중이며, 통과 후 같은 runner가 43,200초 12시간 본시험으로 자동 이어간다. 기존 618초/956초/1,341초 실패는 합산하지 않았다.

## 기존 종료

- R1: 4대 구간 618초, Manager exit code 0, videoSeconds 0.
- R2: 956초, code 0, videoSeconds 0.
- R3 detached: 1,341초, code 0, 마지막 mid-evidence에서 4대 모두 IsPlaying true, pending 0, Displayed 18,481~18,967 증가.
- 사용자 확인으로, 이전 Copilot 응답 후 열린 시험 Manager 창을 직접 닫은 사례가 우선 원인 후보다. 기존 binary에는 이 원인을 기록하는 test-mode 진단이 없어 과거 run에서 직접 증명하지는 못한다.
- 세 run 모두 Manager `--mq-test-exit-after-ms 3660000`이 실제 전달됐고 618/956/1341초는 이 정상 timer와 일치하지 않는다. AC standby=0과 이벤트 증거로 idle sleep도 확정하지 않았다.
- IntegrationTests는 Manager 종료를 먼저 감지한 뒤 code1 실패한다. `IntegrationTests finally`의 정리 kill은 Manager 종료 원인이 아니라 후속 결과다.

## 구현

- `TestExitDiagnostics.cs`: test-mode `exit-diagnostics.jsonl`에 process start, exit schedule, MainWindow Closing/Closed, Application Exit/SessionEnding/ProcessExit, auto-exit timer, unhandled exception을 기록한다.
- `IntegrationTestRuntime`: `NightTestTitle`과 `MarkExpectedTestClose`/`ConsumeExpectedTestClose`를 추가했다.
- `MainWindow.Window_Closing`: 사용자 X/Alt+F4일 때 진행 중 경고를 표시하고 기본값 `시험 계속하기`로 유지한다. 사용자가 명시적으로 종료를 선택하는 경로는 유지한다.
- `App.xaml.cs`: IntegrationTests의 정상 auto-close timer에는 expected-close flag를 먼저 기록해 사용자 확인창을 띄우지 않는다.
- `LocalVideoIntegrationScenario`: `--mq-test-night-title`을 child Manager에 전달한다.
- `Night31S.py`: 15초 mid-sample, SetThreadExecutionState, child PID/command, status, sanitized ZIP, 60분 diagnostic-preflight 자동 이어가기.

## 최신 실행

- 출력: `C:\Users\PC\Downloads\MQ-HF31S-DIAG-20261229-0049`
- runId: `mq.hf31s.night.restart-MQ-HF31S-DIAG-20261229-0049`
- runner PID 44224, child PID 11228, Manager PID 28560
- smoke 1대 60초: 2 checkpoints, endMinPictures 1262 PASS.
- 현재 60분 진단 4대/3600초는 RUNNING.
- 29초 표본: Displayed delta 326/320/334/319, measured FPS 21.73/21.33/22.27/21.27, pending 0.
- `exit-diagnostics.jsonl`에 `process-start`, `exitAfterMs=3660000`, scheduled UTC가 생성됐다.
- 이전 detached `CREATE_BREAKAWAY_FROM_JOB`은 WinError 5라 사용하지 않았고, tool detach 실행을 사용한다.

## FPS

640×360/12fps는 입력 프로필이다. Displayed delta는 VLC presentation 재생/중복 표시 카운터라 18~22fps로 관측된다. 본 결과를 인코딩 18~22fps로 해석하지 않는다. 인코딩/디코딩/Displayed/TimeChanged는 분리 기록한다.

## 미실행/위험

- 60분 diagnostic과 12시간 본시험은 아직 미완료다.
- GPU Unknown.
- Quest, ADB, sensor, physical sleep은 NOT_RUN.
- prior 3회 종료의 사용자 close 로그는 당시에 진단 기능이 없어 직접 증명하지 못한다.

