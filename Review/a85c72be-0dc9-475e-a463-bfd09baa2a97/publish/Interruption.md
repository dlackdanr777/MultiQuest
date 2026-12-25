# MQ-PERF-01 DATA 중단 진단

## 연결 및 상태

- correlation_id: `a85c72be-0dc9-475e-a463-bfd09baa2a97`
- 기준 프로젝트: Manager `HTTP_Test` / `67349c5dd76bb4a931f8305ba0309c8ec2893c71`, Agent `main` / `b7ca9aacb7426b34988a316918ceb4e93eaf11d7`
- 2026-12-25 현재 MQ-PERF 실행 셸은 모두 종료 상태다. 추가 빌드·시험·설치·자동 재시작은 없다.
- `PerfChecks.exe` PID 36424는 첫 실패 후 stale 프로세스로 남아 응답 가능(`Responding=True`)이며 부모 명령은 이미 종료됐다. 접근 거부로 종료할 수 없었고 이번 진단에서는 변경하지 않았다.

## 계획과 실제 관찰

- 계획: Manager Debug 빌드 → PerfChecks → Agent assembleDebug 순차 검증.
- Manager 최초 오류는 XAML `TabItem.Selected` 미지원 MC3072였고, `TabControl.SelectionChanged` 연결로 수정한 뒤 오류 0으로 통과했다.
- PerfChecks의 마지막 성공 로그는 `PASS fleet 1`, `PASS same conditions`, `PASS different route`였다. 직후 ZIP 수출에서 `Entries cannot be created while previously created entries are still open`가 발생했다.
- 첫 PerfChecks 종료 코드는 `-532462766`이었다. 열린 `samples.csv` 엔트리를 닫기 전에 다른 JSON 엔트리를 생성한 것이 원인이며, 생성 순서를 JSON 우선·CSV 후순으로 수정했다.
- 이후 `PerfChecks.exe` PID 36424가 `bin` 산출물을 잠가서 재시험은 MSB3026/MSB3027로 시작되지 않았다. 종료 시도는 `Access is denied`였고, 격리 출력 시도는 기존 `obj/bin` glob 중복 특성으로 실패했다.
- 최종 Manager Debug 빌드는 오류 0으로 통과했고 Agent `:app:assembleDebug`도 성공했다. 다만 PerfChecks 전체 시험의 최종 재실행 결과는 증거가 없다.
- 이 중단은 MQ-06Z1 계획 격리 오판과 별도 사건이다.

## 수집 판정

- 기존 ADB는 `adb` 명령과 통신됐지만 승인 기기 목록은 0대다.
- `MultiQuest Management\PerformanceV1` 경로와 `versions.db`가 존재하지 않는다.
- `Downloads\XRMeasurements`와 해당 세션 `conditions.json`, `samples.csv`, `summary.json`도 없다. XRCollect 실행은 이번 실행에서 수행되지 않았다.
- 따라서 60초 정밀 기록, 앱 버전명/코드/업데이트 시각, 잔량·온도, CPU/PSS, JSON 1건, 동일 trial의 SQLite 행 검증은 모두 NOT_RUN이다.
- 20분 미만 데이터가 시작되지 않았으므로 정식 비교 제외 또는 수동 종료 오류로 분류하지 않는다. 실기기 배터리 절감률은 미측정이다.

## 예방과 남은 검증

- `ZipArchive`에서는 하나의 엔트리 스트림 범위를 끝낸 뒤 다음 엔트리를 생성한다. `using var`의 함수 단위 수명을 반복문 밖 범위와 겹치지 않게 검토한다.
- 재개 전 stale PID 36424의 소유권과 종료 가능 여부를 별도 확인하고, 가능하면 시험 전용 산출물 경로를 고정해 원본 `bin` 잠금을 피한다.
- PerfReport ZIP 수정 후 PerfChecks 최소 회귀를 동일 시험에서 다시 실행해야 한다. 현재는 Manager 컴파일만 확인됐고 전체 PerfChecks PASS로 기록하지 않는다.
- 실기기 확인은 ADB device 상태가 `device`인 단말이 있을 때만 새 승인 하에 수행한다. 설치·설정 변경·앱 명령 중단은 하지 않는다.

## 기록

- 이 문서는 새 중단 사건을 한 번만 기록한다. 제품 코드, 원본 DB, Tracker 외부 로그는 수정하지 않았다.
- 관련 issue: `MQ-PERF-PERFREPORT-ZIP`, `MQ-PERF-PERFCHECKS-LOCK`
- 관련 testId: `perf.build.manager`, `perf.checks`, `perf.build.agent`, `perf.precision-device`
