# Guard 실기 후속 시험

| 항목 | 기록 | 상태 |
|---|---|---|
| OFF confirmed diagnose | broadcast 1, new passthrough evidence, return | Mock PASS / 실기 NOT_RUN |
| ON diagnose | broadcast 0, keep background | Mock PASS / 실기 NOT_RUN |
| CT conflict/PID mismatch | broadcast 0, unknown UI | Mock PASS / 실기 NOT_RUN |
| 4초 mixed sample | unknown maintained, no resend | Fixture PASS / 실기 NOT_RUN |
| 003728 freeze | 00:41:47~49 request one | Raw 233 rows PASS / player NOT_RUN |
| 120s cooldown + 30s clean | bytes/frames advancing, rearm once | Fixture PASS / timer-player NOT_RUN |
| other device | displayed delta >0, recovery 0 | 20대 integration excludes Monitor / NOT evidence |
