# MQ-08 R4.3.7 최종 검토

- correlation_id: `6eed8dce-8608-4760-bfe6-a43c661fa80b`
- feature_run_id: `40de92e4-6542-43d8-a4d5-d6069c7153bc`
- Manager 실제 위치: `F:\MultiQuest\MultiQuest`, `HTTP_Test` `ae8d13f6e340ed30c087865b2348863670d272e9`
- 요청 기준 `52cf7ade5df82e5668e060f23072b7be269aea31`은 현재 브랜치의 부모 계보에 포함되어 있다. 현재 HEAD는 R4.3.6a 한 커밋이 앞서지만 patch 대상 5개 pre/post manifest는 모두 정확히 일치했다.
- Agent: `main` `df2204054778271ace3eb98f6fd8e03e43378ba2`, 변경 없음
- 판정: 로컬 코드/빌드/loopback `COMPLETE`; Quest 실기 `NOT_RUN`

## 적용

- ZIP SHA-256 `C2237B20E8602A25B4CF34FC82B6488635A85F7762E75D2BD64A790F314D0236`.
- `sha256.txt` 6개 항목과 `Manager437.patch` `E093358E052954A6607926EC427B67CCFA907A76A4AA46BC6ED278559EAFB5A3`를 확인했다.
- 5개 manifest preimage, `git apply --check --whitespace=error`, 적용, `git diff --check`, reverse check, 5개 postimage가 모두 통과했다.
- 실제 변경은 `IdentityTests`, `AutoMirrorGate`, `MainWindow.xaml.cs`, `RtspMirrorWindow.xaml.cs` 4파일이다. `MainWindow.Classroom.cs`는 manifest 비교 대상이나 내용 변경은 없다.
- checkout, pull, reset, stash, stage, commit, Push, PR, 배포 및 Agent 변경은 수행하지 않았다.

## 핵심 동작

- `ReserveParked`는 `Ready(now)`를 먼저 확인하므로 전원 미확인, 재절전, 중복 표본, 만료 epoch의 예약을 거부한다.
- 기존 1명 수신자의 wake settling은 5초 `settleUntil`로 일반 retry에만 적용하고, 수신자 0의 parked join은 별도 2초 grace + 2개 ON 전원 표본 후 PC 전용 경로를 연다.
- `TryReserveRestart`가 ParkedJoin에도 `MirrorGuard.Current`를 강제하고, 이후 실행 판정에서 ParkedJoin bypass를 제거했다.
- 30초·2회 예산은 기존 수신자와 parked join에 공유된다. MANUAL_STOP/어두운 scene은 자동 재시작 근거가 아니다.
- LibVLC 초기화 2곳에 `--no-osd`, `--no-snapshot-preview`, `--no-video-title-show`를 적용했다. 실행 로그에서 초기화 옵션 오류는 0건이다.

## 검증

- Manager Debug/Release 오류 0개, 기존 경고 642개. 모든 빌드는 임시 artifacts 경로였다.
- Identity `114/114`, Picture `32/32`, Wall `TARGET 21/SCOPE 10/WALL 504`, Integration `17/17`.
- 1대 정상 loopback 60초 PASS: player/media `1/0`.
- 별도 client 0→1 parked join PASS: PLAY 정확히 1회, capture 0, player session 1.
- 13대 SleepGuard 60초 PASS: OFF/sustained/ON에서 player/media 13→13, 신규 PLAY 13대 모두 0, capture 13대 모두 0, pending recovery 0.
- 16대 30초 PASS: player/media `16/0`.
- 1대 정상과 parked join에서 각각 800×448 진단 PNG 1개를 생성해 총 2회 이상 확인했다. 크기는 7,462/7,278바이트, `.tmp` 잔여 0이다. PNG 경로나 기기 ID는 제품 UI나 외부 기록에 노출하지 않았다.

## 빌드 위치

- Debug: `TestResults\MQ437\build-6eed8dce-8608-4760-bfe6-a43c661fa80b\Manager-Debug`
- Release: `TestResults\MQ437\build-6eed8dce-8608-4760-bfe6-a43c661fa80b\Manager-Release`
- Release DLL SHA-256: `9FA6263D654F01A64A57A9946D4E8163ABBCD5DCDB6787C95DE10017F8E65BAE`
- Release EXE SHA-256: `D56B0F49DE320E002AE2C3475F917E4174867CB29685D70ECCCDB0CF662BD7BF`
- Release 산출물에 `libvlc.dll`과 `libvlccore.dll` win-x64 native 파일이 존재했다.

## 미검증

- Node가 PATH에 없어 `Check437.cjs`는 `NOT_RUN`. Node 설치·정책 변경은 하지 않았다.
- 실제 Quest FieldLab 3/10/4, PIP 물리 표시, 전체보기 전환과 실제 어두운 장면 회귀는 `NOT_RUN`.
- 방화벽 변경, 보안창 클릭, 실제 Manager/ADB/Agent 종료, APK 설치, 장시간 시험은 수행하지 않았다.
- Tracker/Usage 원장과 실제 모델 식별자는 노출되지 않아 비용과 모델은 `Unknown/null`이다.
