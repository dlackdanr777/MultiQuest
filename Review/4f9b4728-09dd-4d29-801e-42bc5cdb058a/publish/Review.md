# MQ-08 R4.3.2 재접속 및 화면 깨짐 검토

- Manager: `HTTP_Test` `0f332b3f6db3b7d5e3d3c20b934a9e6775ed0902`
- Agent 로컬 기준: `689fafdcd51710680dd7fbf204c2852a8ed122db` (`main` 원격 기준 `43c164d7796374f8739d10970efc814192bc76f5` 위 R4.3.1 현장 커밋)
- correlation_id: `4f9b4728-09dd-4d29-801e-42bc5cdb058a`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- 상세 기록: `20261227T084551377Z-d05d3e449aa3491c846d6c26dfddc95c.json`
- 전체 판정: `PARTIAL`

## 적용

- ZIP SHA-256와 Manager/Agent 패치 SHA-256, base blob, R4.3.1 선행 상태를 확인했다.
- Manager와 Agent preflight는 각각 `PREFLIGHT OK`였고, `--apply` 후 각 저장소에서 `PATCH BLOBS VERIFIED`를 확인했다.
- Agent 5개 파일은 package postimage와 일치한다. Manager `MainWindow.xaml.cs`는 package 적용 후 현장 parked-join 경로의 실제 실행 문제를 보완했다.

## 현장 보완

- package parked confirmation이 `MirrorGuard.Ready/Current`에 묶여, 초기 재생이 없는 0 subscriber 상태에서 전원 표본 간격만큼 계속 invalidated됐다. raw awake/display/power state의 2개 distinct sample로 parked를 확정하고, retry budget은 `ReserveParked`의 30초·2회 한도로 별도 유지했다.
- 최초 queued recovery currentness와 parked reason currentness를 분리해 PC 플레이어만 재시작했다. `CheckParkedStream`은 RUNNING·clients 0·frame 1+·같은 host/url/generation·idle/STOP 수신 제외를 유지한다.
- 실제 1대 PC 재시작 모의는 최초 delayed start를 보류한 뒤 0 subscriber에서 PLAY 1회, capture command 0, player session 1로 통과했다.

## 검증

- Manager: Gate 28/28, Identity 114/114, Debug 0 오류 642경고, Release 0 오류 0경고(증분), Integration Release 0 오류.
- Agent: JVM 159/159, Debug build, Release Kotlin compile 통과. 500/800 BuildConfig 실제 값과 APK SHA-256을 분리 보존했다.
- 13대 SleepGuard: player/media 13→13, pending recovery 0, 모든 기기 신규 PLAY/capture 0.
- 13대 dark: 300초, checkpoint 10, sample 59, darkRecovery true.
- shared mirror: 180초, trace 40/40, 10왕복, 신규 PLAY/capture 0.
- 16대: 16/16 playing, same session, 30→60초 LostPictures 증분 합계 0·최댓값 0.
- provided `video.py`는 현장 Python numpy와 GOM ffmpeg lavfi 부재로 실행되지 않았다. 설치 없이 stdlib 생성 72프레임으로 대체했다. 500k median 49.411 dB, 800k 55.308 dB; stale IDR 후 12/12 mismatch, IDR 대기 후 48/48 clean.

## 미검증

- Node가 없어 `Simulation.js` 50-condition 원문 실행은 `NOT_RUN`이다. C# Gate 28/28과 실제 loopback로 해당 범위 일부를 보완했다.
- Quest/ADB, 실제 화면 sensor, 권한 UI, 500/800 무선 화질, 125/150%/고대비/물리 입력은 `NOT_RUN`이다.
- CPU/GPU 절감률과 실제 교실 망 대역폭 개선은 측정하지 않았다.

## Git

- Commit, Push, PR, stage, APK 설치, 서명 변경, 배포는 수행하지 않았다.
- 기존 Manager Release 산출물과 사용자 build output은 보존했고, IdentityTests가 생성한 추적 bin 변경만 HEAD blob으로 복원했다.
