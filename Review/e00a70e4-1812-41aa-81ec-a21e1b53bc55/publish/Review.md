# MQ-08 HF31N 1대 검증판

## 판정

부분 완료 / `READY_FOR_SUPERVISED_ONE_DEVICE`. 빌드, 소스 정책, 1대 mock WPF UI, Recorder ZIP, HTTP 회귀, Agent JVM/APK 검증은 통과했다. Quest 1대 실제 전원 버튼·화면 OFF·근접센서 적용/원복은 설치/기기 명령 금지 조건으로 `NOT_RUN`이다.

## 전달 경로

- 현장용: `C:\Users\PC\Desktop\MQ-HF31N-Field-e00a70e4`
- 일반 Debug/Release·Agent Release: `C:\Users\PC\Desktop\MQ-HF31N-Normal-e00a70e4`
- 현장 EXE: `C:\Users\PC\Desktop\MQ-HF31N-Field-e00a70e4\FieldManager\MultiQuest-Management.exe`
- Lab Debug APK: `C:\Users\PC\Desktop\MQ-HF31N-Field-e00a70e4\MultiquestAgent_debug_v0.1.53-HF31N-LAB.apk`
- 현장 EXE SHA-256: `EAB6B6CD317EBC509FEA0DF09EA8A7E0A05C2BB5ABB63760EF295E3111285B93`
- 현장 DLL SHA-256: `33F8C279268388DE0647F77A7A0B966C33AD473ADD4C8292A6F3A3CF840045A7`
- Lab Debug APK SHA-256: `A7DAEABCADDA02585842BEA71C7A9BFFEBF58F61522FDE04418EFC423BEFC25A`
- 현장 폴더는 `MQ-AutoRecord.until`이 없으며 Watch31E 5파일은 기존 검증본과 모두 동일하다. libvlc 파일 1,262개를 포함한다.

## Manager 변경

- `AutoPulse31N`은 한 등록 기기에서 새 OFF 표본을 감지한 뒤 한 번만 Wake를 예약하고, 서로 다른 ON 표본 두 번으로 재무장한다. 8초 간격, 3분 TTL, 최대 4회, 7초 상태 신선도, 5초 명령 예산을 적용한다.
- 수업 시작 경로는 초기 3초 한 관찰에서만 한 번 Wake를 예약한다. 연결·ID·관리자 연결 증거·전원 표본·수동 공유 중지·고열·대상 변경을 재검증한다.
- 종료·Recorder 저장·창 닫기 때 AutoPulse 취소, 늦은 응답 세션/요청 sequence 검증, Dispatch late callback 차단을 보존한다.
- Recorder sample은 `trial31N`, `phase/reason/elapsed/pause/display/interactive`를 익명 슬롯으로 직렬화한다.
- 독립 검토 보완: `TrialCaption31N`과 Field UI 문구를 `MQ_FIELD_31K`로 제한했다. 일반/Debug DLL에는 HF31N 자동 화면 복귀 문자열 0건, Field DLL에는 요구 문자열 2건만 확인됐다.

## 검증

- Manager kit preflight/post/reverse: 4/4 PASS, 적용 후 `ALREADY_APPLIED 4` 확인.
- Java policy: `1568 cases`, `61 stop offsets` PASS.
- Manager policy: `100 clocks` PASS.
- Analyzer: baseline 1, adverse 750, overlap 60, missing sleep 1 PASS.
- Manager Debug/Release/Field 재빌드: 각각 0 errors, 642 existing warnings.
- Identity final: `115/115` PASS.
- 1대 HTTP Integration: `17/17` PASS. `/command/stop disableUi=false`, wake, reconnect, stale response, identity isolation 포함.
- 실제 Field WPF 1대 mock: PASS. 확인창 기본 포커스 `아니요`; `예` 후 OFF에서 요청 0→1; 동일 OFF에서 1 유지; 수동 우클릭 중지 후 `HF31N · 시험 준비` 복귀.
- 1대 Recorder 정상 저장: 79 samples, drop 0, `auto_pulses=1`, `request_ms=50089`, `screen_ms=null`, `flow_ms=null`, `CHECK_TRIALS`. 펌웨어/화면 흐름 성공으로 판정하지 않았다.
- 2대 실제 WPF mock: 자동 화면 복귀 메뉴 선택 시 “기기 한 대만 등록” 안내로 중단. local-video 2대 자체는 PASS.
- 120초 mock 후 프로세스/포트 잔여 0, 생성 player 1 유지.

## 경계와 미검증

- 실제 Quest 화면 ON, 전원 버튼, 근접센서, 60초 release, 연결 끊김 절전 원복, 고열 종료는 `NOT_RUN`.
- Lab Agent의 `sendBroadcast` 성공은 실제 `Settings` 적용 또는 펌웨어 원복 증거가 아니다.
- 3분 TTL과 4회 상한은 순수 정책에서 검증했으며 3분 물리 시험은 수행하지 않았다.
- HF31N ZIP 원본 `MultiQuest-Test-MQ-20261228-181232-8792bb8b.zip`은 로컬에 없어 historical 재실기 비교는 `Evidence.txt`와 synthetic analyzer만 사용했다.
- Development-Rules 원격 `main`은 read-only 조회 결과 `f433a9cf80ae36b4963e80f726ec91384b426ed6`로 사용자 기준과 일치한다. 자동 pull은 하지 않았다.

## Git

- 기준/현재 Manager HEAD: `8a4318f430768e78c266aa86317b1a5daea5ca84`
- source changes: 4 paths, 신규 1개 포함
- stage/commit/push/PR/원격 반영 없음
- 독립 보완은 package postimage `f300716...` 대비 `MainWindow.ClassroomSession31M.cs`에 1건 추가됐으며 normal UI 차단이 목적이다.

