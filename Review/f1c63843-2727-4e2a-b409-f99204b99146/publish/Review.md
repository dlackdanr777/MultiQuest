# MQ-06Z WPF 검토

## 범위와 상태

- correlation_id: `f1c63843-2727-4e2a-b409-f99204b99146`
- 상태: **PARTIAL / BLOCKED**
- 기준: Manager `14a29edf49a0e93d95875d51cdae9e8d8c20d303`, Agent `b7ca9aacb7426b34988a316918ceb4e93eaf11d7`
- Agent는 읽기 전용으로 유지했고 변경하지 않았다.
- Manager에 MQ-06Z 패치를 적용하고 공정한 probe 대기열 및 LibVLC 원본 해상도 downsample 보완을 추가했다.
- 커밋·Push·PR·배포는 승인되지 않아 수행하지 않았다.

## 목표별 판정

| 목표 | 기대 | 관측 | 판정 |
|---|---|---|---|
| PictureWatch 기본/경계 | 어두움 3회·10초, 정상 복귀, 미지원 카운터 보호 | 28/28 통과 | PASS |
| 13대 probe 공정성 | 2초당 최대 2개이면서 13대 모두 서비스 | 독립 13대 FIFO 검사 통과 | PASS |
| LibVLC PNG 치수 | 원본 800x448도 96x54 표본으로 처리 | 실제 WPF PNG decoder 회귀 통과 | PASS |
| 13대 5분 smoke | 13번만 warning 후 밝은 복귀 | 3회 모두 300초 실행됐지만 13번 `NearBlackSamples=0`, `BrightSampleAt=-1` | FAIL |
| 제품 타일/재생 수명 | 13대 모두 재생·복구 잔여 0 | 각 실행 CreatedPlayers=13, PendingRecoveries=0, final 재생 정상 | PASS(시험 내 범위) |
| 600분 야간 본시험 | 10단계 합계 600분 | 필수 smoke 미통과로 시작하지 않음 | NOT_RUN/BLOCKED |

## 최초 실패와 보완

1. 최초 smoke는 13대 중 첫 타일만 `BrightSampleAt`이 갱신되고 나머지는 `-1`이었다. probe 제한은 2/2초였지만 FIFO 대기열이 없어 고정 상태 폴링 순서의 첫 타일이 반복 점유했다.
2. FIFO 대기열과 6초 stale 취소를 추가해 독립 13대 검사에서 모든 타일이 2/2초 한도 안에 서비스됨을 확인했다.
3. 같은 smoke 판정은 다시 실패했다. 보존된 Manager readiness PNG는 `800x448`이었고 기존 분류기는 `96x54`가 아니면 거절하므로 `PictureDecoder`가 원본을 항상 96x54로 downsample하도록 보완했다.
4. 최종 Decoder/FIFO는 PictureChecks와 Debug/Release에서 통과했다. 그러나 같은 smoke를 반복하는 것은 중지 조건에 걸려 최종 제품 smoke는 재실행하지 않았고, 600분 본시험도 시작하지 않았다.
5. 5초 probe timeout 시도는 결과를 바꾸지 않아 최종 코드에서 되돌렸다.

## 빠른 검증

- Python MQ06Z: 2/2.
- PictureChecks: 28/28.
- LessonChecks: 38/38.
- Identity: 114/114.
- WPF Debug/Release: 오류 0, 기존 warning 696개.
- `git diff --check`: 통과.
- product tile 임시 PNG 잔류 0, 소유 프로세스 0.

## 미검증과 다음 조건

- 최종 Decoder/FIFO의 실제 13번 warning 3회·밝은 복귀는 미검증이다.
- 600분 10단계는 차단되어 실행하지 않았다.
- Quest/AVD, 근접센서, 실제 배터리, Windows 125%/150% DPI는 NOT_RUN이다.
- 재개 조건은 현재 최종본으로 5분 smoke 1회를 먼저 통과시키고, 통과해야만 600분 본시험을 새 실행 ID로 시작하는 것이다.

## 자료 정책

원본 로그·Manager snapshot·PNG는 `local/`에 보존했고 Git 제외한다. `publish/`에는 민감 식별자나 영상 없이 판정·수치·해시 참조만 둔다.
