# MQ-08ABCDE R3 결과

- 상태: PARTIAL
- 기준: Manager `HTTP_Test` `7f29cd28159c163e83e3a9f2e5ee35686545e3b9`
- Agent 비교 전용: `43c164d7796374f8739d10970efc814192bc76f5`
- correlation: `9c3e04c3-44e1-4a9e-ac4b-ff7ec4e7d63d`
- feature run: `fa1f7d70-780e-4b06-a29a-b17f54db9889`

## 구현

R3의 15개 경로를 Manager에 적용했다. 교사용 화면은 기존 `Devices` 행과 `RtspTileViewModel`을 그대로 사용하면서 표시만 `ClassroomWall`에 재배치한다. 자연 정렬과 안정 ID 타이브레이크, 1~32대 배치, 확대, 선택 유지와 시각적 Tab 순서를 분리했다.

`ClassroomTarget`은 행 객체, DeviceId, host, port, 표시 이름, classroom revision을 함께 고정한다. XR 체험·스마트팜·두뇌·코딩·영어·액티비티·앱 종료 경로는 전송 직전에 현재 행과 신원을 다시 대조한다. 선택 기기가 이탈하거나 다른 연결로 교체되면 실패 또는 취소하며 전체 명령으로 확대하지 않는다.

확대는 `WallFocus`와 레이아웃만 변경한다. 13대 실제 키보드 시험에서 생성된 tile/player/media는 각각 13개, 해제는 0개였고, 16대에서는 각각 16개, 해제 0개였다.

## 검증

- WallChecks: `WALL PASS 504`, `TARGET PASS 21`, `SCOPE PASS 10`.
- Debug와 Release 빌드: 오류 0개. 최종 Release 경고 708개는 기존 프로젝트 경고다.
- Python: 30/30 PASS.
- MQ07 UI fresh: 7개 단계 모두 COMPLETE, 605.422초. dark13은 13/13 복구다.
- MQ07 XR fresh: PerfChecks 59, XR03 18, COMPLETE.
- 실제 loopback WPF: 1/13/16대 모두 실제 RTSP 디코딩 PASS. 등록·연결·영상 수는 각 대상 수와 일치했다.
- 키보드: Space로 #01 선택, #03 확대와 원복, #03 추가 선택이 실제 handler를 거쳤다. 확대 전후 ActiveTile 13, Playing 13, Output 13, PendingRecoveries 0.
- 실제 대상: 13대 화면에서 #01만 선택한 뒤 영어마을 실행. 결과창은 대상 1대와 `Quest-Sim-11`만 표시했다. 통합 시험 모드에서 앱 종료를 실행하자 대상 1대만 접수되었다.
- XAML audit: label 205 ok, 0 review, 4 unknown; size/font/contrast의 inherited binding은 정적 확인 한계로 unknown 처리했다.

## 제한

- Node가 PATH에 없어 `test_visual.cjs`는 NOT_RUN이다.
- 100/125/150% DPI, 고대비, Tab/Shift+Tab 전체 경로와 일반 WPF `ConfirmStop`의 수동 아니요/취소는 NOT_RUN이다.
- Windows Security 승인, 실제 Quest/ADB, Unity, 외부 endpoint와 운영 계정·DB·설정은 범위 밖 NOT_RUN이다.
- 통합 모드는 `ConfirmStop`을 건너뛰며 이번 loopback에서 확인한 명령 대상은 1대였다.
- 실제 모델, 노력 수준, 크레딧과 계정별 사용량은 런타임에 노출되지 않아 Unknown/null이다.

구현과 승인 범위의 자동·loopback 검증은 완료했으나 요구 목록의 수동 DPI/고대비/전체 Tab 경로가 NOT_RUN이므로 전체 상태는 PARTIAL이다.

## 보존 범위

Agent, Unity, MQ07, ADB, 운영 DB/설정, 사용자 창과 다른 저장소는 변경하지 않았다. 커밋, stage, Push, PR, merge, 배포, reset, clean, stash를 실행하지 않았다. `AddDeviceWindow.xaml.cs`의 CP949 binary hunk는 텍스트 재저장하지 않았다.

상세 데이터는 `tests.csv`, `metrics.csv`, `timeline.csv`, `Checklist.csv`, `ui-runtime.csv`, `changes.txt`, `Interruption.md`, `UI-Handoff.md`, `manifest.csv`를 따른다. 원본 RTSP snapshot과 C# 보고서는 `../local`에만 보존한다.
