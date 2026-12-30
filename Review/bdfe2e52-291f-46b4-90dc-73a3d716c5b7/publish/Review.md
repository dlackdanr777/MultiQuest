# MultiQuest HF31Z R5 Windows 검증

## 결과

- `MQ5-Window.zip` 69개 체크섬을 모두 확인하고, 기준 `e199d7d5c1742af5fdd89e3165699a6e8de61f49`의 R4 원본에 `HF31Z-R5.patch` 한 개만 적용했다. `Incremental/WindowsOnly.patch`는 적용하지 않았다.
- 제품 diff는 수정 10개+신규 2개 파일이며 `git diff --check`와 전체 패치 역적용 검사 `git apply --check --reverse HF31Z-R5.patch`가 통과했다.
- 작업 중 외부 fast-forward pull로 HEAD가 `dc31cf898b20adf66a16da0f76cb85e320b4ddf0`가 됐다. 이 커밋은 `e199d7…` 대비 Review 파일 3개만 추가했고 제품 트리는 동일하다. checkout/pull/reset/commit/push는 수행하지 않았다.
- 실제 세션 ID `e024c7dd-8593-4d1d-a28d-e8df9fac8c4d`를 taskId로 사용한다. correlation은 `bdfe2e52-291f-46b4-90dc-73a3d716c5b7`, 이전 R4는 `dcac229a-1b4a-4f0c-ae37-9410f8de0bad`, featureRun은 `ce53ce98-b422-437e-b281-1681557d9dfd`다.
- 조회 시 `Development-Rules main` 최신 HEAD는 `625a7dcad2edaec09d2c0bbba25ebbb95837617e`였으며, 제작 입력과 요청에 따라 검증 기준은 `41fa3bdef4a725c0de4a6d34954672e03b1c44fb` v1.14.42로 고정했다.

## 통과

| 범위 | 결과 | 대표 runId |
|---|---|---|
| R5 Replay/Field5/Timing/Mock | Replay 382, Guard 16/16, Field5 35, P1 0/0/0/1, Mock ADB 34, 진단 1537, Timing 12 | `5153ac61-4761-4d68-92eb-7515de98ec44` |
| Window 계산 | Axis 1944, Caption 180, Native mock 22 | `f3172c9e-2576-4f8c-9657-968d63648d5d` |
| Gate | 85 | `d092d676-7d57-4869-81c3-7fd8883dc8ad` |
| 회귀 | 13287, Grid 3200 + 33600 equal-cell | `eb65c083-9dde-411d-b365-e0e7cc93d062` |
| PowerShell 5.1 | Pair delay 14, Pixel/scale 35 | `e0918586-4a2e-43d9-be39-b88e7ae6207d`, `390996e5-aa81-480e-935c-fc8e3310dbad` |
| Build | Debug/Release 오류 0 | `8e49e056-24a5-4fbc-8d79-f7e396c55831`, `523682c3-10c7-4575-b6d2-cfadf917f4e6` |
| Identity | 115/115 | `96ff4d69-1058-462c-8993-feb4c553cea8` |
| Integration 20대 | 18/18 | `c9cd1f9f-ab50-4b56-b722-f363136f34cd` |
| 수량 경계 | 0/21/30 모두 exit 2 | `d310f8c2…`, `37fac7e8…`, `5d182a18…` |
| 실제 loopback HWND | 1/8/20대 모두 로컬 영상 PASS, 종료 0, 남은 프로세스/포트 0 | `e833b36b…`, `0edfc27d…`, `504c2210…` |
| 제품 ZIP | Debug/Release 각 1788 엔트리, CRC PASS, 금지 시험/로그 0, 추출 실행 exit 0 | `445992FE…`, `9333BC94…` |

20대 UIA는 30초 후 등록·연결·표시·명령 20/20, `PlayerSessionGeneration=1`, `CreatedPlayers/Media=20`이 유지됐고 표시 프레임은 증가했다. 8대 UIA는 3+3+2, 동일 631×292 타일을 확인했다. 20대는 5열에서 확인한 타일이 378×219로 동일했다. `Grid 3200` 회귀는 5대 3+2, 7대 3+3+1, 8대 3+3+2, 10대 4+4+2, 17대 5+5+5+2를 포함해 1~20대를 검사했다.

실제 1대 메인 창은 최대화/복원과 캡션 더블클릭이 한 번만 전환됐고, 8대 타일 전체보기는 `DeviceWindow`를 별도 창으로 이동한 뒤 닫기 후 목록으로 정상 복귀했다. 실제 12시간 Notice는 다크 제목줄·브랜드·경고 본문과 기본 `예` 포커스를 표시했으며 Enter로 계속 실행됐다.

## 미실행/미확인

- `MQ-Field-20261230-133959-503.zip`과 기존 추가 33 실행기가 없어 `ReplayStats` 420/419 및 추가 33은 NOT_RUN이다. 동봉 pt5 35/Timing 12는 독립 실행했다.
- `IntegrationTestRuntime`은 `ObserveVideo31Z`를 즉시 반환하므로 실제 3초 타이머 → 복구 → 새 표시 프레임은 NOT_RUN이다. Quest/ADB 자동 제어는 수행하지 않았고 R5 Quest 전환으로 기록하지 않았다.
- 실제 DPI 100~200%, 고대비, 한영불/프랑스어 Notice, 저장·종료 경합, 작은 화면과 2개 소유창의 장문 입력은 UI harness 한계로 NOT_RUN이다. 호출부·레이블·기본 포커스는 정적 확인했다.
- 30회 좌·상·대각선 HWND 연속 축소/확대, DWM 화면 녹화/저장, 패치 전후 동일 영상의 흰/검은 프레임·잔상 비교는 미실행이다. 단일/반복 화면 캡처는 관찰했으나 외부 이미지 파일로 저장되지 않았다. 깜빡임 해결을 확정하지 않는다.
- 여러 소유 harness는 CUA 정상 닫기/Alt+F4/Esc에 반응하지 않았다. 사용자 실행 파일을 강제 종료하지 않았고 해당 UI harness는 남아 있을 수 있다.

## 실패와 재시도

- Python KIT 첫 실행은 `Start-Process`가 `C:\Program Files`를 분리해 시험 전 시작 실패했다. 직접 호출로 원 실행 4개를 재수행했다.
- self-contained Debug 첫 publish는 `win-x64` assets 누락, Release은 동시 restore 덮어쓰기로 NETSDK1047이 발생했다. RID restore 후 Debug/Release 모두 통과했다.
- 외부 Notice harness는 파일 잠금/SDK glob과 버튼 이벤트 경로에서 실패했다. 제품 코드 수정은 없었다.

## 산출물

- 제품 ZIP: `Publish/MultiQuest-HF31Z-R5-Debug-win-x64.zip`, `Publish/MultiQuest-HF31Z-R5-Release-win-x64.zip`
- 해시: `Publish/SHA256SUMS.txt`, `Delivery-SHA256SUMS.txt`
- 증거: `Execution/`, `Build/`, `Identity/`, `Integration/`, `Publish/`, `UI/`
- Tracker: `Tracker-R5.json`
- 커밋 초안: `Commit-R5.txt`

## 실측

- 시작: `2026-12-30T05:10:10.378Z`
- 종료: `2026-12-30T05:51:46.132Z`
- 관측 경과: 2495.754초
- 추천: MAI Code 2 XHigh · Precision · Director First
- 실제 모델·노력·크레딧: Unknown
