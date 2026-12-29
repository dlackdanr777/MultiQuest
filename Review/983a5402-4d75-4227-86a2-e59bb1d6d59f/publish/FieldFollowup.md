# R6/HF31Y 실기 후속 시험표

| 항목 | 기록할 값 | 상태 |
|---|---|---|
| severe 열 상태 | thermalStatus, thermalHold, 마지막 keep/end | JVM/Manager 가상 PASS, 실기 NOT_RUN |
| 30초 냉각 | safe 표본 간격, 30초 시각, keep 재요청 | 가상 PASS, 실기 NOT_RUN |
| 재가열 | safe→hot 전환, 새 release 1회 | JVM PASS, 실기 NOT_RUN |
| 1대 과열/20대 | 다른 19대 영상·명령 영향 0 | 가상 WPF 20대 PASS, 실기 NOT_RUN |
| 화면 유지 요청/켜짐/새 프레임 | command, interactive, displayed delta 별도 | 가상 WPF 1/10/20 PASS |
| 앱 교체 | pending update, ACK, retry 3회 | JVM PASS, 실기 NOT_RUN |
| 잠금 부팅/해제 | device-protected pending, unlock event | JVM PASS, 실기 NOT_RUN |
| 정상 서비스 시작 | service ACK, HTTP 준비, RTSP 성공 | JVM 시작 접수 PASS, 실제 서비스 NOT_RUN |
| 캡처 정상 중 업데이트 | capture stop 0, pause 0, Agent 화면 호출 0 | JVM 정책 PASS, 실기 NOT_RUN |
| 권한/보안 거부 | SecurityException, manual 안내 | JVM PASS, 실기 NOT_RUN |
