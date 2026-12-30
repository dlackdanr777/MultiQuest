# HF31Z 실기 후속 시험

| 항목 | 기록 | 상태 |
|---|---|---|
| build 53145330044500520 PT OFF→ON | log [CT], independent, Home, guard, menu, actual background | NOT_RUN |
| PT ON 유지 | 오류 해결 OFF-only, broadcast 0 | 가상 PASS / 실기 NOT_RUN |
| Candidate-only | estimated state, action disabled | parser PASS / 실기 NOT_RUN |
| R6 OFF/ON 5구간 | candidate 5/5, approval 0/5 | 합성 PASS / 원본 ZIP BLOCKED |
| 003728 | first request 00:41:47~49, one only | fixture PASS / 실기 NOT_RUN |
| recovery after 120s + clean 30s | second request rearmed | fixture PASS / WPF NOT_RUN |
| 20-device isolation | selected device only, other display deltas >0 | WPF loopback PASS |
| ADB focus/home/panel/identity | no KEYCODE if uncertain | Mock PASS / 실기 NOT_RUN |
