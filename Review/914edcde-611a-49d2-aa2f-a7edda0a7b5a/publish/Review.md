# MQ-08 R4.3.1 SleepGuard 실행 검토

- Manager: `HTTP_Test` `2fe7627927cb056ca2a474a7afb016426ef365a3`
- Agent: `main` `43c164d7796374f8739d10970efc814192bc76f5`
- correlation_id: `914edcde-611a-49d2-aa2f-a7edda0a7b5a`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- 상세 기록: `20261227T073227127Z-211bde9b7ba847519b828adbc254292a.json`
- 전체 판정: `PARTIAL`

## 적용

- 제공 ZIP SHA-256과 Manager/Agent 두 패치 SHA-256, base blob, R4.2 선행 상태를 확인했다.
- Apply.py preflight는 양쪽 `PREFLIGHT OK`였고 적용 후 `PATCH BLOBS VERIFIED`로 완료했다.
- Manager `AutoMirrorGate.cs`와 Agent 2개 파일은 패키지 postimage 그대로다.
- 제공 R4.3.1은 현장 13대 시험에서 최초 수신을 차단할 수 있는 초기 경합과, 어두움 관찰까지 auto-retry Ready로 제한하는 두 결함이 확인됐다.

## 현장 보완

- 최초 수신은 `PlayerSessionGeneration=0`이고 manual stop·identity·URL·control fence가 유효할 때 status freshness 경합만 면제했다. generation 0 타일은 다음 RUNNING 표본에서 재예약된다.
- PictureWatch 관찰은 auto-retry 예산이 아니라 화면 꺼짐/수면 상태만 차단하도록 분리했다. 정상 어두운 영상은 warning/bright 복귀를 감지하되 자동 재시작 대상은 되지 않는다.
- 위 보완은 `AgentDiscoverySupport`, `MainWindow.xaml.cs`, IdentityTests 및 시험 전용 simulator/integration 증거에만 적용했다. UI 배치, 권한, 설정과 Agent 서비스 정책은 패키지 범위를 넘지 않았다.

## 검증

- GateChecks: 28/28. 700ms 절전 진입, 7,200회 수면 예약 거부, 2회 자동 한도, 30초 rearm, duplicate sample, clock reset, 100회 sleep flap을 확인했다.
- Manager: Debug/Release 오류 0개, 기존 경고 642개. IdentityTests 114/114.
- Agent: `testDebugUnitTest + assembleDebug` 성공, JVM 157개 오류/실패/skip 0.
- MQ07 final case 05: virtual 10, Picture 32, 13대 300초 10 checkpoint, dark warning→bright 복귀를 통과했다.
- 1대 최초 수신 30초와 13대 최초 수신 60초를 통과했다.
- shared mirror: 180초, trace 40/40, 10왕복, 동일 HWND/player/output/session, 신규 RTSP PLAY 0, capture command 0.
- 16대 60초: 16/16 playing/evidence, 동일 session, 30→60초 LostPictures 증분 합계 0·최댓값 0.
- SleepGuard 13대: #13 화면 OFF/지속/두 distinct ON 표본 3개 시점에서 PendingRecoveries 0, player/media 13→13, PlayerSession 1 유지, 모든 기기 신규 PLAY/capture 0.

## 실패와 재작업

- 패키지 적용 직후 1대와 13대 최초 수신이 generation 0 타일 상태로 45초 준비 타임아웃됐다. 원인은 delayed start의 stale status evidence였다. 최초 수신 예외와 generation 0 재예약으로 수정했다.
- dark13 실행은 300초 재생됐지만 warning 판정 증거가 없었다. auto-retry Ready가 picture 관찰 자격을 제한한 원인을 분리해 수면/화면 꺼짐 조건만 사용하도록 수정했다.
- 최초 실패를 최종 통과로 덮지 않았다. 동일 반례는 1대·13대·300초 dark 단계로 각각 재검증했다.

## 미검증

- Quest 실물, 착용센서, ADB, 실제 권한 화면, 방화벽, 교실 앱과 125/150%/고대비/물리 입력은 `NOT_RUN`이다.
- Agent JVM/빌드는 통과했지만 `displayAllowsAutoRecovery()`의 실제 Android Display/PowerManager 값은 장치에서 실행하지 않았다.
- CPU/GPU 절감률과 장시간 예산 소진은 동일 조건 전후 측정이 아니므로 산정하지 않았다.

## Git

- Manager/Agent Commit, Push, PR, 배포, 설치, stage는 수행하지 않았다.
- 양쪽 `git diff --check` 통과. 테스트가 갱신한 추적 bin/LibVLC 파일은 HEAD blob으로 복원했다.
