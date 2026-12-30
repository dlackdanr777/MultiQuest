# MultiQuest HF32 Windows 검증

## 판정

상태는 `PARTIAL_WITH_NOT_RUN`이다. 제공된 HF32 바이너리 패치는 `HTTP_Test`
`9e3a6292f87e16eda5f08f9b31162b075a31e1bd`의 깨끗한 원본에 한 번 적용했다.
핵심 빌드, Replay, 기존 회귀, Identity, 20대 통합, loopback 영상과 실제 WPF
UIA는 통과했지만 DWM 녹화 파일, 추가 해상도/DPI/고대비, en-US 실창, 실기기는
직접 증거를 확보하지 못했다.

## 기준과 적용

- Development-Rules `main`은 `0e5b2fe6a9e8f3b65e0d8e3dd0d9714705b3f930`,
  설치본은 v1.14.42다.
- Manager 원본과 원격 `HTTP_Test`는 모두 기준 SHA이며 적용 전 status는 깨끗했다.
- `MultiQuest-HF32.patch` SHA-256은
  `fba668e7642b5a8bee485dfdef8c2805d78f1e60367125c7d43dc32733892ffe`다.
- 격리 clone과 원본에서 apply, reverse-check, `Patched.sha256` 31/31을 확인했다.
  Windows checkout의 CRLF 변환 때문에 텍스트 19개를 kit의 LF/BOM 바이트로
  정규화했다. PNG 12개는 적용 즉시 원본 바이트와 일치했다.
- 제품 diff는 수정 17개, 신규 C# 2개와 PNG 12개다. 버전 파일은 변경하지 않았다.
- Agent, 구버전 호환 브랜치, 사용자 데이터는 건드리지 않았다.

## 빌드와 회귀

| 범위 | 결과 |
|---|---|
| 원본 Debug/Release | PASS, 오류 0 |
| HF32 Replay | PASS 8693: Catalog 1260, Wall 700, Selection 302, Routes 1488, Battery 4487, Passthrough 360, Mock 48, Video 48 |
| R5 Replay/Window/Gate | PASS: Replay 382, Window Axis 1944/Caption 180/Native 22, Gate 85 |
| Field/Timing/Pair/Pixel | PASS: Field5 35, Timing 12, Mock ADB 34, Diagnostics 1537, Pair 14, Pixel 35 |
| 회귀 | PASS 13287, Grid 3200 + 33600 |
| Identity | PASS 115/115 |
| 통합 20대 | PASS 18/18 |
| 수량 경계 | 0/21/30 모두 종료 코드 2 |
| win-x64 self-contained | Debug/Release 각각 1779 파일, ZIP CRC/추출 PASS, 추출 실행 exit 0 |

R5 회귀 추출기는 최초 실행에서 HF32 신규 `_catalogVisible`, `AdventureBoard`
참조가 Fixture에 없어 컴파일에 실패했다. 복사본 Fixture에 관측용 stub 2개만
추가해 동일 13287 판정을 다시 통과했다. 이 시험 수정은 원본 제품에 적용하지
않았다. 최초 publish는 `win-x64` RID target이 없어서 NETSDK1047로 실패했으며,
프로젝트 단위 RID restore 후 두 구성 모두 통과했다.

## Windows WPF와 영상

현재 Windows 환경은 1920×1080, 96 DPI(100%), 일반 대비다.

- 1/4/7/8/10/16/20대 loopback RTSP가 모두 PASS했다.
- 각 실행의 제품 PNG 수는 기기 수와 일치했다.
- 모든 실행에서 `CreatedPlayers=CreatedMedia=ActiveTileCount=기기 수`,
  `PlayerSessionGeneration=1`, `IsPlaying=true`, `IsFrozen=false`,
  `NativeDecodedAndDisplayed`였다.
- 8대 UIA는 3열 3+3+2이며 타일은 `560×251`로 동일했다. 오른쪽 하단
  위치는 비워져 있었다.
- 20대는 5열 타일이며 제품 출력 크기는 `360×175`로 동일했다.
- 1대 표시 프레임 661, 4대 659~670, 7대 578~587, 8대 2580~2737,
  10대 667~724, 16대 642~902, 20대 662~1043을 기록했다.
- 4대에서 미러링↔XR를 30왕복, 총 60회 전환했다. 마지막에 플레이어/미디어/타일은
  모두 4개, 세대는 1, 표시 프레임은 1892~1931이었다. 표시 전환만으로 재생
  세션을 재생성하지 않았다.
- Release 4대에서 최대화/복원 버튼을 30회 전환하고 캡션 더블클릭을 수행했다.
  Release 기록 버튼은 UIA에 없었고, 모의 영상은 계속 복귀했다.

20대 `ManagerPrivateMaxBytes`는 1,039,347,712B, `ManagerWorkingSetMaxBytes`는
852,615,168B, 최대 handle은 5912, 최대 thread는 845였다. 이는 이 loopback
환경의 단일 측정치이며 다른 환경의 성능 보장으로 일반화하지 않는다.

## XR 카탈로그

8대 실제 WPF에서 `XR 체험 10`과 PNG 그림 10개를 확인했다. 6번 브레인팝은
4개 하위, 7번 스마트팜은 3개 하위로 열렸다.

Quest-Sim-08과 Quest-Sim-04 두 대만 선택한 뒤 영어마을을 한 번 눌렀을 때
`desk-dispatch.jsonl`은 없었고, 두 번째 클릭에서 정확히 1개 dispatch가 생성됐다.
기기 ID는 선택 2대만 포함됐다. 실행 결과 창 뒤에 미러링 타일이 유지됐으며
플레이어 세대는 1이었다. 에디션 차단, 코딩 28×4, 영어 전체 자막, 난이도와
실제 Quest 앱 실행은 실제 Agent/실기기 없이 판정하지 않는다.

## 미실행과 제한

- `820×500`, `1280×720`, `1366×768`, 125/150/200% DPI, 고대비, ko/en 동시
  시각 비교는 NOT_RUN이다. en-US 시도는 시험 인스턴스 수명/교체 때문에 UIA
  bind 전에 종료되어 PASS로 기록하지 않았다.
- Game Bar 단축키와 30회 크기 전환은 실행됐지만 새 MP4가 생성되지 않아 DWM
  녹화, 흰/검은 프레임, 잔상, 이전 타일 침범은 NOT_RUN이다. VLC snapshot과 UIA
  정지 컷만으로 플리커 해결을 확정하지 않는다.
- 여러 소유창, 장문/작은 화면, F11/Esc 전체 시나리오, 종료 승인/취소 경합,
  ID 교체·이름 변경·검색·단절의 전체 WPF 조합은 NOT_RUN이다.
- 실제 배터리 잔량 변화와 예측 정확도, 실제 Quest 앱·Agent 실행, ADB/scrcpy,
  설치, 배포는 NOT_RUN이다.
- Release/Debug의 FieldRuns 백업 파일 실행과 다운로드 내 저장은 실기기
  관측이 아니므로 검증하지 않았다. 제품 코드와 기존 백업 호출부는 유지됐다.
- 실제 model, effort, credits는 runtime이 제공하지 않아 Unknown이다.

## 산출물

- 최종 patch: `publish/evidence/patch/MultiQuest-HF32.patch`
- 공유 증거: `publish/evidence/`, `publish/manifest.csv`, `publish/tests.csv`
- Debug/Release ZIP과 원본 실행 로그: `local/packages/`, `local/execution/`
- Debug SHA-256:
  `282D0B45A8D13606350F6DE89D549EF605F440E18CA3338783C94535E6DC9B04`
- Release SHA-256:
  `78511734C92BF70470C2D0BB3762AE1FA1DD1A84FA2EB440162A23D5A58AC5C1`
- commit, push, PR은 수행하지 않았다. 원본은 HF32와 Review 증거만 미커밋이다.
