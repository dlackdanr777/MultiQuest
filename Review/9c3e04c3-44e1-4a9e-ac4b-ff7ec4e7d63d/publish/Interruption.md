# 중단점과 해결

## I01 — 최초 C# 컴파일 오류

- 기대: R3 적용 후 Manager Debug가 0 오류로 빌드.
- 증상: `ClassroomAccessibleName`의 초기 문자열 결합 구문에서 컴파일 오류.
- 원인: 따옴표가 포함된 한국어 자동화 이름 문자열을 잘못 결합했다.
- 수정: 문자열 보간 의존을 제거하고 일반 문자열 결합으로 변경했다.
- 재검증: Debug와 Release 최종 빌드 모두 0 오류.

## I02 — XAML 자동화 이름 review 2건

- 기대: 버튼의 접근 가능한 이름에 review 0.
- 증상: `UpdateWindow.xaml`의 동적 Content 버튼 2개가 audit에서 review.
- 원인: 동적 Content만으로는 정적 자동화 이름을 확정할 수 없었다.
- 수정: Skip과 Action에 고정 `AutomationProperties.Name` 추가.
- 재검증: label ok 203→205, review 2→0, unknown 4.

## I03 — 16대 좁은 타일의 등록 번호 미표시

- 기대: 16대에서 #01~#16이 모두 표시.
- 증상: 초기 threshold 350에서 일부 협소 타일의 등록 번호가 숨겨졌다.
- 원인: 표시 조건이 실제 13/16대 타일 폭보다 컸다.
- 수정: 조건을 220으로 좁히고 실제 16대 화면에서 #01~#16을 다시 확인했다.
- 재검증: 16대 loopback PASS, CreatedTiles/Players/Media 16, Disposed 0.

## 제한으로 분리한 항목

- UIA `Click`는 CheckBox의 보이는 상태를 바꾸었지만 WPF `Click` handler는 실행하지 않았다. 실제 Space 입력은 handler와 ScopeText를 갱신했으므로 CUA의 입력 전달 경로 차이로 기록했다.
- Node는 PATH에 없어 `test_visual.cjs`만 NOT_RUN이다.
- Windows Security와 권한 승인은 자동 조작하지 않았다.

위 항목들은 모두 최초 원인과 실제 수정 또는 명시적 NOT_RUN으로 분리했으며, 실패를 최종 PASS에 숨기지 않았다.
