# Android Emulator 통합 테스트

## 현재 PC 진단

`09-CheckEmulator.cmd`는 다음 항목을 확인합니다.

- CPU 논리 코어, 전체/사용 가능 RAM, Commit, 디스크 여유 공간
- Android SDK, ADB, Emulator, AVD Manager, SDK Manager
- 설치된 `x86_64` 시스템 이미지
- API 34 우선 사용 가능 여부와 설치된 API 37 fallback
- `emulator -accel-check`, AEHD/WHPX 가속 상태
- Agent APK의 ARM64 전용 `libadb.so` 및 테스트 APK 분리 조건
- FFmpeg/FFprobe/MediaMTX 별도 준비 상태

현재 회사 PC에는 가속 드라이버가 없고 API 34 이미지가 없습니다.
API 34는 다음 패키지를 사용자 라이선스 동의 후 설치합니다.

```cmd
"%ANDROID_HOME%\cmdline-tools\latest\bin\sdkmanager.bat" "system-images;android-34;google_apis;x86_64"
"%ANDROID_HOME%\cmdline-tools\latest\bin\sdkmanager.bat" --licenses
```

도구가 사용하는 기본 AVD는 API 34가 있으면 API 34, 없으면 설치된 x86_64
이미지로 fallback합니다. BIOS, Hypervisor Platform, 보안 설정, PATH,
방화벽은 자동 변경하지 않습니다.

## AVD와 실행

```cmd
set MQ_EMULATOR_COUNT=2
10-PrepareTestAvd.cmd
11-StartEmulator.cmd
12-InstallAgent.cmd
13-RunEmulatorIntegration.cmd
16-StopTestEmulators.cmd
```

`MQ-Test-01`부터 `MQ-Test-16` 이름만 생성하거나 수정합니다. AVD root는
`TestResults\AndroidAvd` 아래로 고정하며 기존 `%USERPROFILE%\.android\avd`
AVD는 읽거나 변경하지 않습니다. 각 AVD는 별도 userdata를 사용하며 2 vCPU,
1.5GB RAM, 720x1280, 오디오 비활성화로 시작합니다.

가속기가 없을 때 소프트웨어 TCG를 명시적으로 시험하려면 현재 CMD에서만
다음 변수를 설정합니다.

```cmd
set MQ_ALLOW_SOFTWARE_EMULATOR=1
17-RunEmulatorQuick.cmd
```

TCG가 부팅되지 않으면 2분 제한 뒤 BLOCKED로 기록하고 Job Object와 ADB
forward를 정리합니다. 실제 D/E 검증 PASS로 기록하지 않습니다.

## 실제 APK

`12-InstallAgent.cmd`는 기존 Gradle Wrapper로 다음 빌드를 실행합니다.

```cmd
gradlew.bat assembleDebug -PmqEmulatorBuild
```

이 속성은 Emulator x86_64 설치를 위해 현재 Kotlin 코드에서 로드되지 않는
ARM64 전용 `libadb.so`만 테스트 Debug APK에서 제외합니다. applicationId,
서명, 권한, 일반 Debug/Release APK 구성은 유지합니다. 네이티브 파일이 없는
APK 여부와 설치·실행·HTTP를 별도로 검사합니다.

`adb install` 성공만으로 완료하지 않고 다음을 확인합니다.

- `MainActivity`/AgentService 실행
- localhost forwarded `GET /status`
- 실제 DeviceId와 API 버전
- ANDROID_ID 독립성
- 이름 저장 후 앱 재시작과 DeviceId/이름 유지
- MQ-03B 진단 정책
- RUNNING일 때 encodedFrameCount 증가
- 포워딩된 RTSP TCP 연결

MediaProjection 승인이 없는 경우 D HTTP는 계속 검사하고 E RTSP는 SKIP으로
구분합니다. 승인창은 자동 우회하지 않으며 화면 표시 모드에서 사용자가
직접 승인합니다.

## 포트와 관리자 연결

`MQ-Test-N`은 다음 PC 포트를 사용합니다.

- Emulator console: 5600부터 짝수 증가
- HTTP: 19001부터 증가 → Android 18080
- RTSP: 20001부터 증가 → Android 8554

포트 사용 여부를 먼저 검사하며 해당 테스트 serial이 만든 forward만
종료 시 제거합니다. `adb kill-server`나 다른 장치 forward 일괄 삭제는
하지 않습니다. 실제 USB Quest/스마트폰은 상태 변경하지 않습니다.

테스트 manifest는 `deviceId`, HTTP endpoint, RTSP endpoint를 분리해
동일 `127.0.0.1` 포트만 다른 기기 병합을 막습니다.
`AgentApi`, `AgentIdentityMatcher`, `ConnectionDiagnostics`와 WPF 테스트
모드의 실제 발견 경로를 그대로 사용합니다.

## 혼합 및 부하

| 모드 | 실제 APK | 가상 Agent |
| --- | ---: | ---: |
| Quick | 1 | 0 |
| Standard | 2 | 14 |
| Heavy | 4 | 12 |
| Extended | 8 | 8 |
| Full | 최대 16 | 0 |

```cmd
14-RunHybridIntegration.cmd
15-RunEmulatorStress.cmd
```

부하 테스트는 1→2→4→8→12→16 순서로 진행합니다. 사용 가능 RAM 4GB 미만,
물리 메모리 85% 이상, Commit 90% 이상, 전체 CPU 90% 이상 또는 디스크
10GB 미만이면 다음 단계를 시작하지 않고 안정적인 최대 대수를 기록합니다.

## 결과 등급

- A: MQ-03A 가상 HTTP
- B: 로컬 RTSP
- C: 실제 Quest
- D: Emulator 실제 APK HTTP
- E: Emulator 실제 APK RTSP

환경 검사·AVD 준비·APK 빌드와 실제 실행 여부를 분리합니다. 실제 Emulator가
실행되지 않았다면 D/E를 완료로 보고하지 않습니다.
