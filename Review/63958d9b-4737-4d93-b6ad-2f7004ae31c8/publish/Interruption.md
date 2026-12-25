# MQ-PERF-02N 중단 기록

- 시각: 2026-12-25T23:36:16.440724Z
- 중단 주체: 사용자
- 방식: 실행 폴더 STOP 파일을 생성해 다음 안전 지점에서 정상 중지
- 종료 상태: STOPPED / 종료 코드 0
- 관찰: active 30,920초, ticks 2,062, checks 121, ok 120, errors 1, missing 0
- 직전 성공: build d7fff1588d5544a1b883159ff68b1f78의 window_ok
- 실패 1건: e5dea1f…의 20분 미만 valid 기대값 오류. 직접 replay 후 해결.
- 미달: 43,200초/2,880 ticks/46,080 rows/168 checks/2,688 windows 미완료
- 중단 후 residual runner process 0개; samples.db integrity ok
- 데이터 삭제·재시작·시간 합산·검사 완화 없음
