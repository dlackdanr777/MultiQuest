# MultiQuest 프로젝트 특수 지침

이 문서는 MultiQuest에만 적용되는 특수 규칙이다. 사용자 전역에 설치된 중앙 공통 개발
지침을 함께 적용하며, 공통 C# 스타일과 범용 Git 규칙을 이 파일에 중복 작성하지 않는다.
요청 범위와 충돌하는 경우 제품 기능보다 사용자 명시 요구와 안전성을 우선한다.

## 프로젝트 범위

- 솔루션은 루트의 `MultiQuest-Management.sln`이며 실행 프로젝트는
  `MultiQuest-Management/MultiQuest-Management.csproj`이다.
- 대상은 .NET 8 Windows WPF와 Windows Forms 혼용 프로그램이다.
- 주요 UI는 `MainWindow`, `DeviceWindow`, `SettingWindow`, `ProgressWindow`,
  `RtspMirrorWindow`, `UpdateWindow`와 대응 XAML로 구성된다.
- 연결 조정, 업데이트, RTSP 품질, 설정, HTTP Agent 호출은 각각
  `QuestFleetCoordinator`, `UpdateService`, `RtspQualityManager`,
  `SettingsServices`, `AgentApi`의 기존 책임을 따른다.

## WPF UI 스레드

- `Control`, `Window`, `DispatcherObject`, 바인딩 속성, WPF 컬렉션은
  `Application.Current.Dispatcher`가 액세스할 수 있는 UI 스레드에서만 변경한다.
- 작업자 스레드와 `await` 완료 지점에서 UI를 갱신할 때 `Dispatcher.InvokeAsync`
  또는 동일한 기존 디스패치 헬퍼를 사용한다. 작업자 스레드에서 동기 `Dispatcher.Invoke`로
  UI 스레드를 기다리지 않는다.
- 여러 UI 대상을 한 번에 갱신하는 경우 작은 단위의 반복 호출보다 디스패처에 한 번
  묶어 전달한다. 고빈도 연결 상태·진행률 갱신은 마지막 유효 값만 유지하는 방식으로
  합친다.
- `Dispatcher.CheckAccess()` 결과나 호출 스레드를 추측하지 말고, UI 접근 코드가
  보장되는 진입 지점을 명확히 한다.

## 비동기 작업과 생명주기

- UI 스레드에서 파일 I/O, 네트워크, 프로세스 대기, 포트 스캔, 기기 호출은 동기
  `.Result`, `.Wait()`, `Thread.Sleep()`으로 블로킹하지 않는다. 해당 경계는
  `async`/`await`와 취소 가능한 API를 사용한다.
- `CancellationToken`을 지원하는 I/O에 토큰을 전달하고, 창·기기·작업별 취소 토큰을
  연결하는 경우 늦게 완료되는 작업이 새 상태를 덮어쓰지 않도록 한다.
- 취소 토큰으로 예상 가능한 `OperationCanceledException`은 호출 컨텍스트에 맞게
  처리한다. 다른 예외를 취소로 숨기거나 광범위하게 무시하지 않는다.
- 생성한 `CancellationTokenSource`는 교체 전에 취소하고 사용 완료 후 해제한다.
  `CancellationToken.None`은 UI 수명이나 작업 수명이 적용돼야 하는 곳에 무조건
  사용하지 않는다.
- 이벤트 핸들러의 `async void`는 가능한 한 UI 이벤트에서 작은 진입점으로 제한하고,
  실제 비동기는 예외 처리가 가능한 `Task` 메서드에 둔다.

## 이벤트, 타이머, 해제

- Window, Timer, 프로세스, 네트워크, 미디어 객체의 이벤트는 등록 위치와 수명에
  맞춰 정확히 한 번 해제한다. 로드·재진입·재시도 때 동일 핸들러가 중복 등록되지
  않게 한다.
- `DispatcherTimer`는 생성 직후 수명 소유자를 명확히 하고, Window `Closed` 또는 해당
  기능 종료 시 Tick 해제와 `Stop()`을 수행한다. 타이머 재시작은 중복 인스턴스를
  만들지 않는다.
- `IDisposable`/`IAsyncDisposable` 리소스는 소유권이 확인된 위치에서 해제한다.
  `Process`, `Stream`, `HttpResponseMessage`, CancellationTokenSource, 미디어 객체,
  임시 파일을 일반 성공·취소·예외 경로 모두에서 정리한다.

## 외부 프로세스

- ADB, scrcpy, FFmpeg, MediaMTX 및 향후 외부 도구는 앱이 직접 시작한 프로세스인지
  PID, 시작 정보, 소유 토큰으로 추적한다. 이름만으로 찾은 프로세스를 강제 종료하지
  않는다.
- ADB server나 사용자가 실행한 기존 프로세스처럼 다른 프로그램과 공유될 수 있는
  프로세스는 이 앱이 소유한 명시적 연결·세션이 없는 한 종료하지 않는다.
- 앱 소유 프로세스는 취소 후 정상 종료를 먼저 요청하고 제한 시간을 두어
  `WaitForExitAsync`로 대기한다. 전체 프로세스 트리 강제 종료는 소유권이 명확한
  경우의 최후 수단이다.
- 프로그램 또는 소유 Window 종료 시 타이머와 비동기 작업을 취소하고, 소유 프로세스와
  통신 스트림을 정리한다. 앱 종료를 지연시키는 무기한 대기는 허용하지 않는다.

## 다중 기기와 경합

- 최대 20대 동시 연결을 전제로 네트워크·연결·포트 스캔 작업에 유한 동시성 제한을
  둔다. 21대 이상 입력은 초과 차단 시험에서만 사용한다. 기존 등록 정보는 삭제하지 않는다.
  기기 수에 비례한 무제한 Task, Timer, 소켓, UI 갱신을 만들지 않는다.
- 연결 상태, 작업 취소, 프로세스/세션 참조, 마지막 오류는 기기별 안정 식별자로
  격리한다. 한 기기의 해제·재연결이 다른 기기의 상태나 취소 토큰을 변경하지 않게
  한다.
- 연결 해제와 재연결은 기기별 직렬화 또는 세대 번호를 사용해 경합을 방지한다.
  취소된 이전 작업은 세대·연결 식별자를 다시 확인한 뒤 UI 또는 공유 상태를 갱신한다.
- 주기 상태 갱신은 기기별 제한을 유지하고 UI 반영은 병합한다. 실제 UI 지연이나
  처리량 문제를 해결할 때는 측정된 병목을 기준으로 변경한다.

## 보존 범위와 아키텍처

- 기존 XAML 구조, 시각 디자인, 스타일, 리소스 키와 인터페이스 흐름을 유지한다.
  환경 정리 작업에서 XAML 디자인이나 제품 기능을 바꾸지 않는다.
- 기존 창·서비스·조정자 구조와 공개 API를 존중한다. 단순한 환경 문제를 이유로 전체
  리팩터링, 클래스 분할, 네임스페이스 변경, 의존성 추가를 하지 않는다.
- 업데이트 정책, GCS URL, `UpdateService`, `UpdateWindow`, `version.txt`,
  `edition.txt`, 설치 동작을 요청 없이 변경하지 않는다.
- `Images`, XAML 리소스, `LibVLCSharp`, `VideoLAN.LibVLC.Windows`, `Zeroconf` 및 패키지
  설정을 실행 필수 자산으로 취급한다. 직접 보관된 외부 실행 파일은 위치와 추적
  상태를 확인 없이 삭제·이동하지 않는다.

## 검증과 Git

- `dotnet build` 정적 빌드 성공과 실제 Quest 기기 연결·ADB/scrcpy/RTSP/FFmpeg
  동작 검증은 별도로 보고한다. 기기를 제어하지 않은 경우 실기기 검증으로 표현하지
  않는다.
- 환경·지침·ignore 작업은 제품 소스와 XAML을 바꾸지 않는다. 빌드 후
  `.vs`, `obj`, 프로젝트 산출물, NuGet 복사본이 새 Git 변경으로 나타나지 않는지
  확인한다.
- 사용자 승인 없이 커밋, Push, 병합, PR 생성, 배포, 업데이트 업로드, 설치 파일
  게시를 하지 않는다. 기존 사용자 변경과 추적되지 않은 실행 파일을 보존한다.
