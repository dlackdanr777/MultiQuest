# MQ-PERF-01R1 검토

## 판정

- ZIP roundtrip 검증은 **PASS**다. 우주앱 실제 수집은 **NOT_RUN**이며 다음 조건은 승인된 ADB 기기, 업데이트된 Agent, 실행 가능한 테스트 Manager, 활성 우주앱과 격리 기록 환경이 동시에 준비되는 것이다.
- R1 패치 SHA-256 `935425147560dceaab4980a69723f0c35599997b999bf614df233c97412794fa`를 적용했고 두 파일만 변경됐다.
- `Run-Isolated.ps1` 직접 실행은 PowerShell 실행 정책에 차단되어 같은 파일의 동일 명령을 허용된 터미널에서 1회 실행했다. 종료 코드 0, `phase=complete`, ZIP roundtrip `1·4·8·16`, `PERF PASS 58`을 확인했다.
- `MQ-PERF-PERFREPORT-ZIP`는 1·4·8·16대 ZIP/CSV/summary/device JSON/comparison roundtrip 통과로 Verified다.
- `MQ-PERF-PERFCHECKS-LOCK`은 이전 PID 36424를 정리한 것이 아니라 새 GUID `artifacts` 경로로 우회해 격리 성공한 사건이다. PID 36424는 읽기 전용 확인 시 그대로 존재한다.

## 기준과 변경

- Manager 시작·종료 HEAD: `674ee1f0bf62b0b141fe53735fda121e0467d4de`, branch `HTTP_Test`
- Agent 시작·종료 HEAD: `43c164d7796374f8739d10970efc814192bc76f5`, branch `main`
- Manager/Agent 원격 기준과 로컬 HEAD는 일치한다.
- 변경 파일: `FieldTools/PerfChecks/Program.cs`, `FieldTools/PerfChecks/Run-Isolated.ps1`
- Manager/Agent 재빌드, 06Z1·07, 전체 회귀, 장시간·다기기 시험은 수행하지 않았다.

## 검증

- 격리 빌드: 경고 0, 오류 0, 2.14초.
- ZIP roundtrip: 1·4·8·16대 각각 1회 통과. CSV 1+121×N 행, 각 Device JSON 121 표본, summary N건, 버전 `1.0 (120)`/`1.0 (121)`, 비교 delta 0을 확인했다.
- 최종 시험: `PERF PASS 58`.
- PID 36424: 2026-12-25 10:58:31 생성된 기존 `PerfChecks`, 응답 가능, 경로/소유자 조회는 미확인. 이번 실행은 새 GUID 산출물을 사용해 잠금과 분리됐다.
- ADB server는 기존 실행 상태였고 승인된 device는 0대다. `PerformanceV1`도 없으므로 60초 정밀 기록, JSON·SQLite trial 대조, 버전명·코드·태그·잔량·온도·CPU/PSS는 NOT_RUN이다.
- 60초 이하 표본이나 배터리 절감 효과를 비교하지 않았다.

## 자료

- 실행 ID: `MQPerf-b36953442951402bbf918a11f07ece6a`
- 원본 `build.log`, `checks.log`, `result.json`은 correlation local에 보존했다.
- 일반 Git 공개 자료는 이 `publish` 폴더의 `Review.md`, CSV 및 `manifest.csv`만 포함한다.
- Tracker JSON은 별도 로컬 `%LOCALAPPDATA%\CopilotUsageTracker\reports` 경로에 저장한다.
