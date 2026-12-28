# MQ-08 HF31K Manager 미러링·기록 회귀

- 전달 루트: `C:\Users\PC\Desktop\MQ-HF31K-20261228-161936`
- 일반 Manager: `C:\Users\PC\Desktop\MQ-HF31K-20261228-161936\NormalManager\MultiQuest-Management.exe`
- 현장 Manager: `C:\Users\PC\Desktop\MQ-HF31K-20261228-161936\FieldManager\MultiQuest-Management.exe`
- 현장 구성: `MQField31K=true`, `MQ-AutoRecord.until` 없음, Watch31E 5개 파일 포함, libvlc plugin 962개.
- 상태: 빌드/정적/loopback PASS, 실제 Recorder 25초 자동 실행과 실기 20대는 `NOT_RUN`.

- 기준: Manager `ecb8c17784d56a8821b50c8b517ef3e5699fca7b`, Agent 기준 `2bcbd49c`이며 두 worktree는 적용 전 clean이었다. HF31I STOP 3경로 `disableUi=false/goHome=false`와 Agent HF31J 상태를 유지했다.
- 기존 기록: Local FieldRuns ZIP 9개, Downloads 결과 ZIP 3개를 읽기 전용 Inspect했다. 15:14~20 ZIP은 0개였고 12:00:43 기록은 samples 0/bad 2다. 기록 시작되지 않은 구간을 소급 생성하지 않았다.
- 적용: Manager 5경로 preflight/post/reverse, 외부 백업, apply, 최종 ALREADY_APPLIED 5 통과. 일반/현장 Release 모두 오류 0/경고 642.
- Recorder: 현장 빌드는 컴파일 조건 `MQ_FIELD_31K`로 항상 automatic=true이고 Loaded에서 started31K가 1회 시작을 막는다. 일반 빌드는 플래그가 없으면 기록 꺼짐 상태다. 수동/자동 모두 검증 ZIP을 Downloads에 게시하고 원본 FieldRuns를 보존한다. 실제 실행은 물리 LAN 격리 없이 금지이므로 NOT_RUN.
- PC-only reopen: `LocalPlayer31KAsync`에 Wake/RestartCapture/LiveSync가 없고, `RecoverPlayerOnlyAsync`의 LiveSync는 `!pcOnly`에서만 실행된다. HardRestart는 기존 PC tile/queue 경로만 사용한다. 직접 중지/paused/세대/ID/IP/controls 조건을 만족하지 않으면 중단한다.
- 관측: `LiveEvidence31K`는 Issue 없음, fresh source, RUNNING, service alive, client>0, Interactive, power recent, no manual pause, Receive436, DarkOutput=false를 요구한다. issue/사용자 신고는 표시 판정에서 제외하지만 화면을 가리지는 않는다.
- loopback 1/10/20: 모두 playing=count/frozen=0/output evidence=count, pending recovery 0, player/media 생성·재생성 0이다. LostPictures는 각각 0/19/28이므로 runner PASS와 손실 0을 혼동하지 않는다.
- Identity/STOP/Power suite: 114/114 통과. Manager 1/10/20 CPU P95 0.69/5.06/7.52%, private max 216/631/1047MiB, handles 1503/3849/6018, threads 82/470/859.
- 실기: 20대 실기, Recorder 25초, PC-only 실제 영상, 직접 중지 재확인, 절전/재OFF/신고 해제는 NOT_RUN이다.

## SHA-256

- Normal EXE: `E0D90AFA9718B9E34775B9A5613776C0C9AC93C64779C13B2A4786207856DA38`
- Normal DLL: `0F88D37A8C8CE11A121BBEB6434D2BBC9113B6E4BDB96DB1184868233B50FDB6`
- Field EXE: `E0D90AFA9718B9E34775B9A5613776C0C9AC93C64779C13B2A4786207856DA38`
- Field DLL: `755D48E731106540116574BD5BD9816057DC2B5E1382DC26666F0B51893C2218`

## 작업 경계

- 기존 로그/ZIP는 읽기 전용이며 수정하지 않았다. Agent/HF31J 실험, 설치, ADB, Quest, 방화벽, stage/commit/Push/PR/배포는 실행하지 않았다.
- 실제 모델, 노력 수준, 비용/전체 시간은 Unknown/null이다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T072446472Z-30270eee-6187-44b1-b743-3e8746820ad4.json`
