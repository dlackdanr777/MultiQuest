# MQ-08 UI 인계

## 창 책임

- `MainWindow`: 교실 선택, 확대, 명령 대상, 타일 배치와 상단 운용 도구를 소유한다.
- `ClassroomWall`: 기존 presenter만 측정·배치하며 `Devices`와 VideoView를 생성·파괴하지 않는다.
- `MainWindow.Classroom`: 대상 snapshot, scope text, target fencing, focus, 확인 목록을 소유한다.
- `DeviceWindow`: 개별 기기 진입과 현재 선택 객체의 동일성을 유지한다.
- `SettingWindow`/등록 도구: UI 대상 변경과 별개이며 기존 내보내기·가져오기·취소 정책을 유지한다.

## 유지 계약

- `Devices` 원본 순서와 `DisplayNumber` 등록 번호를 유지한다. 화면 정렬은 PerfMath.Sort와 안정 ID로 계산한다.
- `PART_MirrorHost`, `RtspTileViewModel`, MediaPlayer와 네트워크 세션을 재배치 중 재생성하지 않는다.
- 확대는 화면 소유권과 탭 순서만 변경하며 명령 대상은 변경하지 않는다.
- 동일 이름은 등록 번호와 안정 ID로 구분한다.
- 선택 기기가 이탈하면 명령을 취소하고 전체 대상로 확장하지 않는다.
- 1/2/4/8/13/16대는 실제 또는 정적 배치 조건으로 확인한다. 17~32대는 WallChecks 배치 계약에 한정한다.

## 실제 관찰

- #01 Space 선택: `앱 대상 선택 1대`, `앱 종료 · 1대`.
- #03 확대: `앱 대상 선택 1대 · 확대 기기 제외`; tile/player/media 생성·해제 변화 없음.
- 확대 해제 후 #03 Space 추가: `앱 대상 선택 2대`, `앱 종료 · 2대`.
- 13대에서 #01만 선택하고 영어마을 실행: 결과창 대상 1대, `Quest-Sim-11`.
- 통합 mode의 종료: 대상 1대만 요청 접수, 다른 12대에는 전송하지 않았다.

## 다음 UI 작업 시 확인

- 100/125/150% DPI와 고대비에서 타일 레이블, 메뉴, scope text와 개인 창 레이아웃.
- Tab/Shift+Tab 전체 이동과 확인 목록 진입·복귀.
- 선택 중 이름 초기화, 동일 IP 변경, 연결 해제, 재접속, callback 지연, 정렬 직후 클릭.
- 일반 WPF에서 ConfirmStop 기본 아니요, 취소, 표시 이름 변경, 연결 변경 시 전송 0건.
- 실제 사용자/운영 기기 연결 전 target fencing과 sink 집합을 다시 증명.
