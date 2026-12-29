# MQ-HF31X-R6 / HF31Y

## 결과

- R5 완료 커밋 위에 Manager `Manager.patch`, Agent `Agent.patch`를 각각 1회 적용했다.
- Agent `/status`의 `classroomDisplay.auto31q.thermalHold`를 Manager가 hot/cooling/unknown/clear로 해석한다.
- thermalStatus 3 이상에서 자동 화면 유지 release 요청을 내고, 안전 표본이 30초 연속되는 동안 cooling을 유지한 뒤 재요청한다.
- HF31Y BootReceiver는 잠금 중 요청을 보관하고 unlock/update에서 최대 3회 서비스 시작을 요청하며 SecurityException에서 중단한다.
- 관리 서비스가 이미 시작됐거나 캡처가 정상인 경우 불필요한 capture pause/clear를 건너뛴다.

## 검증

- Manager synthetic: 13,287/13,287 PASS
- XAML/브랜드/배터리 template: 16개 XAML PASS
- Manager 원본 Debug/Release: 오류 0
- Identity: 115/115
- Integration: 1/10/20대 각각 18/18
- 0/21/30대: 모두 제품 기동 전 종료 코드 2
- Agent thermal JVM: 480초 가상 시간, 60 renewals, 열 방출·재가열·30초 냉각 PASS
- HF31Y Boot JVM: lock boot/update, unlock, duplicate, retry 3회, missing ACK, denial, manual stop, healthy capture PASS
- Gradle JVM: 179/179, 실패/오류/skipped 0
- Debug/Release Kotlin compile: exact-source 격리 clone PASS
- 실제 WPF 1대: hot/cooling/clear 캡처, Displayed +724, 최종 RTSP client 1, pending recovery 0
- 실제 WPF 10/20대: 첫 기기만 열 보호가 표시되고 나머지 타일 계속 증가. 20대 최종 RTSP client 1, 모든 기기 표시 증가 18~52
- test-owned Manager PID 33172만 경로/생성시각 대조 후 강제 종료

## 보강

- 기존 Identity 픽스처 2곳에 실제 R6 응답 계약 `ReportedFields["battery"]`를 추가했다. 제품 동작 완화나 검사 삭제는 없다.

## 제한

- 1920×1080/100% DPI 실제 화면만 확보했다. 1366×768, 125/150/200% DPI, 멀티모니터는 NOT_RUN이다.
- 실제 Quest 발열, 근접센서 복귀, 절전, 센서/배터리 방전, APK 설치·ADB·업로드는 NOT_RUN이다.
- R6 화면 요청/권장 문구는 실제 100% 화면에서 확인됐지만 전체 시각 매트릭스는 UNVERIFIED다.
- 최신 Rules는 사용자 지정 1.14.39 이후 remote HEAD `75143f42d932d338c6156a80abed06e116597e08`의 1.14.41이다.

## Git

- 두 저장소 모두 미stage/미commit/미push 상태다.
- 실행 중인 기존 Manager/gradle/harness 프로세스는 종료하지 않았다.
