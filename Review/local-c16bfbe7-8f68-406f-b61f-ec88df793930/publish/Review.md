# MQ-HF31Q 연결 기반 화면 유지

## 판정

부분 완료 / `READY_FOR_ONE_DEVICE_SUPERVISED_TEST`. Manager와 Agent source 적용, no-key 의존 확인, Manager Field Release, Agent Release compile/JVM, 1→20대 fake HTTP, 184초 가상 갱신은 통과했다. 실제 Quest 1대 3분 유지와 종료 후 자연 절전은 `NOT_RUN`이다.

## 실행 경로

- Manager EXE: `C:\Users\PC\Downloads\MQ-HF31Q-READY-20261228-2147\Manager\MultiQuest-Management.exe`
- 바로가기: `C:\Users\PC\Downloads\MQ-HF31Q-READY-20261228-2147\01-MultiQuest-TEST.lnk`
- Agent 실제 수정 경로: `F:\MultiQuest\MultiQuestAgent`
- Android Studio 우선 경로 `E:\AndoridStudio\MultiQuestAgnet`는 존재하지 않았다. fallback Agent main source를 사용했으며, upstream `de02587f9...`보다 로컬 HEAD가 1 commit 뒤인 상태에서 pull 없이 HF31Q 대상 소스 해시를 검증했다.
- 교사 PC 공개키 파일/Windows 키 저장소/CngKey/keystore 주입 의존성은 없다.

## Manager 변경

- 등록 기기가 연결되고 `managerConnectionEvidence=true` 상태 조회가 이어지면 버튼 없이 8초마다 bound `/display31q` keep를 전송한다.
- 대상 ID, Agent boot challenge, Agent elapsed timestamp, Manager session, endpoint/ID/port/temperature/battery/manual-stop/connected conditions를 재검증한다.
- 연결에서 빠지거나 수동 중지·ID 변경·장애·고열·배터리 15% 미만이면 end를 보내고 lease owner를 삭제한다.
- 화면 유지 시작/중지와 앱 STOP·RTSP 재생성은 분리했다. HF31I의 세 경로 `disableUi=false`는 유지됐다.
- Recorder에는 `auto31q` phase를 기록하고 기존 picture stall 정책은 정상 타일 재시작 조건만 유지한다.

## 검증

- HF31Q Manager preflight/post/reverse/apply: 6/6 exact, `ALREADY_APPLIED`.
- CheckLease: simulated 8h, keep 3,600, due 823, expiry/order/owner/peer PASS.
- Java policy: 1,568 cases + 61 stop offsets PASS.
- Manager policy: 100 clocks PASS.
- Manager Field Release: 0 errors, 642 existing warnings.
- Identity: 115/115 PASS. STOP, Power, identity, stale response 포함.
- Integration: 17/17 PASS. CheckStop/Wake/reconnect/IP exchange/stale generation/16-cap 포함.
- 외부 실제 Manager `MainWindow.AutoDisplay31P.cs` fake HTTP: 1→20대 mid-join, 24 cycles, virtual 184,000 ms, keep 480, ends 20, disconnect end 1, late keep 0 PASS.
- Manager/Agent 두 저장소 `git diff --check` PASS.
- ReplayO 기존 3개 ZIP: `79/87/52 samples`, each drops 0, candidate 0. 지시문에 언급된 639 정체 1건 파일은 현재 Downloads 자료에서 확인되지 않았다.

## 독립 검토 보완

- Agent는 Manager status response를 먼저 송신한 뒤 peer evidence를 기록해 첫 `/display31q`가 409될 수 있었다.
- `markManagerRequest/AutoDisplay31P.seen`을 valid status의 `routeRequest` 응답 전으로 이동했다.
- Agent Release compile/JVM 179/179를 재실행해 순서 수정 후 재통과했다.

## 전달 구성

- Manager EXE SHA-256: `0F77309CA6A52D192CFEDDDBA34469C7C4793B016240D4205B06AB0974B534E6`
- Manager DLL SHA-256: `D907CCC058235A883CC377168716BBF87BF7F2AADBB9374BCFD6C2CCAF29B425`
- Watch31E 5개 파일은 기존 검증본과 SHA 일치, libvlc 파일 1,262개, `MQ-AutoRecord.until` 없음.
- `01-MultiQuest-TEST.lnk` target/working directory는 해당 Manager 폴더와 일치.

## 남은 위험 / 미실행

- Quest 1대 화면 ON, 60/120/180초 prox 유지, 전원 버튼 복귀, 정상 절전, Agent 강제 종료 후 원복: NOT_RUN.
- Android Studio JBR 25.0.4에서 `testReleaseUnitTest` report task는 `Type T not present`로 실패했다. JDK 17 no-package compile/test는 통과했다.
- Agent APK는 생성·설치·배포하지 않았다. 기존 서명으로 Android Studio에서 1회 Release APK 빌드가 사용자 몫이다.
- trust는 IP/header/status/registered ID 조건만 사용하므로 학생용 공용망이 아닌 신뢰하는 교실 전용망에서만 사용한다.
- 외부 fake transport 실패 단계의 scratch PID 38420은 Access denied로 종료할 수 없었다. 제품/Gradle/전달 폴더와 무관한 테스트 EXE이며 제품 작업은 완료됐다.

## Git

- Manager 기준/현재 HEAD: `b524f3874b5d6b48212184e7c0388a60919986fc`
- source changes 6 paths, 신규 1.
- stage/commit/push/PR/원격 반영/배포 없음.

