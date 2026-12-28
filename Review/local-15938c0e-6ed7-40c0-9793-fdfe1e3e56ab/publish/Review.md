# HF31M 수업 시작/종료 검증

## 판정

부분 완료 / UNVERIFIED. HF31M Manager 수업 세션 구현, 일반/현장 Release 빌드, 115개 Identity 정책 시험, 격리 WPF 1대 시작/종료 UI는 통과했다. 30대 loopback는 최초 기준 준비에서 45초 timeout이 발생했고, 실제 Quest wake/원복, 25초 Recorder, 20대 실기는 실행하지 않았다.

## 전달물

- 전체 폴더: `C:\Users\PC\Desktop\MQ-HF31M-20261228-174241`
- 일반 Manager EXE: `C:\Users\PC\Desktop\MQ-HF31M-20261228-174241\Manager-Normal\MultiQuest-Management.exe`
- 현장 Manager EXE: `C:\Users\PC\Desktop\MQ-HF31M-20261228-174241\Manager-Field\MultiQuest-Management.exe`
- 일반 EXE SHA-256: `8957448C8AC0F336D4AB4464D9FED9398681F72C7E6701D7AECA3CB3C1ACA3E1`
- 현장 DLL SHA-256: `228BD88A0319677B48B30B1ECC89A83E7423036BF5217E63DEAC4B73EE5D773E`
- 선생님 절차: `Teacher-Procedure.txt`

## 제품 변경

- `ClassroomSession31M`은 등록 전체 안정 ID, 수업 세션 GUID, 증가 sequence, 90초 lease/expiry, 종료 tombstone, 수동 중지, 열 상태, 무진행, 장치 불일치를 보존한다.
- 화면의 메인 제목줄 아래 `수업 시작`/`수업 종료` 버튼 하나를 둔다. 시작 시 확인 문구를 표시하고 대상 스냅샷을 고정하며, 등록 누락·오프라인도 분모에서 제외하지 않는다.
- Wake는 기존 `AgentApi.WakeScreenDetailedAsync` 한 경로만 쓰고, 대상당 최대 2회, 두 번째는 10초 이후, 동시성 4를 적용한다. 앱 실행/종료, KeepAwake, 센서, 패스스루, RestartCapture, LiveSync 요청은 추가하지 않는다.
- Ready는 `LiveEvidence31K && Wall.Video` 조건만 사용한다. HTTP 200 또는 재생 카운터만으로 성공 판정하지 않는다.
- 수업 종료는 세션을 tombstone 처리하고 취소한다. 공유 직접 중지 경로와 `/command/stop`, `stopAllStoryWing` 계약은 변경하지 않는다.
- Recorder의 각 sample에 익명 슬롯 기반 `classroom31M` 스냅샷만 추가했다. raw Agent ID는 기록하지 않는다.

## 검증

- Manager 일반 Release: PASS, 0 errors.
- Manager 현장 Release `-p:MQField31K=true`: PASS, 0 errors.
- Identity: PASS `115/115`.
- WPF 격리 1대: PASS, `수업 시작` 후 `수업 중 · 영상 1/1대 · 확인 필요 0대`, 종료 후 `수업 시작 전 · 영상 1/1대`, 종료 경로 Agent app stop 0.
- Loopback 1대: PASS, playing 1, live evidence 1, LostPictures 5.
- Loopback 10대: PASS, playing 10, live evidence 10, LostPictures 18.
- Loopback 20대: PASS, playing 20, live evidence 20, LostPictures 15.
- Loopback 30대: FAIL_BOUNDARY, 45초 기준 timeout 1회. 30 players 생성, evidence 11, displayed nonzero 27, LostPictures 224. 재시도하지 않았다.
- 기존 정상/복구/현장 ZIP 3개 Replay read-only: 52/61/87 samples; wake 이벤트 0; 새 파일을 쓰지 않았다.
- 실제 25초 Recorder, 실제 Quest wake/화면 ON, 센서 원복, 20대 실기: NOT_RUN.

## 남은 위험

- 30대가 현재 loopback 45초 준비 기준을 통과하지 못했다. 실제 20대 안정성이나 30대 준비 완료로 확장하면 안 된다.
- 실제 화면 ON, 권한 승인, 전원 버튼, 고열, 서비스 종료, 센서 원복은 기기 없이 판정할 수 없다.
- AgentLab은 Debug 전용 60초 실험이다. `sendBroadcast` 성공은 실제 `Settings` 적용 또는 원복 성공의 증거가 아니다.
- 1/10/20 loopback는 화면 재생과 live evidence가 관찰됐지만 LostPictures가 0은 아니므로 무손실 성공으로 기록하지 않는다.

## Git 상태

- Manager HEAD: `12f5e1a9a5cf653d83ae2670e80f47e88746aeff`
- upstream: `e365f0e5f3295dac2ee5ba09ee76516926509ada`
- stage/commit/push/PR 없음.
- latest source scope: 2개 신규 파일, 5개 기존 파일 수정.

