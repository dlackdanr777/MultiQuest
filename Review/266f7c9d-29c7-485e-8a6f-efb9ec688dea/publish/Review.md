# MQ-08 HF31F 수업 준비 및 CPU 측정

- 대표님 전달용 폴더: `C:\Users\PC\Desktop\MQ20-Field-HF31F-f6aee0f1`
- 실행 EXE: `C:\Users\PC\Desktop\MQ20-Field-HF31F-f6aee0f1\MultiQuest-Management.exe`
- 자동 기록 만료 KST: `2026-12-29 13:28:30`
- Watch31E: 기존 HF31E 5개 파일과 해시 동일, `MQWatch.exe` SHA-256 `1A897919AD1B082A33CAE3C91B770F75155AAA40EFC2D71A0EB1067B4EBC8530`
- 자동 ZIP: `C:\Users\PC\Downloads\MultiQuest-Test-MQ-20261228-132913-7bac5c88.zip` — 87 sample, 0 drop, JSON 오류 0
- 남은 위험: 20대 Quest 실기 안정성은 `NOT_RUN`

- 기준: 로컬 HEAD `b088fc84f42a70641c1e5fd006417e3c8927c952`, upstream/요청 기준 `ebdf6ed5351729456e4e8e53165a8c5dfc74136a`보다 1커밋 뒤이며 차이는 Review 1개뿐이다. 제품 소스 diff는 0이어서 pull 없이 현재 HEAD에 적용했다.
- 패키지: `Apply.py`, `hashes.json`, `HF31F.patch` 3개 SHA가 모두 일치하고 5/5 post/reverse 검증 후 적용했다. 기존 4파일은 `F:\MQ-HF31F-Results\266f7c9d-29c7-485e-8a6f-efb9ec688dea\HF31E-Source-Backup`에 보존했다.
- 독립 보완: 패키지가 `CapacityClick31F`에서 창만 열고 재측정을 시작하지 않는 문제와 기존 `_priorAt31` 필드 삭제로 `CS0103` 3건을 내는 문제를 발견했다. 클릭에서 `Measure31F` 1회 호출을 추가하고 `_priorAt31` 필드를 복원했다.
- 빌드: 첫 build는 패키지 `_priorAt31` 결손으로 실패했고 수정 후 `--no-incremental` 외부 artifacts Release는 오류 0/경고 642로 성공했다. libvlc x86/x64/arm64과 plugin 962개가 출력됐다.

## 실제 WPF

- 시작 안내는 단일 창에서 가운데 정렬, 충분한 공백, 하단 `다시 측정`/`확인`을 보여줬다. 결과는 `미러링 예상 최대 21대`, PC 전체 23%/Manager 3%, PC 21/통신 30, 유선 1000Mbps·임시였다.
- 초기 프로필 툴팁은 `초기 측정 미완료 · 초기 2.5초 초과`였다. 별도 측정 PC CPU 23%와 다른 시점의 작업 관리자 CPU가 같다는 근거는 없으므로 CPU 87%와 원인 관계를 단정하지 않았다.
- 상단 상태 클릭은 1회 새 측정 창을 열었다. 두 번째 5구간 결과는 PC 14%/Manager 2%, 연결 2대가 절전/영상 대기라 PC/통신 기준과 최대 대수가 의도대로 보류됐다. 중복 창은 0개였다.
- 자동 기록 LIVE는 samples/watch 72→76/71→75로 증가했고 정상 창 종료 후 ZIP을 생성했다. `automatic=true`, `window_closed`, 87 sample/0 drop, capacity 81행, pass 1/2/3/4, 필수 `pass/at/cpu/managerCpu/network/error` 누락 0이다.
- 마지막 capacity는 CPU 15.2788%, Manager 0.5764%, 유선 1000Mbps·Quest 경로, error `절전 또는 영상 대기 · 대수 추정 보류`, pc/net/total null이다. 5fps 진행과 10fps 목표를 혼동하지 않았다.

## 산출물

- EXE SHA-256: `005B4CE9A56790C9D1C0D64646F23B6AA07BF418F5E37E48084710EA4D9DC8C8`
- DLL SHA-256: `733AAEDA504BC00493678E800D6F17F9B95FF57BAF5373DB71167CCE84B6D07B`
- 자동 ZIP SHA-256: `17A26739BF73D7EF775FE2BD6D59481D7725C5D4D5CF8BB4FEEA174E49E912E6`
- 외부 Release artifacts: `F:\MQ-HF31F-Results\266f7c9d-29c7-485e-8a6f-efb9ec688dea\artifacts\bin\MultiQuest-Management\release`
- stage, commit, Push, PR, Agent/APK/ADB/Quest/방화벽/권한/설치/배포는 실행하지 않았다. 강제 종료 실험도 실행하지 않았다.
- 실제 모델, 노력 수준, 비용은 세션에서 노출되지 않아 Unknown/null이다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T043302403Z-96519d7a-c802-4a1a-89b6-dd8ec9e50a8a.json`
