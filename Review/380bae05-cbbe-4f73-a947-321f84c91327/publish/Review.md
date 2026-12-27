# MQ-08 R4.3.3 LiveSync 실행 검토

- Manager: `HTTP_Test` `3242066311a855c4b5d52dcbabb556b101dda6ba`
- Agent: `main` `3a730e480739bb03331ebc1ca1b553d69ee3c310`
- correlation_id: `380bae05-cbbe-4f73-a947-321f84c91327`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- 상세 기록: `20261227T092209832Z-f158d69d106245399cd977315064d2a4.json`
- 전체 판정: `PARTIAL`

## 적용

- ZIP SHA-256와 두 패치 SHA-256를 확인했다. Replay는 109표본, sleep recovery, stale cache, 0~4999ms handoff, 5초 expiry, owner replacement를 통과했다.
- 자동 preflight는 R4.3.2 현장 `MainWindow.xaml.cs`와 R4.3.1 `AgentStatus.kt` blob 차이 때문에 양쪽 모두 중단됐다. 무리하게 적용하지 않았다.
- 모든 대상 파일을 저장소 밖에 백업하고 비충돌 경로는 `git apply --exclude`로 적용했다. Manager `MainWindow`는 기존 Parked/Sleep 보완과 LiveSync hunk를 수동 병합했고, AgentStatus는 R4.3.1 display/encoder 필드를 보존한 채 `liveSyncSupported`만 삽입했다.
- Manager `EncoderCadence`를 typed DTO로 변경하고 `LessonObservation`, `ConnectionDiagnosticWindow`, linked LessonChecks 소비자를 함께 수정했다.

## Manager

- `RequestLiveSyncAsync`는 generation·expectedDeviceId를 보내고 2초 제한을 사용한다.
- 수동 새로고침은 기존 player가 재생 중이면 LiveSync 1회로 연결을 유지한다. LiveSync 성공 후 새 frame/buffer/sync와 PC 표시 진행을 함께 확인해야 성공이다.
- legacy Agent, 지원 필드 없음, cache-only frame, client 0, 화면 OFF, 직접 중지, generation/URL 교체는 success로 취급하지 않는다.
- 1대 실제 WPF loopback: 수동 새로고침 835ms, liveSync 1회, 신규 PLAY 0, Agent capture 0, 동일 player session.

## Agent

- `/command/liveSync`는 body generation/device identity, running/capture active/screen-on/pause 상태를 재검사한다.
- `LiveReference`는 PLAY/cache replay 후 P/B 프레임을 실제 NAL type 5 IDR 전까지 막고 1.5초 최소 간격으로 keyframe 요청한다.
- 마지막 RTSP 수신자 이탈 5초 유예와 reconnect 취소를 적용했다.
- eco/balanced/detail/legacy Debug APK를 분리 보존했다. JVM 159/159와 Release Kotlin compile을 통과했다.

## 회귀

- SleepGuard 13대: player/media 13→13, pending recovery 0, PLAY/capture 증분 0.
- 13대 dark 300초: checkpoint 10, sample 59, darkRecovery true.
- shared mirror 180초: trace 40/40, 10왕복, PLAY/capture 증분 0.
- 16대 60초: 16/16 playing, same session, LostPictures 증분 합계 0·최댓값 0.
- Identity 114/114, LessonChecks 38/38, Manager Debug/Release 오류 0.
- stdlib 합성 Y-PSNR: eco 800x448 800 53.394 dB, balanced 1500 55.273 dB, detail 2500 54.738 dB. 원본 Quality.py 대비 다른 프레임 생성 방식이므로 실제 화질 증명은 아니다.

## 미검증

- Node `Simulation.js`, 원본 `Quality.py`, Quest/ADB, 실제 권한 UI, 물리 500/800·eco/balanced/detail 화질, 125/150%/고대비·물리 입력은 `NOT_RUN`이다.
- 현장 Python에 numpy가 없고 FFmpeg에 lavfi가 없어 원본 Quality.py는 실행하지 않았다. 설치 없이 stdlib 대체만 사용했다.
- CPU/GPU·전력·무선 오버헤드와 24Mbps 실제 16대 목표는 측정하지 않았다.

## Git

- Commit, Push, PR, stage, APK 설치, 서명 변경, 배포와 기기 제어는 수행하지 않았다.
- 양쪽 `git diff --check` 통과. IdentityTests 생성 bin은 HEAD blob으로 복원했으며, 기존 사용자 Manager Release 산출물은 보존했다.
