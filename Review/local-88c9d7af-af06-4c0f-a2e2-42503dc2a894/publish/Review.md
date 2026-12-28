# MQ-HF31S Release/Debug 야간 준비

## 판정

부분 완료 / `MORNING_READY_NIGHT_BLOCKED`. Release/Debug 아침 전달본, HF31S 소스 적용, Agent compile/JVM, 1/20대 회귀는 완료했다. 야간 12시간 loopback는 필수 `ffprobe.exe` 부재로 시작하지 않았고 완료/성공으로 판정하지 않는다.

## 아침 전달본

- 전체 폴더: `C:\Users\PC\Downloads\MQ-HF31S-READY-20261228-2302`
- Debug EXE: `C:\Users\PC\Downloads\MQ-HF31S-READY-20261228-2302\Debug\MultiQuest-Management.exe`
- Release EXE: `C:\Users\PC\Downloads\MQ-HF31S-READY-20261228-2302\Release\MultiQuest-Management.exe`
- 바로가기: `01-실기테스트-Debug.lnk`, `02-수업용-Release.lnk`
- Release EXE SHA-256: `7370B4BEDBF8D29625BAF5F11C0123DD84E20EB119B3720B0A16C588F7660BB3`
- Release DLL SHA-256: `115454D0659A4C780DA5EF385BDF266D057D53ED4A166B8BCFC5DD54B42D85DE`
- Debug DLL SHA-256: `CD8072FD57700632C115402B3703FAF5AC560FE7F5D5FDB2C55E650F5AC61300`
- Release/Debug 각각 1,345파일, Watch31E 5개, libvlc plugin 포함. Release에 `MQ-AutoRecord.until` 없음.
- Release DLL은 HF31S status를 포함하지만 `실기 테스트` 문자열은 없음. Debug DLL은 HF31S status와 `실기 테스트`가 있음.

## 적용 변경

- Release/Debug 상단의 수업 시작 버튼을 제거하고 HF31S 자동 유지 상태 + Shift/우클릭 중지·재개 메뉴로 교체했다.
- auto31q 상태 reason, holds, wakes, ends, remaining과 Recorder sample을 연결했다.
- Debug 전용 실기 테스트 창에는 벗음 3분, 60/120/180초 알림, 전원/검은 화면/정지/픽셀/패스스루/움직임/절전 기록을 추가했다.
- 앱 종료 결과는 dark custom `ShowStopResult31S`로 접수/확인 필요/실패와 상세 rows를 표시하고 Enter/Esc/닫기를 지원한다.
- `Send31P` semaphore 대기 후 Worker thread에서 `_holds31P/Devices`를 읽던 경합을 독립 검토해 Dispatcher snapshot/reply/busy 갱신으로 보완했다.
- 포트 0은 18080으로 사용하고, endpoint·boot·ID·at 검증을 semaphore 획득 후 Dispatcher에서 다시 확인한다.

## 검증

- 실행 식별: active Manager 0개, stale CIM rows 10개(ThreadCount=0), `MULTIQUEST_TEST_MODE` 없음.
- Apply: Manager 7/7, Agent 2/2 pre/post/reverse, ALREADY_APPLIED.
- CheckLease: 12h/5,400 keep/1,235 due PASS.
- RunPolicy: 1,568 cases + 61 offsets PASS.
- CheckManager: 100 clocks PASS.
- Night judge self-test: PASS, video 0.
- Release/Debug isolated artifacts: 각 0 errors, 644 warnings.
- Identity: 115/115 PASS.
- Integration 1대: 17/17 PASS.
- Integration 20대: 17/17 PASS. STOP/reconnect/IP exchange/stale generation/16-cap 포함.
- Manager exact source fake transport: 1→20대, 24 cycles, 184,000 ms, keep 480, ends 20, late 0 PASS.
- 기존 639 picture stall/reopen 정책은 Integration/Identity에 포함됐고 정상 타일 재시작 guard를 유지했다.

## 야간 본시험

- `F:\MQ-HF31S-Work\night-build` IntegrationTests Release build: 0 errors.
- adjacent Manager EXE/DLL 확인, F: free disk 1,252.57GB, dotnet/ffmpeg 및 libx264 확인.
- `ffprobe.exe`가 PATH와 고정 GOM 경로/Program Files/Downloads에 없어 `Night31R.py` 정식 프로세스는 시작하지 않았다.
- 상태: `C:\Users\PC\Downloads\MQ-HF31S-READY-20261228-2302\Night-BLOCKED-20261228-2330\progress.json`
- state `BLOCKED_PREFLIGHT`, PID null, videoSeconds 0. `03-야간시험-progress.lnk`가 해당 파일을 연다.

## 환경/실패

- 공유 `obj\Release` WPF BAML missing이 계속 다른 파일로 이동해 Release build 2회 실패했다. `--artifacts-path`로 Release/Debug obj를 완전 분리해 해결했다.
- Agent 원본 Debug는 기존 VS Code Gradle `R.jar` lock으로 실패했고 PID를 종료하지 않았다. 동일 HEAD+HF31S 2파일 외부 clone에서 Debug/Release compile + JVM 179/179가 통과했다.
- `ffprobe` 부재는 설치/복사로 우회하지 않았다. 12시간 결과를 합성 PASS 처리하지 않았다.

## 미실행

- UI Recorder 실제 3분, 100/125/150% DPI, physical stop dialog interaction: NOT_RUN.
- Quest, ADB, 운영 LAN, screen sensor, wake/restore, heat: NOT_RUN.
- Agent APK 생성/서명/설치: NOT_RUN.

## Git

- Manager HEAD `6b245dec9030d0efd296f994938ff98bb325d8ea`, Agent HEAD `ccdec8aa35e2e66c7111be22956f3c408d5809af`.
- stage/commit/push/PR/서명 변경/배포 없음.

