# R5 실기 후속 시험표

| 항목 | 기록할 값 | 상태 |
|---|---|---|
| 정상 종료 | 마지막 keep/end 시각, release 요청, 센서 복귀 | NOT_RUN |
| PC 강제 종료 | 마지막 요청 시각, 16초 후 링크 해제, 25초 deadline, 센서 복귀 | JVM PASS / 실기 NOT_RUN |
| 상태 조회만 지속 | hold 나이, 만료 시각, release 1회 | JVM PASS / 실기 NOT_RUN |
| Agent 서비스 재시작 | persisted owned 정리, pending callback 제거 | JVM PASS / 실기 NOT_RUN |
| 즉시 재실행 | 새 boot/session, 구 세션 거부, 유지 재개 | 가상 PASS / 실기 NOT_RUN |
| 사용자 중지 | keep 거부, resume 후 신규 hold | JVM PASS / 실기 NOT_RUN |
| 저전력 15→0→15 | 충전 권장 표시, end/release 0, 영상 진행 | 가상 PASS / 실기 NOT_RUN |
| 절전/센서 복귀 | 요청 송신 시각, 실제 복귀 시각, 절전 시간 | NOT_RUN |
| 열/연결/신원 보호 | 발열, 네트워크 단절, ID/revision 거부 | 가상 PASS / 실기 NOT_RUN |

실기에서 센서 복귀는 `automation_disable` 송신만으로 판정하지 않고 실제 착용/화면 상태와 시각을 별도 확인해야 한다.
