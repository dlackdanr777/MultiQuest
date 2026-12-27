# MQ-08 R4.3.9~R4.3.11 통합 검토

- correlation_id: `4bca11ed-9bdb-4692-ab7f-bf514b1f9e0f`
- feature_run_id: `7686abe4-eca9-4a1a-a04e-fb81fee46316`
- Manager: `HTTP_Test` `cf0ea348c96b6940a68615298fbacc8e6f5b9885`
- Agent: `main` `94d4d563862e935716ce8c20cb8de84acbd8e2c7`
- 규칙: `065121e32a8242899b4c145473474b158cd949db`, 공통 v1.14.19 / AI v1.9.20
- 판정: 빌드·legacy 회귀 `COMPLETE`; 441 live HTTP/Poll·실기 `UNVERIFIED`

## 적용

- ZIP SHA-256 `A1CB0431659593B0B5BE488B877888C03B706FC83864D58AE3680895967554AC`, `sha256.txt` 13개 항목과 `Agent.patch`/`Manager.patch` 해시가 모두 일치했다.
- Python 실행 인터프리터가 없어 설치 없이 `git cat-file blob`를 binary Process stream으로 사용했다. 양쪽 HEAD/branch/index/worktree와 R4.3.8 required438 6파일을 확인했다.
- 격리 사본에서 Agent 7경로와 Manager 4경로 모두 적용, LF posthash, reverse, byte exact restore를 확인한 뒤 `Both OK`를 얻었다.
- Agent.patch 후 Manager.patch 순으로 실원본 적용했다. `git diff --check`, reverse check, Agent 7 postimage, Manager 3 postimage가 모두 통과했다.
- `AgentApi.cs` 원본 Git blob `ec6d447b41709efc7a9e5f6aa4fd6d0392734c40`에서 ASCII 7줄만 추가됐다. diff는 `7 0`이며 신규 LF SHA-256은 `670a5c2db178f1ee8e89236dd83021f4ed1c4a677ed3d44ce742b12600dce756`이다.

## 구현 검토

- Agent `Quality441`은 generation-local demand proxy다. 이미지/움직임 벡터는 보존하지 않고 non-key NAL 크기 평균·peak exclusion·2/3회 vote만 사용한다.
- `/command/quality441`은 ID, generation, observed, limit, viewer 타입·범위, ON/RUNNING/manual stop, pause, single subscriber를 거절 경로에서 확인한다. bound target path가 아니면 409이며 3초 stale/18초 lease/6초 re-raise를 제한한다.
- R4.3.8 `WakeQuality438`가 boost/error 중이면 441 계획을 보류한다. 두 정책의 target writer가 438 우선으로 직렬화된다.
- Manager `Poll441`은 5초 주기에서 동일 기기·세대·tile·session, 표시/버퍼/lost/push/write/cpu 신호 2회, viewer/width/count/CPU budget, 2-slot 1.8초 gate, 2초 HTTP와 취소 후 current 대상 재확인을 사용한다.
- `Adaptive441`는 nullable `JsonElement`로 읽고 `enabled/at/v`를 엄격히 판정한다. Manager DTO의 기존 unknown member 정책은 유지된다.

## 검증

- Agent `Quality441Test`: 4/4, 전체 JVM: 168/168.
- Manager Checks: `OK 671`; Debug/Release 오류 0개, 기존 경고 642개.
- Identity 114/114, Picture 32/32, Wall 535/535, Integration 17/17.
- 1대 60초, 13대 SleepGuard 60초, 16대 30초 PASS.
- 1대 공유 전체보기 10회 PASS: baseline/final PLAY 1→1, capture 0→0, players/media 1/0.
- `Poll441`은 기존 Integration에서 `IntegrationTestRuntime.IsEnabled` 때문에 비활성이며, 실제 신규 HTTP/clock/pending/lease/whole-view Poll은 local live trace에서 실행하지 않았다. 별도 `UNVERIFIED`.
- 2대 공유 전체보기 탐색은 10회 중 9회째 player/media가 3/1로 재생성되고 PLAY 증분이 발생했다. 이 시험은 요구 1대 single-HWND 조건과 다르고 Poll441이 비활성이므로 신규 441 원인으로 판정하지 않고 issue로 보존했다.

## A/B와 APK

- B 설정: `MQ_WAKE_QUALITY=true`, `MQ_ADAPTIVE_QUALITY=true`, balanced/full. JVM/Debug/Release 성공.
- A Release: `MQ_WAKE_QUALITY=true`, `MQ_ADAPTIVE_QUALITY=false`, balanced/full. Release 성공.
- A Release SHA-256: `6E9DF6B1FA3442D6513D2A242C9000E393B55E6AC8CF748AC74CF5737AE62ED8`.
- B Release SHA-256: `671DE314A734B4A674F2967B0C62EF827E3580D8050C8843D6F1518B503E8C22`.
- B Debug SHA-256: `65D615406C123708271AF85759BCF1201A9F0B9DFA93D98989AB527F46D2CCB0`.
- A/B 공통 package `tdg.MultiquestAgent`, v51/0.1.50, ARM64, `lib/arm64-v8a/libadb.so` 1개, 동일 signer SHA-256 `b25294f0154145e7f1df9c0997864c1b18940439f4d9bcb23d84a25ab7b37cb4`.
- A Release: `F:\MultiQuest\MultiQuest\TestResults\MQ4311\A\MultiquestAgent-A-adaptive-false-wake-true-release.apk`
- B Release: `F:\MultiQuest\MultiQuest\TestResults\MQ4311\B\MultiquestAgent-B-adaptive-true-wake-true-release.apk`
- B Debug: `F:\MultiQuest\MultiQuest\TestResults\MQ4311\B\MultiquestAgent-B-adaptive-true-wake-true-debug.apk`
- Manager Release DLL SHA-256 `4A41E6969A77238104C03B0AAB4DB8408880A2AE9EDBF7B46AA603E45BA54A4F`, 위치 `F:\MultiQuest\MultiQuest\TestResults\MQ4311\Manager\build\Manager-Release`.

## 미검증

- Node가 PATH에 없어 `FieldCheck.cjs`는 `NOT_RUN`.
- 441 live HTTP/Poll/clock/lease, 2 subscriber, wrong ID/409, OFF·STOP·409·restore, 10회 2대 shared-mirror는 제품 end-to-end 증거가 아니다.
- 실제 Quest FieldLab 5/10/3/4 A/B, 40초 검은 화면, PIP, 화질/bitrate/배터리/CPU/열, 16대 실기 부하는 `UNVERIFIED`.
- ADB 설치, 실제 기기 조작, 권한, 방화벽, 장시간 시험, stage/commit/Push/PR/배포는 수행하지 않았다.
