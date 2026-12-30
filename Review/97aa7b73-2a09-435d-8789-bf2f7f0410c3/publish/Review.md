# HF31Z R3 Guard 추가 검토

## 결과

- R3 기준 `58a10484632a92fb2af7d156d2144650f3478ce8`에 Guard patch를 `Evidence31Z.cs` 한 파일로 적용했다.
- 불완전·혼합 [CT] 표본은 기존 확인 신호를 덮지 못하고 UNKNOWN으로 차단한다.
- system/mask/surface_proj 사용, PID 0/변경, 같은 초 역행·오래된·간격 불량·numLayers 범위 외 샘플은 제어 거부한다.
- 두 ReadPass 사이 PID가 달라지면 패스스루 전환을 거부한다.
- 영상 재무장은 120초 cooldown 뒤 연속 무손실 30초에 Lost stable, Bytes 증가, Frames 증가, 동일 FPS를 모두 요구한다.
- Frames rollback 또는 flat 구간은 재무장하지 않는다.

## 원본 입력/검증

- `video.csv`의 003728: 233행, 7개 수치 불일치 0, loss +505, 71행 공백을 정상값으로 보간하지 않음.
- 003728 6경로 최초 판정: 00:41:47/47/48/47/48/49, 요청 각 1회.
- R6 `.ct`: 5/5 후보, 제어 0/5, 정식 상태 UNKNOWN 5/5.
- Replay: 380 PASS, 54경로.
- Guard: 16/16 blocked.
- Rearm: clean=True, flat=False, rollback=False.
- Mock ADB: 34/34.
- 기존 진단: 1,537/1,537.
- 추가 parser/rearm/callpath: 33/33.
- 기존 regression: 13,287/13,287.
- 실제 `QuestMenu31Z.Repair` callsite: OFF diagnose broadcast 1, ON/conflict/insufficient/mixed 0.
- 3초 `ObserveVideo31Z` → 해당 Device의 `RecoverVideo31Z` → `Reconnect31KAsync` call path는 정적/fixture 확인.
- Debug/Release: 오류 0.
- Identity: 115/115.
- Integration 20대: 18/18.

## 제한

- `IntegrationTestRuntime`는 `ObserveVideo31Z`에서 바로 반환하므로 Integration 20대 PASS를 PC player 재생성 증거로 사용하지 않았다.
- 실제 타이머와 모의 플레이어 재생성 후 신규 프레임은 별도 실물/approved harness에서 NOT_RUN이다.
- 실제 Quest/ADB 입력과 자동 패스스루 전환은 NOT_RUN이다.
- 실기기, 권한, 센서/근접/활성 홈 경고는 별도 승인 시험에서 확인해야 한다.
- 최신 Rules remote HEAD는 `6dac3a0b4a2c0ff83e584ee78b4615e117035d61`이며 v1.14.41이다.
- 실제 모델, 노력, 총시간, 비용은 Unknown이다.

## Git

- `Evidence31Z.cs` 한 파일만 수정 상태다.
- stage/commit/push/PR/배포는 수행하지 않았다.
