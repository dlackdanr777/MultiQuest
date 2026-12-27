# MQ-08 R4.3.6a 최종 검토

- correlation_id: `6e4ffba7-195c-42de-8a14-97aae07a9c08`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- Manager 실제 위치: `F:\MultiQuest\MultiQuest`
- 적용 기준 HEAD: `57b32f8f5d84dabfc399f7c85e411517ebc5f288` (R4.3.6 이후)
- Agent: `main` `df2204054778271ace3eb98f6fd8e03e43378ba2`, 변경 없음
- 판정: 코드/빌드/loopback `COMPLETE`; UIA 실조작 `PARTIAL`; 실기기 `NOT_RUN`

## 적용

- ZIP `sha256.txt` 11개 항목과 `Full.patch` `792f3c5ab659abd8d86716d05b36f1fdf7141647dfc4161c2787bde2483b6c90`, `After436.patch` `f5ea6e3d98b7985a3a5df88209b223288d928fd08a9dee7879303da0c7dc1871`를 확인했다.
- `Full.patch`는 R4.3.6 이전 원본이라 거부됐고, `After436.patch`만 정방향 `--check` 성공했다. 16개 manifest preimage와 신규 사전 부재를 모두 확인한 뒤 한 번만 적용했다.
- 16개 postimage, `git diff --check`, reverse `--check`가 통과했다. CP949 `RtspTileViewModel.cs`는 텍스트 재저장 없이 patch 바이트 적용했다.
- 작업 중 외부 Git 상태가 `d3ec3bfe0aa6a37b6bd4692f842475e659f64e7c`로 HEAD/`origin/HTTP_Test` 동기 갱신됐다. 작성 명령에서는 `commit`, `stage`, `Push`를 실행하지 않았으며, 해당 커밋의 16개 파일과 reverse check가 이 패치 postimage와 일치했다.

## UI와 제거 범위

- 전 저장소에서 `ProfileToggle`, `TxtProfileName`, `TxtAutoMode`, `TxtProfileHint`, `BtnProfile*`, `OpenReceiveOptions` 참조는 0건이다. 내부 `ProfileAutoTimer`와 `QueueAutoProfile436`만 유지됐다.
- 자동 프로파일은 15초 표본, CPU EMA, 세션별 buffering event delta, 15초 미만/Uptime/Receiving/OFF/identity 변경 제외, 2회 Stability·3회 Quality/Balanced 투표를 사용한다.
- `ApplyProfile`은 실행 중 `RtspTile`에 `_nextProfile436`만 기록하고 자연 playback start에서만 적용한다. loopback player/media 생성·해제는 모두 유지됐다.
- Google Drive Preview와 실제 격리 WPF MainWindow를 대조했다. 상단 등록/연결/표시 확인/명령 가능, 콘텐츠 목록, 등록 설정, 기기 도움·찾기, 일괄 실행/종료 계층이 일치했다.
- 1대 loopback에서 MainWindow와 DeviceWindow를 실제 UIA로 관찰했다. DeviceWindow 상단 기기 정보·도움·새로고침·F11, 하단 개별 실행·종료·창 닫기와 PC 표시 상태가 노출됐다.
- CUA로 Main 0대의 콘텐츠 목록 열기/닫기, 기기 찾기, 도움 열기/닫기, 등록 창 열기/닫기를 실행했고, 1대 전체보기를 열어 DeviceWindow/기존 VLC HWND를 확인했다.
- 방화벽 OS 팝업이 이후 포커스를 가져갔고 허용 입력은 거절했다. 취소 입력도 포커스 변경으로 거절되어 F11/Esc, 개별 실행/종료 취소, 10회 창 왕복은 강제하지 않고 `NOT_RUN`으로 남겼다.

## 빌드와 시험

- Manager Debug/Release: 오류 0개, 기존 경고 642개. 모든 빌드는 임시 artifacts 경로였다.
- Identity `114/114` (자동 선택 5 단언 + 출력 8 단언 포함), Picture `32/32`, Wall `TARGET 21/SCOPE 10/WALL 504`, Integration `17/17`.
- 실제 loopback 1대 120초 UI 실행, 13대/16대 30초, 1280×720 30초 모두 PASS.
- 13대 SleepGuard 60초: players/media 13→13, pending recovery 0, 새 PLAY 13대 모두 0, 새 capture 13대 모두 0.
- 각 정상 loopback의 lifetime은 player/media 생성만 있고 해제 0이다: 1대 `1/0`, 13대 `13/0`, 16대 `16/0`, 1280×720 `1/0`.
- `Check436.cjs` 10건은 Node 미설치로 `NOT_RUN`. 820×500 profile은 기존 파서가 지원하지 않아 `NOT_RUN`. DPI 100%는 UIA 화면에서 확인했고 125/150%는 OS 전역 설정 변경을 피했다.

## 빌드 위치

- Debug: `TestResults\MQ436A\build-6e4ffba7-195c-42de-8a14-97aae07a9c08\Manager-Debug`
- Release: `TestResults\MQ436A\build-6e4ffba7-195c-42de-8a14-97aae07a9c08\Manager-Release`
- Release DLL SHA-256: `2BEC6DFED537E24B460A3359912785D94A1EFD626D30B8E1ACDC9F6F50DCB88D`

## 미검증

- F11/Esc, 10회 창 왕복, 개별 실행·종료 기본 아니요, 실제 다른 기기 명령 0 증거는 Windows 방화벽 팝업으로 중단됐다.
- Quest/ADB/APK 설치, 방화벽 허용, 권한, 실기 H264, 125/150% 물리 DPI, 장시간 soak은 `NOT_RUN`.
- Preview의 HTML과 브라우저 모의 상태는 WPF 실행 증거로 재사용하지 않았다. 실제 WPF AX/UI screenshot만 관찰했다.
- Windows 보안 팝업은 허용하지 않았다. 사용자가 필요 시 직접 취소해 원래 방화벽 설정을 유지해야 한다.
