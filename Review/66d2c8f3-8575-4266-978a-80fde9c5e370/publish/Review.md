# MQ-08 R4.3.12 HF30 현장 준비 결과

- correlation_id: `66d2c8f3-8575-4266-978a-80fde9c5e370`
- feature_run_id: `f005016e-1a81-461d-9422-d7a8f9679c70`
- 판정: `PARTIAL` — 20대 합성 PASS, 30대 합성 자원 한계 FAIL
- Manager: `HTTP_Test` `544c9074e6328184f6a25401a62358f3517ac694`
- Agent: `main` `b7b1d8b168c5b6b25b11c7815303b3dd9c40e4d4`, 변경 없음
- 규칙 기준: 최신 `1f6a0ccb0d2fcb5374d7650ff55b19e0ef462d35`, v1.14.21 / AI v1.9.22. 회사 로컬 규칙은 v1.14.19였다.

## 적용

- ZIP SHA-256 `95F56EBD835B6B202EB2DB230601B56A45BC456E1154D9370DE43E538320ED51`.
- 첫 `Check30.py`는 `F:\MultiQuest`에서 실행되어 상대 경로를 찾지 못해 `STOP mixed`였다. Manager 루트에서 동일 판정기를 재실행해 `READY MQ30-Full.patch`를 확인했다.
- `MQ30-Full.patch` SHA-256 `962C24FA119BBD8FDDDC997F881DE0F39CDCB2485BA168BF6C22D2249605EB97`.
- `git apply --check`, 적용, `git diff --check`, reverse check 통과. 신규 `MainWindow.Capacity30.cs`, `MirrorCapacity30.cs` 포함 8경로 posthash와 XAML이 `ALREADY_APPLIED` 판정으로 확인됐다.

## 정책과 UI 경계

- `ClassroomScopeText.CanDispatch`는 1~30만 허용한다. 0/31/32 false, 1/16/17/20/21/24/29/30 true.
- `AgentFleetStopPolicy.RunFencedAsync`는 30개 대상 중 30개 모두 한 번씩 전달했고, 실행 동시성은 기존 8로 유지됐다.
- `QuestFleetCoordinator.MaximumConcurrentDevices=16`은 IntegrationTests 전용 독립 제한으로 유지했다. 실제 제품 XR 빠른 실행은 30개 Task를 모두 생성하고 `_fleetLaunchGate` 16로 대기시킨다. 17대부터 timeout은 3.8초×2=7.6초다.
- UI capacity hint는 명령·차단·해상도·codec 정책을 바꾸지 않고 시작 대수, CPU, 표시 진행, loss/buffer와 30초 안정 조건만 안내한다.
- 100% 물리 창 크기 `820×500`/`1280×720`은 자동 조작하지 않았다. 125/150% DPI는 전역 설정 변경을 피했으므로 `NOT_RUN`이다.

## 검증

- Policy `PASS 291`.
- Manager Debug/Release 오류 0, 기존 경고 642.
- Identity 114/114, Picture 32/32, Wall 535/535, Integration 17/17.
- 별도 reflection/fence 체커 `PASS 14`: CanDispatch 11경계, stop 30/30, coordinator cap 16.
- 20대 loopback 180초 PASS: 20/20 playing, 20/20 output evidence, player/media 생성 20/0, LostPictures 합계 51/최대 5, pending recovery 0, 잔여 process/port 0.
- 30대 loopback 180초 FAIL: 30초 checkpoint에서 device 1 `not playing`; 최종 snapshot 30 player는 모두 생성됐지만 client/isPlaying/output evidence는 모두 0이었다. LostPictures 합계 848/최대 40.
- 30대 성능: Manager private 1.47GB, working set 1.11GB, handles 7,726, threads 1,189, CPU P95 82.09%, Dispatcher 158.75ms. 같은 원인 재시도는 하지 않았다.

## 현장 권고

- 오늘 같은 PC·기존 Release 기준은 20대 단독 시험을 우선한다. 30대는 실제 카메라/장비 30대 보유 여부와 별개로 이 PC 합성 비디오 경로에서 통과하지 않았다.
- 30대 운영이 필요하면 기존 16대 버전과 별도 PC/실기 네트워크에서 `10+10` 또는 `15+15` 그룹을 유지한다. UI의 30대 선택 허용이 30개 동시 영상 디코딩 보장을 의미하지는 않는다.
- APK 교체, Quest 제어, 실제 방화벽/권한/UI 125/150%는 수행하지 않았다.

## 미검증

- 실제 20/30대 기기 등록·앱 실행·종료, 30대 통신, 물리 PIP, 820×500/1280×720 DPI 100/125/150%, 실기 CPU/메모리·무선은 `NOT_RUN`.
- 30대 loopback root cause는 `Manager/RTSP resource saturation hypothesis`다. 자원 증거는 강하지만 단독 원인 확정에는 별도 21→24→29대 단계 실험이 필요하다.
