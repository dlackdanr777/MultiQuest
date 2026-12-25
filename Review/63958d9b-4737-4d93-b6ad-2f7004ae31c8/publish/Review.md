# MQ-PERF-02N 야간 실행 검토

## 판정

- 상태: **PARTIAL / USER STOPPED**
- 합성 러너는 사용자의 정지 요청에 따라 `STOP` 파일로 정상 종료됐다. 실제 프로세스를 강제 종료하지 않았고 종료 시 `status=STOPPED`였다.
- 활성 시간은 `30,920초 / 43,200초`, ticks는 `2,062 / 2,880`, readings는 `32,992 / 46,080`, C# 검사 `121 / 168`, 성공 `120`, 실패 `1`이었다.
- SQLite `integrity_check=ok`, 16대 각각 2,062개, windows `1,936 / 2,688`, gaps/missing 0이다.
- 실패 1건은 `e5dea1f37f0b46b7a97cd88638c4e6aa`에서 복구 trial의 20분 미만 valid 기대값을 1로 고정한 검사 오류였다. 제품 복구 로직 오류가 아니며 `failed-60.json`을 새 DLL에서 `WINDOW OK 960`으로 재생했다.
- 실행 Python에는 시작 시점 source가 유지돼 새 단일-generation 판정은 적용되지 않았다. events에서 7개 build의 성공/실패를 별도 집계했으므로 본 실행은 `SYNTHETIC_PASS`가 아니며 PARTIAL이다.

## 구현

- 버전 v1 DB는 읽기만 유지하고 `v2`·`perf_meta`로 1회 이행했다. 같은 trial/device 중복은 PK로 차단하고 1표본도 제외 사유와 함께 장부에 남긴다.
- `SegmentAssessment` 하나로 SQLite와 ZIP rollup validity를 통일했다. 버전 미확인·앱/세션 변경·충전/외부 전원·표본 공백·20분 미만·부분 기록을 정상 비교에서 제외한다.
- 자동 기록은 30초 표본마다 원자 checkpoint를 쓰고, 정상 종료·충돌 후 복구에서 짧은 구간도 excluded row로 기록한 뒤 삭제한다. 손상 checkpoint는 `.corrupt-*`로 보존한다.
- ZIP은 같은 폴더 임시 파일에서 쓰고, 모든 entry·CSV 행·summary/device JSON·CRC readback 후 최종 rename한다.
- 버전 화면에 유효/제외/제외 사유 열을 추가했고 20,000행 Read 중앙값은 25.998ms에서 인덱스 후 16.212ms로 감소했다(약 37.6%). Append는 1,250 transaction에 5.425초, 이 쓰레드 할당 128,672,488바이트였다.
- `PerfNight`는 `PerfCheckpoints.cs`도 build digest에 포함하고, 최종 Python source는 단일 generation의 168 성공만 SYNTHETIC_PASS로 인정한다.

## 검증과 미실행

- 초기 Python control 4/4 PASS.
- Release PerfNight build는 각 게시마다 warning 0/error 0.
- 20,000행 benchmark와 `failed-60` 직접 replay는 PASS.
- 최종 build `d7fff1588d5544a1b883159ff68b1f78`은 자동 검사 115회 성공했다.
- 독립 코드 검토는 최종 보완 후 high-confidence blocker 0건이었다.
- 사용자 정지로 43,200초/2,880묶음/168회 완료, 전체 Manager build, 변경 WPF 화면 실제 진입, 실기/Quest 60초 수집은 NOT_RUN이다.
- Agent는 읽기 전용이었고 변경·빌드하지 않았다.

## 실패와 예방

- `e5dea1f…` 검사 실패 원인은 20분 미만 복구 표본을 유효로 강제한 테스트 기대값이었다. 기대값을 `PerfMath.Analyze`에 연결해 수정했고 동일 입력을 1회 재생해 통과했다.
- 이후 동일 원인 실패는 없었다. 실행에는 제품 코드 변경과 단일 12시간 완료를 분리하도록 build ID별 events를 보존했다.
- 현재 `SYNTHETIC_PASS` 아님: 사용자 중단, 시간/row/check 목표 미달, 실행 중 build generation 다중 변화 때문이다.

## 자료

- 원본 run 경로: `C:/Users/PC/AppData/Local/MQPerfNight/63958d9b-4737-4d93-b6ad-2f7004ae31c8`
- 원본 `samples.db`, `events.jsonl`, `failed-60.json`, build hash/build logs는 실행 폴더에 보존했다.
- 이 Review 폴더에는 비식별 판정 CSV와 manifest만 저장했다. PID/stale process 관련 산출물은 소유권을 변경하지 않았다.
