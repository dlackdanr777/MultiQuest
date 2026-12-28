# MQ-08 R4.3.12 결과 검토

- correlation_id: `ccbb7de2-11db-494c-992b-8236421aabde`
- feature_run_id: `34b7efd2-eec0-4689-8c8b-b4b25672c4e2`
- 판정: 소스/단기/8시간 합성 검증 `COMPLETE`; 실기 `UNVERIFIED`
- Manager: `HTTP_Test` `bdacc3705ef66332ffb00e871cf0477889ea69d6` (요구 4311 Git `cf0ea348...` 상위 반영 상태)
- Agent: `main` `35b2bc644943b1230d33e7fe94a82a981a50ce30` (요구 4311 Git `94d4d563...` 상위 반영 상태)
- 규칙: `065121e32a8242899b4c145473474b158cd949db`, 공통 v1.14.19 / AI v1.9.20
- 외부 결과 경로: `F:\MQ4312-Results\ccbb7de2-11db-494c-992b-8236421aabde`

## 적용

- ZIP SHA-256 `EBCD03E6EACAAF2F55753AA7D32EEB954CB2732C3AEEE6ACC86BA27644F1B222`, `sha256.txt` 15개 항목 일치.
- `Preflight412.py` 첫 실행은 Windows CRLF posthash 비교 때문에 `app/build.gradle post`에서 실패했다. 이 프로세스에만 `core.autocrlf=false`를 적용해 manifest의 LF 규칙으로 재실행했고 Agent 7경로/Manager 3경로 `Both OK`를 얻었다. 전역 설정과 제품 파일은 변경하지 않았다.
- Agent.patch, Manager.patch를 적용한 뒤 LF posthash, `git diff --check`, reverse check, 신규 파일을 확인했다. `AgentApi`는 기존 4311 7줄을 보존하며 width412 선택 필드로 `3 add/2 del` ASCII 변경만 이루었다.
- 4311 required438 6파일과 현재 HEAD/upstream, worktree/index를 byte 비교했다. 중복 적용 없음.

## 구현 검토

- Agent `Resolution412`는 800×448 1.05Mbps, 960×540 1.5Mbps, 1280×720 2.4Mbps만 허용하고 12초 보호, 20초 cooldown, 30초 제안 만료, stale/blocked/second-failure gate를 적용한다.
- MediaCodec 전환은 기존 projection/RTSP를 사용하고, 두 번째 hardware codec에서 SPS/PPS+IDR를 `commit412`에 검증한 후 claim한다. 실패 시 기존 surface 크기와 codec 복귀를 시도한다.
- 438/441 arbitration은 438 boost 또는 error 중 441 변경을 보류한다. OFF/STOP/세대/구독자 변화에서 `Resolution412.invalidate`를 호출한다.
- Manager는 실제 HWND px와 DPI 16:9 사용 폭, 연결 수, CPU, 안정 표본, lost/buffer/push/write/display 근거를 2표로 제한해 width412를 제안한다. 전체보기/일반 타일 분리와 최대 2대 resize slot을 사용한다.
- `AgentApi`는 width412가 없으면 기존 body를 그대로 보내고, 있을 때만 선택 필드를 추가한다. 구형 Agent 경로 호환을 유지한다.

## 단기 검증

- FieldCheck412: `9 checks OK`, `11 replay + 8 boundary cases OK`.
- Night412 `--self-test`: `8 gate cases OK`.
- Policy fast: 5760 ticks, 92160 rows, 5199 changes, `PASS`.
- Verify.ps1 AST: PASS.
- Agent: Resolution412Test 4/4, 전체 JVM 172/172, B JVM/Debug/Release true, A Release false PASS.
- Manager: Debug/Release 0 오류, Checks/Identity/Picture/Wall/Integration 회귀 PASS.
- 1대 60초, 13대 SleepGuard 60초, 16대 30초 모두 PASS. SleepGuard player/media 13→13, 신규 PLAY/CAPTURE 0.

## H264와 8시간 검증

- Python 3.15.3: `C:\Users\PC\AppData\Roaming\uv\python\cpython-3.15.3-windows-x86_64-none\python.exe`
- Node 18.13.0: `C:\Program Files\Adobe\Adobe Photoshop 2024\node.exe`
- 초기 FFmpeg 4.1에는 `ffprobe.exe`가 없어 H264Check가 종료 1로 차단됐다. 이 기록은 `blocked-before-night.json`에 보존했다.
- 신뢰 가능한 Gyan Dev Windows release essentials 9.1 ZIP을 공식 게시 SHA-256 `B9BBBB3ACECE000CBEEC994F856649354E52C773807841E78908374B24D658FD`와 대조해 통과했다. ffmpeg `ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07`, ffprobe `DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08`를 저장소 외부 `F:\MQ4312-Tools`에 보관했고 libx264 지원을 확인했다.
- `H264Check.py`는 `H264 PASS 300 transitions 3010 frames`, Night self-test는 `8 gate cases OK`로 통과했다.
- Night412 runId `caf17b136d4a4485832bd289c6d3f3cd`, Python PID 22932, owner shell PID 32284. 시작 `2026-12-27T15:16:32Z`, smoke 246.495초 PASS 후 8개 3600초 구간을 실행했다.
- 최종 `SYNTHETIC_PASS`. Wall 29,123.314초(8시간 5분 23.314초), 구간 합계 28,909.807초. 4/8/16/8/4/16/8/16대, 각 720 ticks/11,520 rows, 합계 5,760 ticks/92,160 rows가 모두 PASS했다.
- 8개 video result와 policy log가 각각 PASS했고 source/binary/policy drift 검사는 통과했다. 결과 SHA-256 `4C5C5AF7340E65A87AEB9B237302202B90BC7B9AC21F2F4F9777FCC47B6218AB`.

## A/B와 빌드 위치

- A Release: resolution=false, wake=true, adaptive=true, balanced/full — `F:\MultiQuest\MultiQuest\TestResults\MQ4312\A\MultiquestAgent-A-resolution-false-release.apk`, SHA-256 `C4777A3EBD0BE602E6253A99F4BDEB07FB43D9FAF946A94571BB83BFFD3C3A64`.
- B Release: resolution=true, wake=true, adaptive=true — `F:\MultiQuest\MultiQuest\TestResults\MQ4312\B\MultiquestAgent-B-resolution-true-release.apk`, SHA-256 `BBFEE3E2AD81BBBEF52C27B216283DDDCA8B2C75850A8FAE264E8DDE6DD1D375`.
- B Debug: `F:\MultiQuest\MultiQuest\TestResults\MQ4312\B\MultiquestAgent-B-resolution-true-debug.apk`, SHA-256 `062AAB53D16A2DED75347EA1425671A40B5D0FDAE08A21BBAA530A2E55E90BF9`.
- A/B 공통 package `tdg.MultiquestAgent`, v51/0.1.50, ARM64 `libadb.so` 1개, 동일 signer SHA-256 `b25294f0154145e7f1df9c0997864c1b18940439f4d9bcb23d84a25ab7b37cb4`.
- Manager Release: `F:\MultiQuest\MultiQuest\TestResults\MQ4312\Manager\build\Manager-Release`, DLL SHA-256 `03871C17C0B06A003264A844F75EA33A65637396C2126A6737423BA10C76427B`.

## 미검증

- 8시간 결과는 합성 loopback+policy 실행이다. 실제 Quest 단일 8시간, 16대 교실, 전력·thermal·무선은 이 시험이 증명하지 않는다.
- 실제 Quest resolution switch, 2코덱 메모리·펌웨어, rollback, SPS/PPS/IDR, 125/150% DPI, PIP·40초 장면, 화질/배터리/CPU/thermal은 `UNVERIFIED`.
- 실제 A/B FieldLab, ADB/설치/권한/방화벽/프로세스 종료/배포는 수행하지 않았다.
