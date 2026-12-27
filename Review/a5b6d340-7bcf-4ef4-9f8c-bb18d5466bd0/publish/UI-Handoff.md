# MQ-08 · 월요일 UI 착수 인계

## 범위와 근거

- 이 문서는 2026-12-26 기준 Manager `71c3f87857c1bafe66bdd162739addcd08435af6`의 실제 XAML/코드비하인드를 정적으로 대조한 인계다.
- `FieldTools/MQ07/handoff.py`의 최초 `ui-b7314a026b8f40eea797d99d001819cb.json`과 최종 `ui-df988098b5b74f7fbbfacde719c32f89.json`은 SHA-256이 동일하다. 두 파일 모두 `MultiQuest-Management` 아래 실제 XAML 12개, 이름·이벤트·바인딩·SHA를 기록했다.
- 실제 제품 XAML·플레이어·리소스는 변경하지 않았다. `FieldTools/MQ07/SlotLayout.cs`와 `Slots.html`은 MQ-08 설계용 합성 좌표 모델이며 제품 ViewModel이 아니다.
- 실제 DPI 100/125/150%, 포커스 이동, 타일 클릭, 1/2/4/8/13/16대 Windows WPF 화면은 장기 영상 시험과 자원 충돌 때문에 이번 세션에서 실행하지 않았다.

## 실제 메인 화면 소유권

- `MainWindow`이 `ObservableCollection<Device> Devices`를 소유하고 XAML `ItemsControl x:Name="Tiles"`가 `ItemsSource="{Binding Devices}"`로 직접 연결한다.
- `Tiles`의 실제 패널은 `UniformGrid Rows="4" Columns="4"`다. 현재 정렬은 컬렉션 삽입 순서이며 자연 정렬 또는 `ItemsControl` 안의 `Sort`가 없다.
- 각 `Device.ManagementNumber`는 `Devices.CollectionChanged` 때 현재 인덱스+1로 다시 지정된다. 이 값은 `DisplayNumber`로 표시된다. `ManagementNumber` setter는 `PropertyChanged`를 발생하지 않으므로 재정렬 직후 표시 갱신은 별도 계약이 필요하다.
- 전체 검색 결과는 `QuestAgentInfo`의 `DeviceId`, 그 다음 `Host`로 정렬하지만 그 순서가 이후 이름 변경·삭제·재발견에서도 계속 유지된다고 단정할 수 없다. 사용자 ID는 `Name`, 안정 식별자는 `AgentDeviceId`로 분리해야 한다.
- 타일 자체에는 선택 상태·키보드 포커스 상태·SelectedItem이 없다. `Open` 버튼만 단일 `DeviceWindow`를 연다.

## 타일에 유지할 계약

- 첫 행: 상태점, `DisplayNumber + Name`, `ConnectionStatusText`, 송출 상태.
- 우측: 배터리/충전, `Refresh`, `Open`, `Delete`.
- 본문: `PART_MirrorHost` 안의 `vlc:VideoView`와 `Rtsp.MediaPlayer`, 진단 오버레이, 재시도/중지/상세 버튼.
- 유지할 이벤트: `RefreshTile_Click`, `OpenDeviceBtn_Click`, `DeleteDeviceBtn_Click`, `OpenDiagnosticDetails_Click`, `StopTile_Click` 호출 경로.
- 유지할 리소스/키: `TileCard`, `NeonMini`, `Images/Battery.png`, `Text`, `Ok/Bad`, 진단 색상과 상태 trigger.
- `PART_MirrorHost` 이름은 제품/통합 시험에서 타일 단위 영상과 진단 오버레이를 찾는 연결점이므로 임의로 바꾸지 않는다.
- MQ-08에서 정렬을 도입해도 타일 생성 키는 컬렉션 인덱스가 아니라 `AgentDeviceId`를 써야 한다. 이름은 표시와 자연 정렬에만 사용한다.

## ViewModel과 LibVLC 소유권

- 메인 타일: `MainWindow`이 공유 `LibVLC`와 `RtspQualityManager`를 보유한다. 각 `Device`가 하나의 `RtspTileViewModel`을 소유하고, 그 모델이 자신만의 `MediaPlayer`·`Media`·health/statistics timer를 생성·해제한다.
- 장치 제거: `Devices.CollectionChanged` → `UnhookDevice` → `DisposeDeviceTile` → `RtspTileViewModel.Dispose`. 이것은 재생성 없는 임의 삭제나 컬렉션 재정렬과 구분되어야 한다.
- 개인 창: `OpenDeviceWindow`은 열려 있는 기존 창을 먼저 닫고 새 `DeviceWindow` 하나를 연다. 개인 창은 공유 `LibVLC`를 사용하지만 자신만의 `MediaPlayer`·`Media`를 소유한다.
- 종료 순서: `MainWindow.OnClose`가 `DeviceWindow`를 먼저 닫은 뒤 타일·`RtspQualityManager`·공유 `LibVLC`를 해제한다. MQ-08에서 이 순서를 깨면 공유 LibVLC 사용 중 해제 가능성이 있다.
- `RtspMirrorWindow`는 별도 `LibVLC`와 별도 `RtspTileViewModel` 컬렉션을 소유하며 Closing에서 전부 해제한다. 메인 `Devices`와 소유권을 공유한다고 가정하지 않는다.
- 재접속은 `Device.Rtsp` 교체 시 `FrozenDetected` 구독과 XAML `VideoView.MediaPlayer` 연결을 함께 갱신한다. URL만 바뀌는 경우 기존 Device 인스턴스와 같은 `AgentDeviceId`를 유지할 수 있다.
- DeviceId 충돌 객체는 `IdentityConflictMessage`를 갖고 RTSP를 시작하지 않는다. 정렬·선택 구현에서 충돌 행을 실제 유효 타일과 합치지 않는다.

## 선택·포커스·창 연결 제안

- `SelectedDeviceId`를 창/ViewModel의 별도 상태로 두고, 선택은 `AgentDeviceId`로 찾는다. 컬렉션 인덱스나 표시 번호를 선택 키로 사용하지 않는다.
- 정렬 전후 동일 키가 존재하면 컨테이너와 `RtspTileViewModel`을 보존한다. 같은 Device 객체의 `ItemsControl` 컨테이너 재사용은 구현 후 실제 WPF로 확인한다.
- 삭제는 선택 키가 사라질 때만 다음 유효 키로 포커스 이전한다. 수신 상태 갱신·이름 변경은 선택을 이동하지 않는다.
- `Open` 시 열려는 Device의 안정 키를 캡처한다. 비동기 지연 후 다른 Device 객체가 같은 이름을 사용해도 키가 다르면 연결하지 않는다.
- 단일 `DeviceWindow` 정책을 유지하거나 MQ-08에서 다중 창 정책으로 바꾸는 안은 별도 결정으로 분리한다. 이번 인계는 기존의 “새 창 열기 전 기존 창 닫기”를 기준으로 한다.
- `VideoView`는 Win32 airspace를 쓰므로 선택 테두리·포커스가 영상 위에 자연스럽게 표시되는지, 진단 오버레이와 겹치지 않는지는 DPI별 실제 실행에서 확인해야 한다.

## 기기 수 시나리오

| 기기 수 | 현재 제품 기준 | MQ-08 확인 |
|---|---|---|
| 1 | 4×4 고정 그리드에서 1번 칸, 큰 빈 공간 | 단일 타일 크기·중앙/좌상 규칙·영상 비율 |
| 2 | 1행에 2칸, 나머지 14칸 비움 | 나란히 확장할지 4×4 정적 칸을 유지할지 |
| 4 | 1행에 4칸 | 100/125/150%에서 헤더 버튼 잘림 |
| 8 | 4×2 사용 | 이름·배터리·Open/Refresh/Delete와 VideoView 최소 높이 |
| 13 | 4×4 중 3개 빈 칸 | 13번 위치, 선택·삭제·재발견 후 객체 보존 |
| 16 | 4×4 완전 채움 | 16대 최대 타일·네트워크 격리·DPI |
| 17+ | 현재 고정 4×4의 제품 범위 밖 실험 | 레이아웃 자동 확장, 플레이어 수명, 성능, 운영 정책을 별도 시험 |

## DPI별 통과 조건

- 100%, 125%, 150% 각각 창 초기 크기와 최소/최대화에서 `DisplayNumber + Name`이 잘리거나 겹치지 않는다.
- Refresh/Open/Delete, 배터리, 연결 상태, 진단 버튼의 키보드 탭 순서와 클릭 영역이 동일 의미를 유지한다.
- `VideoView` 바인딩이 타일 순서 변경·재발견·선택 이동 뒤에도 올바른 DeviceId를 가리킨다.
- `ItemsControl`의 재정렬 후 개인 창을 열면 선택된 타일의 DeviceId와 영상 스트림이 일치한다.
- 진단 오버레이와 `Open`/`Refresh`는 `VideoView` airspace 위에서 가려지지 않는다.

## 합성 SlotLayout과 실제 제품 차이

- `SlotLayout`은 1~32대×4개 화면 크기에서 면적 최대화, 공백 0, 자연 정렬, 중복 키 거부, 선택 유지와 좌표를 검사한다.
- 실제 `MainWindow.xaml`은 4×4 고정 `UniformGrid`이고 `SlotLayout`을 참조하지 않는다. 합성 레이아웃 PASS를 실제 WPF/DPI/객체 유지 PASS로 확장하지 않는다.
- 합성 자연 정렬 순서 `A-2, 02, 2, A-10, 빈 이름`은 MQ-08에서 제품 규칙 후보로 대조해야 한다.
- 17~32대는 배치·좌표 실험만이며, 플레이어 생성 수·네트워크 동시성·WPF airspace 실측을 보증하지 않는다.

## MQ-08 전 필수 확인

1. `AgentDeviceId` 기반 정렬/선택 상태 모델과 기존 `Devices` 컬렉션 동기화 방식을 정한다.
2. 4×4 고정과 1~16대 동적 크기 조정 중 하나를 선택하되 운영 최대 16대 정책과 일치시킨다.
3. 실제 100/125/150%에서 1/2/4/8/13/16대, 삭제·재접속·동일 이름/중복 ID·DeviceWindow 전환을 시험한다.
4. `RtspTileViewModel.LifetimeMetrics`, `ActiveTileCount`, 개인 창 생성/해제 수가 재정렬만으로 변하지 않는지 확인한다.
5. 제품 구현은 MQ-08에서 별도 시작하고 이번 MQ-07 도구·장기 영상 결과와 합치지 않는다.
