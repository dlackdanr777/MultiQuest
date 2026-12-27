# MQ-08 R4.3.6 최종 검토

- correlation_id: `0bb9ddc1-7660-4e7b-bdc6-3bf1f4c8b8f5`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- Manager: `F:\MultiQuest\MultiQuest`, `HTTP_Test`
- 적용 전 HEAD: `64257e895f05c82a61097c7679ab59217a3f92ab`
- upstream/요구 기준: `3322b8c4cb333a48cc1eca2849631f282a962626`
- Agent: `main` `df2204054778271ace3eb98f6fd8e03e43378ba2`, 변경 없음
- 판정: 로컬 검증 `COMPLETE`; 실기기/FieldLab `NOT_RUN`

## 적용

- ZIP SHA-256 `e654256712041d7ca09fee99d4b78368123958d7be119d3755b235dc29c0b584`와 `sha256.txt` 7개 항목을 모두 확인했다.
- PowerShell 스크립트 정책·전역 설정·실행 중 Manager/ADB 프로세스는 변경하지 않았다.
- 로컬 HEAD는 upstream보다 1커밋 뒤였지만 대상 4경로의 CP949/CRLF/LF 원본 해시가 manifest preimage와 모두 일치했다. `git apply --check --whitespace=error`와 적용, `git diff --check`, reverse check가 통과했다.
- postimage 4개가 manifest와 모두 일치했다. pull, checkout, reset, stash, stage, commit, Push, PR, 배포는 수행하지 않았다.
- `RtspTileViewModel.cs`는 CP949 원본을 텍스트로 다시 저장하지 않았고 patch 바이트 적용만 사용했다.

## 영향 검토

- `OutputProgress436`는 누적 bytes/pictures 감소나 Vout 비활성 시 상태를 재기준화하고 revision을 0으로 초기화한다. 오래된 timer는 generation을 확인한 뒤에만 FieldLab 출력에 기록한다.
- 화면 OFF, 어두운 장면, 수신 bytes만 증가, 표시 계수 미지원은 `Receiving436` 또는 Inconclusive 경로로 제한하고 자동 PLAY 재생성 조건을 새로 만들지 않았다.
- 정상 재생기의 수동 새로고침은 Agent fresh output과 PC display revision 최소 2 증가를 요구한다. unavailable counter는 정상 재생 중 restart하지 않고 확인 불가로 반환한다.
- 동일 tile/player reference와 `PlayerSessionGeneration`을 delay 후 다시 확인하므로 manual request 취소, 늦은 응답, 교체, STOP 우선순위와 늦은 completion이 현재 세션을 덮어쓰지 않는다.
- SleepGuard 13대에서 screen-off/sustained/wake 모두 pending recovery 0, player/media 13→13, PLAY/CAPTURE 증가 0으로 확인했다.

## 검증

- Manager Debug/Release: 오류 0개, 기존 경고 642개. 모든 빌드는 임시 artifacts 경로에서 실행했다.
- IdentityTests: `114/114`, R4.3.6 신규 8개 단언 포함.
- PictureChecks: `32/32`. WallChecks: `TARGET 21`, `SCOPE 10`, `WALL 504`.
- Integration: `17/17`.
- RTSP loopback 1대 30초, 13대 30초, 16대 30초: 각각 PASS.
- 13대 SleepGuard 60초: screen-off 10초, sustained 18초, wake 27초 모두 PASS.
- 4초 receiving 경계, display 0, counter reset/decrease, unsupported Vout, stale picture를 직접 판정값으로 실행했다.

## 빌드 위치

- Debug: `TestResults\MQ436\build-0bb9ddc1-7660-4e7b-bdc6-3bf1f4c8b8f5\Manager-Debug`
- Release: `TestResults\MQ436\build-0bb9ddc1-7660-4e7b-bdc6-3bf1f4c8b8f5\Manager-Release`
- Release DLL SHA-256: `7490D7451421207BA4F76B111E1E3C3D0CC3187A16E72DE7920D52F8C5BC6E5B`

## 미검증과 수동 절차

- Node가 PATH에 없어 `Check436.cjs` 10건은 `NOT_RUN`. Node 설치·정책 변경은 하지 않았다.
- 실제 Python 실행 파일이 없어 `test_history.py` 자동 조회는 `NOT_RUN`. 동일 기능의 R4.3.5 로컬 Tracker JSON을 수동 대조했고 이번 R4.3.6 시험은 모두 새로 실행했다.
- Quest, ADB, APK 설치, 방화벽, 관리자 승인, 물리 UI, H264 화질, 125/150% DPI, 12시간 soak은 `NOT_RUN`.
- 승인된 실기 확인은 FieldLab V2.2에서 Enter → 1 → 10 → 3 → 6 → 4 → 5 순으로 수동 진행한다. 메뉴 9번 시스템 창 관찰은 권한·패스스루 확정 근거로 사용하지 않는다.
