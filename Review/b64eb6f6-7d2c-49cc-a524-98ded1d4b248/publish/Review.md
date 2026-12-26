# MQ-PERF-03 · 12시간 실행과 XR/WPF 연동 검토

## 판정

- 상태: **PARTIAL / 02N 장기 시험 PASS, Unity·Quest 시험 NOT_RUN**
- Manager `b0b45b9f5881e1454b63d57199790c23bd36e15b`에 03 통합 패치를 적용하고 역검사했다.
- Track A는 지정 커밋 8개 파일과 단일 Release DLL을 동결해 새 실행 폴더에서 43,200초를 완료했다. `SYNTHETIC_PASS`와 `FROZEN_SYNTHETIC_PASS`를 모두 확인했다.
- Track B의 XR03 검사, CSV/ZIP 호환성 검사, Manager Debug 빌드와 실제 WPF 성능 화면 진입은 완료했다.

## 실제 변경

- Unity QA 계측은 `MQ_XR03_QA` 전용으로 분리되고, 정지·복귀·새로고침 주사율 경계에서 프레임 구간을 다시 연다.
- Manager는 동일 serial/PID의 최신 유효 XR 표본을 선택하고 중복 stamp·seq 공백·재시작을 구분한다.
- ZIP `xr-windows.json`은 중복 제거 표본, 관측 구간, seq 공백, 씬·이벤트·주사율·해상도와 비교 가능 여부를 보존한다.
- 성능 화면은 기록·앱 버전·씬·이벤트 필터를 제공하며, 혼합 구간과 표본 부족은 직접 비교를 보류한다.
- 예전 CSV의 첫 23개 열을 유지하고 새 9개 metric과 XR 식별 열 4개를 뒤에 추가했다. 전체 36열과 18개 metric 매핑을 검사했다.
- XR 계측이 없는 기록도 기존 배터리 장부와 버전별 비교를 유지한다.
- WPF 빌드 차단 원인 `PerfCheckpoints.cs`의 파일 I/O namespace 누락을 최소 수정했다.

## 검증

- `XR03` Release 빌드: 경고 0, 오류 0; 독립 검사 `18/18 PASS`.
- `PerfChecks` Release 빌드/실행: 경고 0, 오류 0; 호환 검사 `59/59 PASS`.
- Manager Debug 빌드: 경고 696, 오류 0.
- `git diff --check`: PASS.
- 실제 Windows WPF에 진입해 `성능 측정` 화면, 2대 표본, 18개 metric 선택, 기록·앱 버전·씬·이벤트 필터를 확인했다. 창은 시험 후 닫았다.
- Unity 2022.3.11f1, QA 사본, 승인 QA 기기 환경은 없어 Android QA 컴파일·Quest 실기·10-9E/F 시나리오는 NOT_RUN이다.
- 동결 02N은 active 43,200.0초, 2,880 ticks, readings 46,080행, windows 2,688행, 검사 168/168, 단일 빌드 168/168, gaps/errors/missing/resumes 0, SQLite integrity/quick check `ok`로 PASS다.
- 최종 DLL SHA-256은 `a7484768a15a7994b182f0ff63e697c04f8affd28f0723333e05dfba07c8f8b6`이고 시작 잠금 파일의 값과 일치한다.

## 규칙과 기준

- 공통 규칙은 사용자가 고정한 `v1.14.14`, Development-Rules `e8b86d2dace1bec0bb538ce8cebda6ad4c7d3ec3` 기준으로 읽었다.
- 로컬 설치본은 `v1.14.13`이다. 원격 `main`은 조사 시점 `41bf80b2e6326af7167d616c18bd33b3f78ee465`이며, 임의 채택하지 않고 지정 SHA를 기준으로 사용했다.
- XR 원본 사본이 없어 Unity 파일을 원본이나 신규 사본에 복사하지 않았다. Unity C# 소스는 독립 이벤트 연동 예시로만 보존했다.

## 위험과 다음 확인

- Unity QA 빌드, Quest 양안·손 추적·10-9E/F 실제 성능은 미검증이다.
- 모델·노력 수준·사용량 크레딧은 런타임에 측정 메타데이터가 없어 미측정이다.
- 커밋, stage, Push, 배포, reset, clean은 수행하지 않았다.
- Tracker 상세 기록: `20261226T001220995Z-9d7c2f3b-fc8e-4fb1-a4b1-a1b6f2c5c6b7.json` (17키와 correlationId, 최종 장기 시험 판정 검증 완료).
