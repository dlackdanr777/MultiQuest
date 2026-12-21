# MultiQuest 통합 테스트

관리자 프로젝트와 MultiQuestAgent를 한 PC에서 반복 검증하는 도구입니다.
기본 가상 기기 통신은 `127.0.0.0/8`에만 바인딩하며 운영 등록 파일이나
실제 Quest를 자동으로 변경하지 않습니다.

## 사전 준비

- Windows x64, .NET 8 Windows Desktop SDK
- Java 17 이상
- Android SDK Platform 35 및 Build Tools 35.0.0
- 선택: FFmpeg/FFprobe, ADB, 실제 Quest Agent

저장소가 분리된 PC에서는 다음 파일을 복사해 경로를 설정합니다.

```cmd
copy TestTools\multiquest-test-paths.local.cmd.example TestTools\multiquest-test-paths.local.cmd
```

설정 파일은 Git에서 제외됩니다. CMD는 공백과 한글이 있는 경로를
지원합니다. Java/Android 경로를 같은 CMD 프로세스에서만 사용하며
시스템 환경변수와 레지스트리는 변경하지 않습니다.

## 실행 메뉴

| CMD | 동작 |
| --- | --- |
| `01-CheckEnvironment.cmd` | 필수/선택 도구와 SDK를 검사 |
| `02-BuildAll.cmd` | 관리자와 Agent의 Debug/Release 빌드 |
| `03-RunRegression.cmd` | 기존 관리자 30개, Agent 22개 회귀 |
| `04-StartSimulator.cmd` | 독립 가상 Agent 실행 |
| `05-RunIntegration.cmd` | 1~32대 HTTP 계약, 16대, 식별·상태·명령 테스트 |
| `06-RunNetworkFaults.cmd` | 지연, timeout, 연결 끊김, JSON/HTTP 오류, stale generation |
| `07-RunRealDevice.cmd` | 명시한 실제 Quest 읽기 전용 검사 |
| `08-RunAllTests.cmd` | 환경부터 결과 저장까지 순차 실행 |
| `09-CheckEmulator.cmd` | SDK, 이미지, 가속, 자원, AVD 준비 상태 |
| `10-PrepareTestAvd.cmd` | MQ-Test-01~16 생성/설정 |
| `11-StartEmulator.cmd` | 테스트 AVD 명시 실행 |
| `12-InstallAgent.cmd` | 실제 Debug APK 설치 및 HTTP 연결 |
| `13-RunEmulatorIntegration.cmd` | 관리자/실제 APK D 및 가능한 E 검증 |
| `14-RunHybridIntegration.cmd` | 실제 APK와 가상 Agent 혼합 |
| `15-RunEmulatorStress.cmd` | 1~16대 단계별 자원 보호 부하 |
| `16-StopTestEmulators.cmd` | 테스트 소유 AVD/forward 정리 |
| `17-RunEmulatorQuick.cmd` | 1대 자동 준비·실행·검증·정리 |

전체 실행:

```cmd
08-RunAllTests.cmd
```

시뮬레이터 옵션 예:

```cmd
set MQ_SIMULATOR_COUNT=32
set MQ_SIMULATOR_ADDRESS_MODE=device-loopback
04-StartSimulator.cmd
```

`same-ip`는 `127.0.0.1`에서 기기별 포트를 사용하고,
`device-loopback`는 기기별 `127.0.0.N` 주소와 같은 포트를 사용합니다.
기기의 수는 `1~128`에서 임의 입력할 수 있습니다. 제품은 현재 16대
동시 연결 정책을 유지하며 17대 이상은 테스트 용량 확인에만 사용합니다.

## 실제 관리자 테스트 모드

가상 Agent 매니페스트를 사용해 업데이트 창과 mDNS 외부 탐색을 건너뜁니다.

```cmd
MultiQuest-Management.exe --mq-test-mode ^
  --mq-test-manifest "%MQ_SIMULATOR_MANIFEST%" ^
  --mq-test-data-root "D:\MultiQuest-TestData\run-1"
```

창 제목에 `[TEST MODE]`가 표시됩니다. 설정, Agent 등록/백업, 시작 기록은
지정한 테스트 루트 아래에 저장되고 운영 `%LOCALAPPDATA%\MultiQuest Management`
경로를 읽거나 덮어쓰지 않습니다. 인자가 없으면 일반 실행 동작은 그대로입니다.

## 장애 시나리오

서버는 seed `303`과 고정 기기 순서를 기본값으로 사용합니다. 지원 장애는
100/500/1000/3000/5000 ms 지연, timeout, 연결 거절, 응답 중 종료,
간헐 응답 누락, 잘못된 JSON, HTTP 503, ID 충돌, IP/포트 교환, 절전,
화면 공유 상태, stale generation, 명령 응답 유실과 연속 클릭입니다.
테스트는 기기별로 장애를 주입해 정상 기기 응답이 유지되는지 확인합니다.

## 영상 검증 등급

- A: 가상 HTTP 상태만 검증
- B: 로컬 RTSP endpoint에서 FFmpeg가 실제 프레임 디코드 검증
- C: 실제 Quest RTSP와 프레임 증가 검증

```cmd
dotnet run --project TestTools -- video --rtsp "rtsp://127.0.0.1:8554/live/1" --profile 640x360-12
```

FFmpeg/송출 서버가 없으면 B는 `SKIP`으로 기록하고 나머지 테스트는 계속
진행합니다. 외부 송출 서버에 480x270/10fps, 640x360/12fps,
960x540/10fps, 960x540/15fps 중 하나를 지정해 별도 세션으로 공급하면
`--profile 480x270-10`, `640x360-12`, `960x540-10`, `960x540-15`로
ffprobe 메타데이터와 FFmpeg 디코드를 검사합니다. `08`에서는
`MQ_RTSP_TEST_ENDPOINT`와 `MQ_RTSP_TEST_PROFILE`을 설정하면 해당 검사를
자동 포함합니다. 가상 환경 CPU는 실제 Quest CPU·미러링 성능으로 보고하지
않습니다.

## 실제 Quest

먼저 실제 Agent 주소만 지정하면 읽기 전용으로 상태, API v7, DeviceId,
응답 시간, 프레임 증가를 검사합니다.

```cmd
set MQ_REAL_DEVICE_ENDPOINT=192.168.0.25:18080
07-RunRealDevice.cmd
```

상태 변경은 별도 명시 플래그가 필요합니다.

```cmd
07-RunRealDevice.cmd --allow-state-change --command restartcapture
07-RunRealDevice.cmd --allow-state-change --command setname --name "Quest Lab"
```

APK 교체, 앱 삭제, 데이터 초기화, 권한 변경, 서명 변경은 수행하지
않습니다. Quest가 없거나 endpoint가 없으면 `SKIP`으로 기록합니다.

## 결과

`TestResults\<실행ID>\`에 시나리오별 결과 JSON과 `summary.txt`가 저장됩니다.
결과에는 양쪽 Git SHA, 환경, 기기 수, PASS/FAIL/SKIP, HTTP 중앙값/P95,
발견·재연결 시간, 재시도, 프로세스 메모리/CPU, 종료 후 포트와 실패 사유가
포함됩니다. 테스트 산출물은 Git에서 제외됩니다.

## MQ-03B 연결 진단

관리자 타일과 단일 기기 창에서 정상 영상 대신 연결 문제 안내가 표시될 때
기기 번호, 상태 아이콘, 선생님용 원인과 조치를 확인할 수 있습니다.
`다시 연결`은 ID 충돌, 절전, 권한 승인, 자동 복구 중에는 비활성화되고,
`상세 정보`에서 API 버전, 최근 응답 시간, 프레임 상태, capture 복구 상태를
확인할 수 있습니다. 복사 내용의 DeviceId는 기본적으로 마스킹됩니다.

여러 기기가 동시에 끊어지면 개별 팝업 대신 하나의 공통 안내가 표시됩니다.
`05-RunIntegration.cmd`는 기존 HTTP 통합 10개에 진단 정책 29개를 추가로
실행하고, `06-RunNetworkFaults.cmd`는 기존 네트워크 장애 5개를 유지합니다.

Android Emulator 상세 절차와 A-E 검증 구분은
[EMULATOR.md](EMULATOR.md)를 확인합니다. `08-RunAllTests.cmd`에서는
`MQ_RUN_EMULATOR=1`일 때만 17번 Quick을 추가 실행합니다.
