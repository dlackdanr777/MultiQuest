# MQ-07A~E 변경별 시험과 장애 재검증

Windows 대화형 데스크톱, .NET 8 SDK, Git, Python 3.10 이상을 사용한다. 실제 영상은 FFmpeg와 MQ-06Z1의 verify_gate 및 해당 Manager·시뮬레이터 변경이 필요하다. 기존 Z1 시험이 끝난 후 Manager 루트에서 실행한다. 동시에 실행하는 다른 러너·제품을 자동 종료하지 않는다. MQ07의 파일 잠금은 MQ07끼리만 공유한다.

## 실행 방법

기본은 계획 출력이다. 실행하려면 --run을 붙인다. --fresh는 기존 결과를 읽지 않고 시험하며 .NET 증분 빌드는 유지한다.

```powershell
python -B FieldTools/MQ07/test_runner.py
python -B FieldTools/MQ07/run.py --mode auto
python -B FieldTools/MQ07/run.py --mode quick --run
python -B FieldTools/MQ07/run.py --mode standard --run
python -B FieldTools/MQ07/run.py --case 05 --run
```

| 모드 | 범위 | 계획된 실제 영상 |
|---|---|---|
| quick | 가상 시간, PictureChecks | 없음 |
| standard | quick, LessonChecks, Identity, integration, diagnostics, faults | 없음 |
| integration | standard, 13대 어두운 영상, 2대 5·30·120초 장애 | 18분 |
| stress | integration, 4·8·16대 각 20분 | 78분 |

준비·빌드·영상 외 검사는 별도 시간이다. 기존 720분 night.py --night12는 별도 도구로 유지한다. 부분 재개와 합성 시간 시험은 연속 운전이나 실제 기기 시험을 대체하지 않는다.

## A · 변경 범위

auto는 마지막으로 코드 변경 없이 완료한 전체 integration 또는 stress의 Git 기준점과 비교한다. 기준이 없거나 공통·미분류 경로가 있으면 integration으로 확장한다. --base HEAD는 현재 미커밋 변경만 조사할 때 사용한다. 이름 변경 양쪽, 삭제, 스테이징, 미추적 경로를 포함한다. 문서·Review·빌드 출력을 제외한다. 경로 규칙은 policy.py에 있다. 선택은 Manager 저장소 한정이다. Android 변경, 실제 DPI, 사용자 입력, 네트워크 하드웨어는 직접 확인한다.

## B · 빌드와 결과

TestTools/BuildDotNet.cmd의 기존 빌드 잠금과 TestArtifacts/mq07의 분리 출력을 사용한다. 동일 통합 프로젝트는 한 호출에서 한 번 빌드한다. 실제 실행 전후 출력 폴더의 해시를 검사한다. virtual, picture, lesson만 24시간 이내 완료한 동일 조건 결과를 자동 재사용한다. 코드·HEAD·SDK·일부 환경·프로필·출력·로그가 달라지면 다시 검사한다. 외부 정책이나 모니터 등 감지하지 못하는 환경이 바뀌면 --fresh를 지정한다. 첫 실행과 재사용은 report.json의 executed, reused, steps, builds로 구분한다.

## C · 가상 시간

실제 PictureWatch와 PictureProbeGate를 링크해 13·16대, 정순·역순으로 각각 12시간을 2초씩 전진한다. 매시간 13번에만 어두운 판정값을 주입한다. 12회 경고와 새 밝은 표본 12회 복귀, 대기열, 만료 표본과 세대·ID 변경을 확인한다. 타이머 대기, 화면 캡처, 실제 장치 절전이나 배터리 사용은 재현하지 않는다.

## D · 장애 번호

| --case | 회귀 근거와 한계 |
|---|---|
| 01 | 절전·통신·복귀 모의 상태. 실물 센서는 별도 |
| 02 | 이름 저장·복원·충돌. 실제 재설치 제외 |
| 03 | IP 교환과 늦은 응답 |
| 04 | 명령 응답 유실·중복·지연 |
| 05 | 13번 합성 영상, 나머지 타일 격리. 두 대 동시 검은 화면은 별도 |
| 06 | 가상 Agent 통신 단절과 재접속. 실제 Android 프로세스 종료 제외 |
| 07 | Run.Text 단방향 정적 검사와 제품 타일 재생 |
| 08 | 테스트용 저장창 분기 정적 검사와 등록 내보내기 이력. 실제 클릭은 별도 |
| 09 | 대기열 기아와 순서 반전 |
| 10 | PNG 크기와 실제 디코딩 |
| 11 | 만료 요청 소유권과 다중 화면. 실제 콜백 경합 발생 보장은 없음 |
| 12 | 수동 STOP 계약, 통신·절전 상태 |

번호는 기존 suite 묶음을 선택한다. 실제 앱의 모든 장애를 동일하게 재현하는 범위는 아니다. 매 실행에 07·08 정적 검사가 들어가므로 관련 소스 구조가 달라지면 수동 검토 후 guards.py를 갱신한다.

## E · 재개

TestResults/MQ07/<32자리 실행 ID>/report.json에 단계마다 기록한다. FAILED, INTERRUPTED, 비정상 종료된 RUNNING의 원인을 확인하고 원래 프로세스가 종료된 뒤 --resume에 기존 32자리 ID를 넣는다. 재개 대상 report에는 원래 PID가 있어야 하며, PID가 없거나 살아 있으면 계획을 만들지 않는다. --fresh와 --resume은 혼용하지 않는다. 10단계 overnight 계획은 재개하지 않는다. 계획 확인 후 같은 인자에 --run을 붙인다. 새 ID에서 이미 성공한 단계의 원본 증거와 해시를 다시 확인한다. 누락·손상·만료된 단계와 실패 단계는 처음부터 실행한다. 같은 조건에서만 재개하며 코드가 바뀌면 새 계획을 만든다. 이전 단계 시간과 새 재생 시간을 연속 시간으로 합산하지 않는다. COMPLETE는 선택한 계획의 완료이며 공개·출시 승인과 구분한다.

원본 보고서와 로그는 로컬 전용이다. 기본 모드에서 HTTP·Identity·실시간 영상 결과는 자동 캐시하지 않는다. 명시적인 재개만 이들 단계의 근거를 재사용한다. Z1 진행 기록은 MQ07 재개 입력으로 사용하지 않는다.
PowerShell `Tee-Object` 또는 shell redirection의 표준 출력은 저장소 루트에 만들지 않는다. `Review/<correlation>/local/` 또는 `TestResults/MQ07/`처럼 source fingerprint에서 제외된 경로에 둔다. 루트의 미추적 `.log`도 입력 변경으로 취급해 장기 batch를 무효화할 수 있다.

## 12H 개정판 · MQ-PERF-03 이후

모든 명령은 Manager 루트에서 실행한다. 기존 7파일판과 중복 적용하지 않는다. 본 패치는 FieldTools/MQ07 안에서만 동작한다. Python 3.11과 .NET 8 이상, Windows 대화형 세션을 권장한다. 최종 교사용 PC에는 도구를 설치할 필요가 없다.

- python -B -m unittest discover -s FieldTools/MQ07
- python -B FieldTools/MQ07/run.py --mode auto
- python -B FieldTools/MQ07/run.py --mode perf --run
- python -B FieldTools/MQ07/run.py --mode xr --run
- python -B FieldTools/MQ07/run.py --mode ui --run
- python -B FieldTools/MQ07/run.py --handoff
- python -B FieldTools/MQ07/run.py --mode overnight
- python -B FieldTools/MQ07/run.py --observe <실행ID>

13번은 PerfChecks(59 이상과 ZIP 1·4·8·16대 로그), 14번은 XR03(18 이상)이다. 14번과 xr 모드는 XR03 프로젝트가 있을 때만 실행한다. XR03에 수동 변경이 있으면 개수만 보고 회귀 통과를 판단하지 않는다. ui 모드는 기존 UI 관련 시험 묶음이며 실제 교사 UX·클릭·DPI 검증을 포함하지 않는다. auto는 기준점이 없으면 기존 integration에 설치된 perf 및 xr을 포함한다. baseline은 깨끗한 상태에서 이 항목이 모두 통과한 경우에만 생성한다.

overnight는 기존 MQ06Z NIGHT12의 10개 구간(5, 4, 4, 5, 240, 240, 140, 40, 27, 15분)을 한 번 빌드한 통합 산출물로 순차 실행한다. --run 없이는 계획만 출력한다. 대상은 로컬 합성 송출과 WPF ProductTile이다. 누적 영상 구간은 720분이고 빌드·프로세스 전환은 별도다. 하나의 플레이어가 12시간 연속 재생되는 조건이 아니다. 다른 장기 시험과 동시에 실행하지 않는다. 이 모드에는 --resume과 캐시가 없다. stage01 경고와 복귀가 실패하면 본시험 성공으로 볼 수 없다. 첫 번째 실패를 보존하고 관련 짧은 재현으로 전환한다.

5단계는 303번 시드에서 계산한 두 번째 기기만 900~2445초 미만 및 5400~9045초 미만 수신 차단과 유예, 3000~4845초 미만 수동 STOP과 유예를 허용한다. 마지막 스냅샷의 배열 순서나 ReceiveBlocked만으로 중단하지 않는다. --observe는 파일만 읽고 프로세스를 제어하지 않는다. 별도 감시기가 C#의 판단보다 먼저 종료하지 않도록 한다. 운영자가 명시적으로 중지를 요청하면 해당 콘솔에서 Ctrl+C 후 소유한 자원만 확인한다.

격리 구간은 두 번째 기기의 ReceiveBlocked 증거와 수동 STOP의 STOPPED/STOPPING/IDLE 증거가 있어야 관찰 판정에 포함되며, 첫 기기의 라이브 판정은 계속 필수다. 이 구분은 참고용 관찰자이며 C# 시나리오의 원본 판정을 대체하지 않는다.

failure.json에는 실패한 작업·작업 단계·예외·분류 후보·이미 통과한 항목과 잔여 목록이 있다. 분류는 단서이며 확정 원인은 build.log, stdout.log와 결과 원본으로 확인한다. 권한과 정책을 바꾸거나 다른 프로세스를 종료하지 않는다. 단기 재개 시 --resume은 32자 실행 ID를 입력하고 실패한 태스크는 처음부터 실행한다. --fresh로 암묵적 재사용을 차단한다.

--handoff는 WPF 프로젝트 아래 XAML 이름·이벤트·바인딩 개수·해시와 레이아웃 예상값을 TestResults/MQ07/ui-*.json에 기록한다. 사용자 정보나 창 텍스트는 수집하지 않는다. Slots.html을 브라우저로 열어 가상 기기의 ID 변경과 선택 이동을 확인한다. 자연 정렬, 공백 마지막, 동순위는 고유 키 기준이며 키 중복은 거부한다. 실제 제품 UI는 바뀌지 않는다. 17~32는 배치 실험으로만 취급한다. 콘텐츠 크기, DPI 및 실제 WPF 플레이어의 유지 여부는 MQ-08에서 따로 확인한다.

## 영상 사전 확인 및 UI 인계

quick 빌드 후 다음 명령은 800×448 8fps 합성 화면을 H.264로 인코딩하고 RGB 96×54로 복호화한 뒤 제품 PictureWatch.IsBlack으로 40프레임을 읽는다. 중간 24프레임만 검은색이어야 한다. 원본은 임시 디렉터리에만 만들며 네트워크를 열지 않는다. Windows PNG 경로, LibVLC 및 WPF 영상 증거는 별도다.

    python -B FieldTools/MQ07/codec.py TestArtifacts/mq07/bin/VirtualChecks/debug/VirtualChecks.dll

SlotLayout.cs는 제품에 참조되지 않는다. virtual 단계에서 1~32대×4개 화면 크기의 합성 좌표를 검사한다. ID 교체 후 동일 키 선택, 선택 외 객체 유지, 순서 동률, 중복 키 거부, 경계 및 겹침, 전체 면적을 확인한다. 실제 제품의 사용자 ID와 안정 키는 각각 deviceName과 deviceId로 구분한다. 기기 이름이 바뀌어도 영상 플레이어를 재생성하지 않는지는 추후 WPF에서 별도 확인해야 한다.
