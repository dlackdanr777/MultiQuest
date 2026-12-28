# MQ-08 HF31B 시작 안내와 부하 계측

- 결과: Manager 8개 경로에 HF31B를 적용해 원본 최종 14/14 해시를 검증했다. Agent 3/3 경로는 이미 postimage여서 소스 변경과 APK 재빌드가 0건이다.
- 예외 처리: 직접 preflight는 CP949 `StartupProfileProbe.cs`의 LF 해시 `73a92aae…` 때문에 중단했다. CP949→UTF-8 후 해시는 패키지 전해시 `ec4bb616…`와 일치했고, 격리 clone에서 `APPLIED 14/14, files written: 8` 및 `ALREADY_APPLIED 14/14`를 확인했다. 검증 postimage를 원본에 반영하며 CP949/173 CRLF를 보존했고 의미 해시는 `05e2a27f…`다.
- 빌드: Manager Release는 오류 0개, 경고 642개로 성공했다. Agent APK는 기존 MQ20 Release를 재사용했고 패키지 `tdg.MultiquestAgent`, `51/0.1.50`, ARM64, 기존 서명 인증서와 동일하다.
- UI: 일반 Manager에서 시작 안내는 최종 `최대 대수 추정 보류`로 전환했고 CPU/네트워크 미확인, 960×540·10fps, 30초 안정 확인, 현장 예상치와 20대 중 작은 값 문구를 표시했다. 8대 시작 안내는 나타나지 않았고 창 자동 종료 뒤 상단 권고가 유지됐다. 초기 1.2초 `잠시만 기다려 주세요` 중간 프레임은 소스에서 확인했지만 접근성 캡처에는 늦었다.
- Recorder: PID 21132에서 24.356초, 25 sample/0 drop을 기록했다. `pc.jsonl` 5행 모두 `threads=35~39`, `handles=1217~1293`이며 누락 0, ZIP 3개 항목 재파싱 오류 0이다. 표시 영상은 0/2대였고 영상 PASS가 아니다.
- 종료: PID/CIM 조회와 HF31 실행 경로가 모두 0, 단일 인스턴스 Mutex가 없음으로 정상 종료했다. 30대 명령 상한, 실행 동시성 16, 종료 동시성 8은 유지됐고 `MQ_HF31_AVCODEC2=1`은 Integration Test에서만 적용된다.
- 미검증: 실제 20대 현장, 30대 추가 부하, Quest/ADB, APK 설치·배포, 영상 품질과 초기 중간 프레임 접근성 캡처는 실행하지 않았다.

## 산출물

- Manager Release 전체: `F:\MQ-HF31B-Results\ed11c47d-0a93-4c2c-8755-92c6f7a00754\Manager-Release`
- Manager EXE SHA-256: `3E6854117A74BE6ACEFE4A9EAC43792966C7B5FA60587DBB25B1FAE0F9A96ED2`
- Manager DLL SHA-256: `B7D6CE400873CAD6CC70F68FF5CAFB1F0BE1FABF68958E23505EBC58EC75D2E9`
- 재사용 APK: `F:\MQ-HF31B-Results\ed11c47d-0a93-4c2c-8755-92c6f7a00754\MultiquestAgent_release_v0.1.50.apk`
- APK SHA-256: `666417BE848E3F368D786820CC3D6B467B006E7F2E2C8355CBB33742AE30FA28`
- Recorder ZIP: `C:\Users\PC\AppData\Local\MultiQuest Management\FieldRuns\MQ-20261228-112549-c637d1d0.zip`
- Recorder ZIP SHA-256: `A979EF329C37E1CDE4F5957DF77CF7CCDF4F48AD848ED218C0EDA632C286A802`

## 작업 경계

- Agent 소스와 제품 소스를 별도 보완하지 않았다. Manager 8경로 외에는 Git 소스 변경이 없다.
- stage, commit, Push, PR, 배포, 설치, ADB, 방화벽/권한 변경, 기존 프로세스 강제 종료를 실행하지 않았다.
- 실제 모델, 노력 수준, 비용은 세션에서 노출되지 않아 Unknown/null로 기록한다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T022847619Z-c44c53c9-66df-4e88-ac76-a001dbc7f3ad.json`
