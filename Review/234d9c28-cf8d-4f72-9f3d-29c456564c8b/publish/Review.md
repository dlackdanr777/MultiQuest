# MQ-HF31X R5 · 저전력 화면 유지와 세션 만료 경합

## 결과

- Manager `HTTP_Test` 기준 `32465bada7c649a91db4c1c611ee466cc4c7b8d9`에 R2→R5 누적 `Manager-With-R4.patch`를 적용했다.
- Agent `main` 기준 `e12d6b91cfba2c36669d850791ccc8a0aa8f21fc`에 `Agent.patch`를 적용했다.
- Development-Rules main 최신 확인 HEAD는 `4c8b619894b7340ed2b4f53b4d578b70e51bd943`이다.
- Agent `/status`의 `classroomDisplay.auto31q.lowBatteryHold=true`를 Manager가 저전력 지원 분기로 해석한다. 배터리 잔량 자체로는 end/release하지 않는다.
- 정상 end, 마지막 keep 후 25초 만료, polling callback 누락, 상태 조회만 지속, 네트워크 단절, 재연장, 늦은 세션, broadcast 예외 재시도, 서비스 재시작, 수동 중지/재개를 가상 시험했다.

## 검증

- Manager synthetic: 11,427/11,427 PASS, 저전력 620건 포함
- XAML/브랜드/배터리 template: 16개 XAML 구조 PASS
- Manager 원본 Debug/Release: 오류 0
- Identity: 115/115
- Integration: 1/10/20대 각각 18/18
- Agent 자체 JVM: 60 renewals / 480초 가상 시간, 12 `prox_close`, 조기 release 0
- Agent 확장 JVM: 15→14→10→2→1→0→15 유지, 서비스 재시작 정리, 수동 중지/재개 PASS
- Agent Gradle JVM: 179/179, 실패 0, skipped 0
- Agent Debug/Release compile 및 assemble: exact-source 격리 clone에서 PASS
- APK: versionCode 55, versionName 0.1.54, minSdk 29, compileSdk 35, arm64-v8a, APK v2 debug signing. Release도 debug key이므로 업데이트용이 아닌 test APK이다.
- test-owned Manager 강제 종료: harness PID 34672, child Manager PID 42960, 경로/생성시각 대조 후 해당 PID만 종료. 다른 Manager 0개 변경.

## 환경/테스트 제한

- 원본 Agent `app/build`의 기존 `R.jar` 삭제 잠금 때문에 원본 Gradle assembly는 시작 단계에서 실패했다. 원본과 격리 clone의 R5 파일은 SHA256 1/1 동일했고 clone compile/test/assemble이 통과했다.
- 기존 HF31V UIAutomation harness는 R4 체크박스 자동화 이름을 찾지 못해 화면 자동화 단계에서 timeout했다. 정상 실행 중 영상 데이터는 Displayed 1162, Lost 0, RTSP client 1, snapshot 6건을 기록했다.
- 실제 Quest, 근접센서 복귀, 절전 복귀, 방전 시험, APK 설치, ADB, 업로드, 배포는 NOT_RUN이다.
- `lowBatteryHold`가 없는 구형 Agent는 15% 미만에서 유지하지 않고 업데이트 안내를 유지한다.

## Git

- Manager/Agent 변경은 미stage/미commit/미push 상태다.
- reset, clean, stash, 사용자 프로세스 종료, ADB, 설치, 배포를 사용하지 않았다.
