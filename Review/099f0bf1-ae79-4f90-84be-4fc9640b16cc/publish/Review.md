# MQ-08ABCDE R3 후속 UI 검토

- correlation: `099f0bf1-ae79-4f90-84be-4fc9640b16cc`
- 기준: `HTTP_Test` `65867d9cb789bca42b06bfd48824e92fbc9b3175`
- feature run: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- 상태: PARTIAL REVIEW
- 제품·Agent 소스 변경: 0개

## 판정

사전 HTML `85cec4589e72eac4a4278175e9cc54c2d32b920b33c005785e8e37ea01c78830`의 10개 가설을 현재 소스와 대조했다. 실제 결함로 확정한 P1은 5건이다.

1. `DeviceWindow.StopAppBtn_Click`은 확인창 없이 종료 요청을 보낸다.
2. UI Automation Toggle는 체크 표시만 바꾸고 `PickDevice`를 실행하지 않아 상단 대상 수와 불일치한다.
3. 검색 취소·0건·영상 주소 없음은 이전 코딩 탭을 미러링으로 완전히 정리하지 않는다.
4. Agent의 명시적 이름 초기화는 `WallLabel`만 잠시 지우고 `Device.Name`을 유지해 타일·도움·메뉴 사이에 다른 이름이 동시에 보일 수 있다.
5. 일반 타일/도움의 수동 새로고침은 `allowManualStopResume: true`로 직접 중지한 캡처를 재개할 수 있다.

P2는 AgentOnly→Connected 최초 전이의 선택 revision, 검색/등록/명령 가능 수의 혼재, 16대 확대+도움의 작은 셀, 화면 복원 위치, 코딩 단원 오버레이의 포커스·번호·높이 등 5건이다. 설정 저장 안내는 P3이다.

## 실제 WPF 관찰

current-HEAD `65867d9`에서 IntegrationTests를 한 번 임시 빌드했고 13대 loopback을 실행했다. 실제 Manager 창은 100% DPI, 1920×1080 화면/1920×1032 work area에서 전체 화면을 CUA로 관찰했다. 이미지 원본은 CUA 세션 이미지 블록으로만 관찰되며 파일 저장 API가 없어 flat PNG로 대체 판정하지 않았다.

- 13대 배치는 5개 × 378×296, 4개 × 473×296, 4개 × 473×296이었다.
- UIA `Click`으로 #01을 켜면 `CheckBox Value:on`이지만 scope는 전체 13대 그대로였다.
- Space로 #01을 선택하자 scope와 종료 수가 1대가 됐다.
- #03 확대에서 scope는 `선택 1대 · 확대 기기 제외`, #03 단독 셀은 795×887, 나머지는 366×222가 됐다.
- 확대 해제 후 Space로 #03을 추가하자 scope와 종료 수가 2대가 됐다.
- 확대 전후 및 종료 시 lifetime은 tile/player 각각 13 생성, 0 해제, ActiveTile 13, PendingRecoveries 0이다.
- 코딩 탭에서 실제 UIA 트리는 `코딩 1단계`부터 `코딩 28단계`까지 28개 버튼을 노출했다.

## 시도 중 자연 보안 알림

실행 도중 Windows 보안 알림이 자연스럽게 나타났다. 자동 허용·취소는 하지 않았다. 방금 시작한 PID의 경로 역할은 `MQ08ReviewBuild`였고 path-key는 `7ACA6D7944DE`였다. 이전 실행 9개는 UNKNOWN이었다.

알림 발생 뒤 좌표 마우스 확인과 16대 새 실행은 안전하게 진행하지 않았다. 일반 WPF `ConfirmStop` 기본 아니요/Esc/닫기, 16대 확대+도움, 1280×750과 820×500 실제 조작, 검색 취소 0건/영상 없음, 이름 변경/30초 만료, AgentOnly→Connected, 직접 중지 후 새로고침은 미실행으로 분리했다.

## 기준 유지

- 메인 `ConfirmStop`은 통합 모드만 건너뛰고 일반 모드에서 Yes/No 확인 뒤 대상 row identity·revision·표시 이름을 다시 검사한다. 통합 stop PASS를 일반 확인창 PASS로 쓰지 않는다.
- `ClassroomTarget`은 선택 후 실제 명령 직전에 stable ID/host/port/revision을 fence한다.
- 화면 확대는 `Devices`와 RTSP player를 재생성하지 않았다.
- 메인 상세 창은 같은 `Devices` 소유권을 유지했다.

## 파일별 검토 결과

`findings.csv`에 P1/P2/P3, 증상, 실제/정적 판정, 파일·행, 최소 수정 방향을 기록했다. `tests.csv`는 RUN/NOT_RUN을 분리하며, `metrics.csv`와 `timeline.csv`는 CUA·loopback 결과만 기록한다. 기존 16대 결과와 HTML 계산은 각기 BASELINE/SIMULATED로 표기했다.
