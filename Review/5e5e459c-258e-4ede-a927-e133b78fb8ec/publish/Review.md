# MQ-06Z1 실행 검토

## 판정

- 상태: **PARTIAL / INTERRUPTED**
- Manager 패치 SHA-256 `b9ba1ff60500fd8335f0a9a42f14e5270c0aa8cdd672487f115858747f1ba8b1`를 적용했고 `git diff --check`는 통과했다.
- 첫 13대 ProductTile 어두움 게이트와 밝은 복귀는 PASS였다. 5·30·120초 장애 단계도 모두 PASS였다.
- 5단계에서 `RunReceiveIsolationStepAsync`의 계획된 900초 `ReceiveBlocked` 상태를 감시기가 예기치 않은 재생 중지로 판정했다. 다음 계획 복구는 2400초였지만 실제 실행을 1800초 체크포인트 및 2094.87925초 Manager 스냅샷 시점에 중단해 2400초 복구 증거를 확보하지 못했다.
- 강제 종료 후 원본 `night.json`은 `RUNNING` 상태로 남았다. 이는 완료로 간주하지 않으며, 6~10단계와 720분 전체 통과는 NOT_RUN이다.

## 검증

- Python MQ06Z 9/9, PictureChecks 32/32, LessonChecks 38/38, Identity 114/114, integration 16/16, diagnostics 32/32, faults 5/5가 통과했다.
- Debug/Release 오류 0개, 기존 경고 각각 696개다.
- 실제 Windows WPF ProductTile 13대와 합성 H.264 FFmpeg/libx264 loopback가 실행됐고, 13번만 어두움 입력·경고 후 밝은 복귀 증거가 확인됐다.
- 안전한 단기 자식 프로세스의 Job timeout 후 PID 제거가 2.219초에 확인됐다. 독립 검토의 임시 파일 충돌 지적은 `Guid.NewGuid():N` 확인 후 철회됐고 차단 결함은 없었다.
- 실행 종료 후 이 작업 소유 night/18-run/Integration/FFmpeg 프로세스와 수신 포트는 0개였고 공용 `MultiQuest-VideoVerification` 임시 PNG 잔류도 0개다.

## 환경과 범위

- Python 3.11.7, .NET SDK 8.0.428/10.0.405, FFmpeg 4.1 libx264를 사용했다. FFprobe 실행 파일은 없었고 실제 local-video 경로는 사용하지 않았다.
- Quest, 센서, 배터리, AVD, 외부 endpoint, 외부망 송출과 미관측 DPI는 NOT_RUN이다.
- Agent는 시작·종료 HEAD 모두 `b7ca9aacb7426b34988a316918ceb4e93eaf11d7`이며 변경하지 않았다.
- 커밋·Push·PR·배포·stage를 수행하지 않았다.

## 상세 자료

- 원본 실행 ID: `20261225T122618Z-33f861`
- Tracker JSON: `20261225T132813726Z-45cdb2d9b5a44b5fb78e8c29b60ccbb1.json`
- `timeline.csv`, `tests.csv`, `metrics.csv`, `evidence.csv`, `changes.txt`, `manifest.csv`는 이 폴더의 비식별 판정 근거다.
- 동일 야간 시험의 재시작·중복 실행은 수행하지 않았다. 재개하려면 격리 스케줄을 인식하는 새 승인과 새 correlation에서 처음부터 시작해야 한다.
