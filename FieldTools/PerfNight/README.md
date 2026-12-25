# MQ-PERF-02N · 12시간 기록

개발 PC에서 실행할 독립 러너다. 실기기, WPF, 영상 송출, 운영 장부를 열지 않는다. Python 3.11 표준 라이브러리와 .NET 8 SDK, Manager가 이미 쓰는 Microsoft.Data.Sqlite 8.0.34를 사용한다. 수업 PC에 설치할 필요가 없다.

## 시작

Manager 루트의 PowerShell에서 실행한다. 아래의 $r 전체 경로를 보관한다. 별도 터미널에서 Python을 계속 실행해도 된다. 승인된 실행 정책을 유지한다.

```powershell
$tool = Join-Path $PWD 'FieldTools\PerfNight'
$r = Join-Path $env:LOCALAPPDATA ('MQPerfNight\'+[guid]::NewGuid().ToString('N'))
$r
python -B "$tool\test_night.py"
& "$tool\Publish-Check.ps1" -Run $r
python -B "$tool\night.py" "$r"
```

시작 후에는 같은 경로로 상태를 확인한다. 빌드 불가 시에도 참조 기록은 가능하다. 실행 폴더에는 본인이 만든 빌드만 넣는다. ready.txt를 직접 수정하지 않는다.

```powershell
Get-Content "$r\status.json" -Raw -Encoding UTF8
Get-Content "$r\events.jsonl" -Tail 5 -Encoding UTF8
```

- 15초마다 가상 16대의 현재 상태를 SQLite에 기록한다. 30분 단위로 장애 대상 기기를 바꾼다. 표본 2개가 모이면 초기에 검사하고 이후 5분 단위로 실제 Manager 계산·버전 장부·ZIP 코드를 별도 DLL 프로세스에서 대조한다. 임시 DB에 같은 trial을 두 번 써 중복을 검사한다. WPF의 Dispatcher, Agent, RTSP, 실제 성능·발열·배터리 및 이미지 렌더 검증은 포함하지 않는다.
- status.json의 active는 계측 초, ticks는 묶음 수, ok는 C# 성공 수, missing은 참조 전용 수다. synthetic_trends는 중복되지 않는 30분 묶음의 가상 평균이다. 시계열의 Utc는 합성 기준일이며 실제 사건 시각은 상태 파일과 실행 기록을 사용한다.
- 검사가 실패하면 해당 빌드는 보류하고 failed-번호.json을 보존한다. 코드가 바뀐 후 같은 $r에 Publish-Check.ps1을 다시 실행하면 다음 체크포인트에서 새 빌드를 읽는다. 이전 실패는 남는다. 원인 수정 후 격리된 사본에서 dotnet PerfNight.dll 실패입력.json으로 반례만 확인할 수 있다. 예전 결과를 덮어쓰지 않는다.
- STOP이라는 빈 파일을 실행 폴더에 만들면 다음 안전한 지점에 중단한다. 사용자 중단 후 자동 재개 금지. 재개가 허용된 경우에만 STOP 파일 이름을 바꾸고 같은 명령 뒤에 --resume을 붙인다. 확인된 실행 공백은 별도로 기록한다. 느린 검사, 절전, 저장소 부족, 전원·세션 종료 등으로 운영 시간이 달라질 수 있다. 중복 실행은 OS 잠금으로 차단한다. 강제 종료 시 RUNNING 표기만으로 실행 여부를 판단하지 않는다.
- 43,200초, 2,880묶음, 46,080행, 168회 전부 성공, 무결성 및 이력 조건이 충족돼야 SYNTHETIC_PASS다. 중단·누락·실패가 있으면 PARTIAL이다. 종료 코드만으로 성공 처리하지 않는다. 빌드가 달라졌으면 최종 빌드 단독 12시간을 입증하지 않는다. 다른 시험과 시간 합산 금지.
