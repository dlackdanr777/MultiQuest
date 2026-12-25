# MultiQuest 통합 테스트

관리자 프로젝트와 MultiQuestAgent를 한 PC에서 반복 검증하는 도구입니다.
기본 가상 기기 통신은 `127.0.0.0/8`에만 바인딩하며 운영 등록 파일이나
실제 Quest를 자동으로 변경하지 않습니다.

## 상시 미러링 및 격리 시험

제품은 품질을 계속 관측하지만 품질 저하만으로 수신을 중단하지 않습니다.
관리 연결, 원본 인코딩 증가, PC 디코딩/표시, 화면 내용 변화는 각각 별도로 확인합니다.
정지 화면 재전송은 새 원본 영상의 근거가 아닙니다.

- `--mq-test-mode --mq-test-video-mode ProductTile --mq-test-product-tile-stage Video`
  에 `--mq-test-long-receive-isolation`, 고유 `--mq-test-data-root`와
  `--mq-test-manifest`를 지정합니다. `android-emulator` 두 대의 고유 DeviceId와
  서로 다른 네 개의 `127.0.0.1` HTTP/RTSP 포트를 지정합니다. 순서는 A, B입니다.
- 시험 시작 전에 전용 AVD 이름·serial·PID·포워딩·APK 해시와 Agent ID를 대조하고
  사용자가 각 기기에서 화면 공유에 직접 동의합니다. 동의가 없으면 시험을 보류합니다.
  Manager는 시작 시 대상을 고정하고 중복 ProductTile 실행을 차단합니다.
  다른 도구가 직접 보내는 HTTP 명령까지 차단하는 장치는 아닙니다.
- 두 기기의 원본 프레임 증가와 재생 증거가 확인되어야 `IsolationSeconds`가 시작됩니다.
  15~40분, 90~150분은 B의 PC 수신만 멈춥니다. 관리 polling은 유지합니다.
  50분 실제 B 송출 중지 버튼과 80분 stale/fresh 시작은 별도 시험자가 수행합니다.
  예상 밖 STOP은 재개하지 말고 로그와 `Video/receive.jsonl`을 보존합니다.
  명령 추적은 시험 Manager의 표준 오류를 실행별로 리디렉션합니다.
- `--mq-test-product-tile-stage Diagnostic`은 실제 진단 기호와 제목을 여러 타일에
  순환 적용하고 첫 완전 렌더를 `<test-data-root>\Screenshots\diagnostic-layout.png`에
  한 번 저장합니다. 제품 실행에는 이 시험 훅을 적용하지 않습니다.

### 실물 Quest 미착용 확인 (승인된 시험 기기만)

1. 동일 LAN에서 사용자 동의 후 초 단위로 글자와 색이 바뀌는 XR 장면을 띄웁니다.
   착용 상태로 1분간 원본·PC 영상과 시계를 대조합니다.
2. 센서나 절전 정책을 바꾸지 않고 벗은 뒤 화면 꺼짐 전후를 관찰합니다.
   앱 일시정지, compositor 출력, 잠금, MediaProjection 종료, 인코더 및 RTSP 상태를
   확인 가능한 범위에서 분리합니다. 확인할 수 없는 신호는 미확인으로 남깁니다.
3. 다시 착용해 같은 세대인지, 새 동의가 필요한지와 영상 복귀 시간을 기록합니다.
   PC에서 장면의 시계와 색 변화가 계속 확인될 때만 미착용 실영상 유지로 판정합니다.
   마지막으로 명시적 STOP 후 재검색으로 송출이 재개되지 않는지 확인합니다.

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
| `18-RunLocalVideoIntegration.cmd` | 동의 없이 loopback RTSP/H.264 실제 Manager 디코딩 |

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

## 동의 없는 로컬 실제 영상

Android/Quest의 MediaProjection 동의와 ADB forwarding 없이
Manager의 실제 LibVLC H.264 디코딩 경로를 검증할 수 있습니다.
TestTools는 결정적인 YUV420p 프레임을 로컬에서 생성하고 기존 FFmpeg
libx264로 Annex-B H.264를 인코딩한 뒤, C# loopback RTSP 서버가
RTSP-over-TCP/RTP로 전달합니다. 외부 송출 서버, UDP 포트,
방화벽 변경, 운영 Agent 권한 변경은 필요하지 않습니다.

```cmd
18-RunLocalVideoIntegration.cmd
```

기본값은 2대, 3분, `640x360-12`입니다. 환경변수로 대상을
바꿀 수 있습니다.

```cmd
set MQ_LOCAL_VIDEO_COUNT=16
set MQ_LOCAL_VIDEO_DURATION_SECONDS=180
set MQ_LOCAL_VIDEO_PROFILE=640x360-12
18-RunLocalVideoIntegration.cmd
```

240분 시험은 다음처럼 분 단위를 지정합니다.

```cmd
set MQ_LOCAL_VIDEO_COUNT=2
set MQ_LOCAL_VIDEO_DURATION_MINUTES=240
18-RunLocalVideoIntegration.cmd
```

명령줄 인자가 앞에 오므로 같은 실행에서 임시로 덮어쓸 수도 있습니다.

```cmd
18-RunLocalVideoIntegration.cmd --count 4 --duration-seconds 180
```

2대의 짧은 시험은 B만 RTSP 일시 중단, 네트워크 지연, 프레임 카운터 정체,
명시적 STOP과 fresh START로 검증하고 A의 Player 세대는 유지되는지
확인합니다. `--source-outage-seconds`를 지정하면 B만 5/30/120초
송출 중단하는 별도 시험으로 바뀝니다. 240분 N2 시험은 Manager의
15~40분, 90~150분 B 수신 격리와 50분 STOP, 80분 fresh START를 함께
사용합니다.

직접 송출기만 띄울 때는 TestTools 명령을 사용할 수 있습니다.

```cmd
dotnet run --project TestTools -- local-video ^
  --rtsp-port 24554 --duration-seconds 30 ^
  --profile 640x360-12 --source-id LOCAL-A ^
  --output TestResults\local-source
```

통합 결과에는 실제 `DecodedVideoBlocks`, `DisplayedPictures`,
Player 세대, RTSP client 수, 5초 간격 프로세스 자원 샘플,
`checkpoints.json`, `resource-samples.json`,
`performance-summary.json`이 기록됩니다. 외부 FFmpeg가 PATH에
없어도 기존 GOM 경로를 읽기 전용으로 탐색합니다. 명시 경로가
필요하면 `MQ_LOCAL_VIDEO_FFMPEG` 또는 `--ffmpeg`를 사용합니다.
이 시험은 실제 Android MediaProjection 동의, 권한, Quest 3
하드웨어/배터리/센서 동작을 검증하지 않습니다.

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
