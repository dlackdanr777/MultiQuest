# MQ-08 R4.3.5 최종 검토

- correlation_id: `600da587-2b1e-4592-8355-771a4307c406`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- Manager: `F:\MultiQuest\MultiQuest`, `HTTP_Test` `b77c077fe530be4c50c93b27885fc37e1652fffd`
- Agent: `F:\MultiQuest\MultiQuestAgent`, `main` `94da6e0ac50e81e00aeb35eb3b77e4d76e66af3f`
- Tracker: `20261227T110110632Z-a8605d9e-638d-4149-b144-8fa7309da12f.json`
- 판정: 로컬 범위 `COMPLETE`; Quest/ADB/실기기 `NOT_RUN`

## 적용

- R4.3.5 ZIP SHA-256 `671BBC3E41A6382FEFC41CEAD7FD33C1F539D8C5BAD5AB9247D00F1973223FE0`를 확인했다.
- PowerShell 스크립트 정책은 변경하지 않았다. `Apply.ps1` 사전검사와 동일한 manifest LF SHA-256, patch SHA-256, 원본 blob, `git apply --check --whitespace=error` 검사를 읽기 전용으로 수행했다.
- Manager `Manager-HF1`와 Agent 패치의 적용, postimage, reverse check, 양쪽 `git diff --check`가 통과했다.
- 기존 양쪽 HEAD와 작업 트리를 기준으로 사용자 변경을 보존했다. branch 전환, reset, clean, stash, stage, commit, Push, PR, 배포는 수행하지 않았다.

## 현장 수정

- Agent nullable receiver에서 `activeSessionIdentity?.meter?.wakeRequests++`가 컴파일되지 않아 `let` 기반 증가로 최소 수정했다.
- Manager의 최초 ON 표본이 `client=0`인 상태에서 join grace가 시작되지 않고, 새 frame age가 grace를 즉시 해제하는 문제를 발견했다. ON 유효 표본에서 한 번 시작되고 client=1 이후에만 해제되는 8.5초 grace로 수정했다.
- 15초 화면 OFF에서 RTP가 중단되자 LibVLC가 기존 RTSP 세션을 종료했다. Agent는 화면 OFF 중 마지막 캐시 IDR을 500ms static preview로, 캐시 부재 시 RTCP Sender Report로 유지한다. Live frame·PLAY·CAPTURE·재캡처 수에는 포함하지 않는다.
- loopback source에도 동일 계약을 구현해 실제 WPF 디코딩 경로에서 검증했다.
- OFF에서 직접 캡처, 자동 PLAY, Manager player/media 재생성은 발생하지 않는다. ON에서는 새 display epoch의 IDR을 다시 요구하고 stale dependent frame은 기존 규칙으로 차단한다.

## 검증

- Manager Debug/Release 오류 0개. `git diff --check` 통과.
- Identity `114/114`, LessonChecks `38/38`, Integration `17/17`, Diagnostics `32/32`, Faults `5/5`.
- Agent JVM `160/160`, `StreamWindow435Test` 300개 화면 전환 경계 포함. `assembleDebug`, `assembleRelease`, `compileReleaseKotlin` 통과.
- SleepGuard 13대 60초: screen-off 10초, sustained 18초, wake 27초 모두 player generation 1, players/media 13→13, pending recovery 0.
- SleepGuard 새 RTSP PLAY 13대 모두 0, 새 capture 13대 모두 0.
- 1대 LiveSync/loopback 60초와 16대 60초 각각 PASS.
- `500000` 기본 Debug와 `800000` 800kbps Debug, Release BuildConfig/APK를 분리 보관했다. 세 APK 모두 동일 Android Debug signer SHA-256 `b25294f0154145e7f1df9c0997864c1b18940439f4d9bcb23d84a25ab7b37cb4`로 검증됐다.
- Manager Release EXE SHA-256: `4DD82041CD504BB10BA714932644D58C9561824FC7044533E462572E1FADBDA7`.

## 산출물

- 기본 Debug APK: `F:\MultiQuest\MultiQuest\TestResults\MQ435\apk\MultiQuestAgent-debug-default.apk`
- 800kbps Debug APK: `F:\MultiQuest\MultiQuest\TestResults\MQ435\apk\MultiQuestAgent-debug-800.apk`
- Release APK: `F:\MultiQuest\MultiQuest\TestResults\MQ435\apk\MultiQuestAgent-release-default.apk`
- SleepGuard 증거: `F:\MultiQuest\MultiQuest\TestResults\MQ435\sleep13-static-replay-20261227T115300Z\local-video-runtime\sleep-guard.json`
- 1대/16대 결과: `F:\MultiQuest\MultiQuest\TestResults\MQ435\live-sync-final-20261227T120000Z`, `F:\MultiQuest\MultiQuest\TestResults\MQ435\fleet-16-final-20261227T120000Z`

## 미검증

- 실제 Quest/Android NSD/권한/착용/전원/화질·전력, ADB, APK 설치·교체, 방화벽, 운영 앱 제어, 물리 UI 입력은 `NOT_RUN`.
- 원본 Replay/ADB ZIP 절차, 원본 Quality.py, 실제 16대 24Mbps 및 CPU/N100 비교는 `NOT_RUN`.
- 125/150% DPI 및 고대비 물리 UI 입력은 `NOT_RUN`.
- SDK/Gradle 기존 deprecation 경고와 WPF nullable 경고는 기존 경고 범위이며 오류는 없다.
