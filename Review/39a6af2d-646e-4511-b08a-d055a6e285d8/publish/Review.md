# MQ-08 HF31E 20대 Windows 기록 부하 비교

- 시험용 폴더: `C:\Users\PC\Desktop\MQ20-Field-ed944f94`
- 실행 EXE: `C:\Users\PC\Desktop\MQ20-Field-ed944f94\MultiQuest-Management.exe`
- 자동 기록 만료 KST: `2026-12-29 12:03:38`
- Windows 상위 결과: `F:\MQ-HF31E-Results\39a6af2d-646e-4511-b08a-d055a6e285d8\LoadCheck-2269ac1da7d2415eba9a0e7a20f6bd3d\results.json`
- 전달 판정: `READY`
- 정상 종료 자동 저장: `C:\Users\PC\Downloads\MultiQuest-Test-MQ-20261228-121952-f43177ab.zip`
- 강제 종료 복구: `C:\Users\PC\Downloads\MultiQuest-RECOVERED-MQ-20261228-122120-4f94ba1f.zip`
- 실제 손실된 표본 수: `0`

- 적용: `MQ20-Ready` 내부 ZIP 2개와 `Apply.py` 해시가 일치했고 HF31E는 Manager 2개 경로에 `APPLIED 2/2`됐다. Agent는 수정하지 않았다.
- 빌드: 패키지의 `ContentRendered` 핸들러가 `Task` 반환으로 최초 `CS0407` 2건을 냈다. 이벤트 시그니처만 `async void`로 보정했다. 다음 실패는 소스와 무관한 누락 BAML `BG1002` 10건이었고 `--no-incremental`로 0오류/642경고 Release를 생성했다.
- RecorderCheck: manual/timer/window_closed 각각 10 synthetic rows, writer failure, 이중 finalization, ZIP 재파싱, threads/handles가 통과해 `STORAGE_ONLY_PASS`다.
- 시험용 사본: Release 전체를 Desktop GUID 폴더에 복사하고 `Watch31E/MQWatch.exe`를 publish했다. watcher smoke는 종료 0, DLL 소스/사본 SHA-256이 일치한다. 자동 기록 플래그는 이 사본에만 있다.

## 실제 WPF 자동 기록 출고 검증

- 정상 종료: PID 37076, Watcher 37936. 버튼을 누르지 않았고 자동 기록은 00:06에 확인됐다. LIVE는 5초 동안 samples 37→42, watch 37→41로 증가했다. 51.945초 후 창을 정상 닫아 `MultiQuest-Test` ZIP을 생성했고 `automatic=true`, `reason=window_closed`, samples 52, drop 0, watch 51행, last sample `ms=51199`다. `.part` 잔류 0.
- 강제 종료: PID 28604, Watcher 41292의 실행 경로·시작 시각·명령 인수를 대조한 뒤 60초 이상 자동 기록 후 Manager PID만 종료했다. Watcher가 `RECOVERED` ZIP을 생성하고 종료했다. samples 61행, 최대 간격 1091ms, last `ms=60141`, 종료 전 42.638ms에 기록되어 실제 미보존 1초 주기 표본 0개다. ZIP은 samples/pc/watch/run 4항목, JSON 오류 0, `.part` 잔류 0.
- 기존 9개 비활성 프로세스 객체와 사용자 프로세스는 종료하지 않았다. 시험 프로세스와 Watcher 모두 최종 종료됐고 시험 경로 활성 Manager/Watcher는 0개다.

## Windows 벤치 6회

| mode | 2회 CPU | 평균 CPU %p | 평균 CPU ms/s | Manager ms 평균 | Watch ms 평균 | Watch private max |
|---|---:|---:|---:|---:|---:|---:|
| baseline | 0.006506 / 0 | 0.003253 | 0.651 | 7.812 | 0 | 0 |
| recorder | 0.065085 / 0.039083 | 0.052084 | 10.417 | 125 | 0 | 0 |
| both | 0.169355 / 0.123644 | 0.146500 | 29.300 | 179.688 | 171.875 | 10.512 MiB |

- CPU 차이: recorder-baseline `+0.048831%p`, both-recorder `+0.094416%p`, both-baseline `+0.143247%p`.
- 순서: `baseline,recorder,both,both,recorder,baseline`. 음수 차이 없음. 첫 판정 오류는 PowerShell 5.1의 파이프 역직렬화였고 기존 JSON을 재실행 없이 다시 읽어 `VALID=True`를 확인했다.
- recorder/both 원본 ZIP 4개는 모두 entries 3, samples 14, pc rows 3, dropped 0, reason manual이며 누락/오류 0이다. Linux `measurement.json`은 Windows CPU 결과에 합산하지 않았다.

## 범위

- 이 결과는 실제 Windows 저장기와 watcher 프로세스의 합성 입력 비교다. RTSP, 20대 실제 UI/영상, 종료 압축/Quest/ADB/화면 FPS는 측정하지 않는다.
- `MQWatch` 종료, RECOVERED ZIP은 smoke/모의 기반이므로 실제 강제 종료 PASS가 아니다. 사용자 자료나 이전 PID는 삭제하지 않았다.
- 대표님은 `C:\Users\PC\Desktop\MQ20-Field-ed944f94` 전체 폴더를 전달받아 EXE만 실행하고 닫는다. 정상 결과는 `C:\Users\PC\Downloads\MultiQuest-Test-*.zip`, 감시 복구는 `MultiQuest-RECOVERED-*.zip`, 진행 백업은 `MultiQuest-LIVE-*`다. 원본은 `%LOCALAPPDATA%\MultiQuest Management\FieldRuns`에 남는다.
- stage, commit, Push, PR, 설치, 방화벽/권한 변경, Agent 수정, ADB/기기 조작은 실행하지 않았다.
- 실제 모델, 노력 수준, 비용은 세션에서 노출되지 않아 Unknown/null이다.
- 출고 전 실제 WPF 자동 시작·정상 종료·강제 종료 복구가 모두 PASS이며 전달 가능한 상태다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T030541605Z-bb57debf-1332-45fb-a700-db53aa68d80d.json`
- 최종 WPF Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T032407428Z-00d4b2b2-2668-489d-b0d1-a7d273ade9cf.json`
