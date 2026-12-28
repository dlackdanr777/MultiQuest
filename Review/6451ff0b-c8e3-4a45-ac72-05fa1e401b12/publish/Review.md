# MQ-08 현장 통합판 HF30 + Field Recorder + Detail800

- 결과: `MQ20-One` 사전 검사와 `Apply.py --apply`가 `APPLIED 13/13, files written: 6`으로 성공했다. 최종 확인은 `ALREADY_APPLIED 13/13`이며 Manager/Agent 모두 `git diff --check`가 통과했다.
- 기준: Manager HEAD `af31767ed6e80a411b159dcc53c4e3d8efb59b3c`, Agent HEAD `b7b1d8b168c5b6b25b11c7815303b3dd9c40e4d4`. Manager와 Agent의 기존 작업 변경은 패키지 적용기로 보존했다.
- 빌드: Manager Release는 오류 0개, 경고 642개로 성공했다. Agent Release는 `BUILD SUCCESSFUL in 46s`로 성공했고 Kotlin 미사용 값 경고 2건이 있었다.
- 호환성: Agent APK는 `tdg.MultiquestAgent`, 버전 코드 51, 버전 `0.1.50`, ARM64 `libadb.so` 포함, APK v2 서명 검증 통과다. 직전 MQ4312 B와 서명 인증서 SHA-256이 동일하다.
- Recorder: 운영 중인 Manager 프로세스 9개가 있어 일반 UI를 중복 실행하지 않았다. 10초 기록 후 ZIP/`run.json`/`samples.jsonl`/`pc.jsonl` 파싱은 첫 현장 기록으로 이관했다.
- 미검증: 실제 APK 설치, Quest 실기, Recorder 영상 증거, 20대 현장 결과는 실행하지 않았다.

## 산출물

- Release 전체 폴더: `F:\MQ20-Results\6451ff0b-c8e3-4a45-ac72-05fa1e401b12\Manager-Release`
- Manager EXE SHA-256: `8C67BA0A232BD11288FF7A428D74755AE793E4664F41DBA7A629203D9D6F931C`
- Manager DLL SHA-256: `84E7CBBD0306889EB19C03F7A34E8FE541172CF5E00F9DF18923E44BB73979B2`
- Agent APK: `F:\MQ20-Results\6451ff0b-c8e3-4a45-ac72-05fa1e401b12\MultiquestAgent_release_v0.1.50.apk`
- Agent APK SHA-256: `666417BE848E3F368D786820CC3D6B467B006E7F2E2C8355CBB33742AE30FA28`
- APK certificate SHA-256: `B25294F0154145E7F1DF9C0997864C1B18940439F4D9BCB23D84A25AB7B37CB4`

## 작업 경계

- stage, commit, Push, PR, 배포, 설치, ADB, 방화벽/권한 변경, 기존 프로세스 종료는 실행하지 않았다.
- 실제 모델, 노력 수준, 사용량/크레딧은 세션에서 노출되지 않아 Tracker에 Unknown/null로 기록한다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T020527022Z-d5c12924-1cae-48e9-9720-11938b1b58d3.json`
