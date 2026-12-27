# MQ-07ABCDE · 영상·복구 12시간 및 월요일 UI 인계

## 판정

- 상태: **PARTIAL / 10단계 개별 PASS, aggregate source drift로 INVALIDATED**
- Manager `71c3f87857c1bafe66bdd162739addcd08435af6`, Agent `43c164d7796374f8739d10970efc814192bc76f5`에서 시작했다. 양쪽 원격과 일치하고 착수 작업 트리는 깨끗했다.
- `MQ-07ABCDE-R2.zip`의 full/old7/old13 패치 SHA가 지정값과 일치했고, Manager에는 13개 `FieldTools/MQ07` 파일만 적용했다.
- 격리 사본 `MQ07-a5b6d340`는 기준 HEAD + 동일 13개 파일로 만들었고, LFS 포인터 후보는 없었다.
- 02N `frozen.py`는 재시작하지 않았다. MQ-07 결과와 PERF-03 결과를 합산하지 않는다.

## 장기 실행

- quick fresh: `virtual 10 PASS`, `picture 32 PASS`, 실행 2개, 재사용 0개, COMPLETE.
- codec 최초 실패: 선택된 GOM `libx264` FFmpeg에 `lavfi` demuxer가 없었다.
- codec 두 번째 관측: raw H.264 기본 복호화는 36프레임으로 강제 감소했다.
- codec 실제 수정: Python raw RGB 생성 + `rawvideo` 입력 + 8fps 명시 복호화. `frames=40 dark=24 bright=16 PASS`.
- overnight run `8bab96d0187b48bb89161e85ca012239`의 stage01~10은 모두 C# 원본 판정 PASS였다. 영상 실행 합계는 43,313.797초, 단일 빌드 1회였다.
- 최종 aggregate는 PASS가 아니다. 실행 출력을 격리 저장소 루트의 `overnight-console.log`로 보존하면서 파일 크기가 증가했고, MQ07 source fingerprint가 달라져 전체 report를 `FAILED / source drift / invalidated`로 종료했다.
- 이 로그는 직접 생성한 시험 증거였고 제품·빌드 원본 변경은 아니지만, 자동 재시작하지 않았다. 원본 runner log와 최종 failure/report를 모두 보존했다.
- 실행 판정은 10단계 개별 C# PASS와 aggregate source-fingerprint PASS를 모두 요구한다. 이번에는 후자가 실패했다.

## Track B 도구 보강

- 원본 30개 Python 단위 검사가 최종 통과했다.
- `--handoff`는 실제 XAML 12개를 기록했다. 월요일 인계는 `UI-Handoff.md`에 별도 저장했다.
- `auto`는 검증된 clean baseline이 없어 18분 integration + perf + xr로 보수적으로 확장한다.
- 14개 case와 720분 overnight 계획은 각각 실제 실행 인자를 직접 호출해 구분 확인했다.
- stage05 원래 관찰기는 일부 시간대를 실제 B 상태 없이 허용해 false PASS 가능성이 있었다. 원본 도구와 README만 보강해 격리 `ReceiveBlocked`, 수동 STOP의 `STOPPED/STOPPING/IDLE`, 회복 증거를 요구했다.
- `--resume` 원래는 살아 있는 PID나 증거 없는 legacy report, 720분 overnight도 후보로 허용했다. report PID 저장, 프로세스 생존 확인, overnight 재개 차단, `--fresh`·`--resume` 혼용 금지를 추가했다.
- 시작된 격리 사본은 중간 수정하지 않았다. 이 보강은 실행 사본에 소급 적용하지 않았고 참고 관찰만 영향을 준다.
- 최종 quick fresh는 virtual 10 + picture 32를 실행했고 2개 프로젝트를 빌드했다. 직후 quick는 동일 증거를 2개 모두 cache 재사용하고 build 0회였다.
- `--mode xr --run`은 PerfChecks 59/59와 XR03 18/18을 별도 실행해 완료했다.

## 환경과 범위

- Python 3.11.7, .NET SDK 10.0.405, Windows 대화형 세션, F: 여유 공간은 1TiB 이상이었다.
- PATH에는 FFmpeg가 없었고, 확인한 두 후보 중 GOM MixMax FFmpeg 4.1이 `libx264`를 지원했다.
- Agent에는 `AGENTS.md`가 없어 중앙/Manager 지침만 적용했고, Agent 파일은 변경하지 않았다.
- PERF-03 원격 `Review/.../manifest.csv`와 `manifest.csv.tmp`는 서로 다른 이전/최종 스냅샷 해시임을 확인했으며 읽기만 했다.
- 실기기·외부 endpoint·학교 네트워크·ADB·Unity·제품 소스/XAML은 변경하거나 실행하지 않았다.

## 01~14 장애 매핑

| case | 자동 경로 | 판정 범위 | 남은 한계 |
|---|---|---|---|
| 01 | integration, diagnostics, faults | 모의 절전·통신·복귀 상태 | 실물 센서 |
| 02 | identity, integration | 이름 저장/복원/충돌 | 실제 재설치 |
| 03 | identity, integration, faults | IP 교환·늦은 응답 | 실제 NIC/라우터 |
| 04 | integration, faults | 명령 유실·중복·지연 | 외부 endpoint |
| 05 | virtual, picture, dark13 | 13번 합성 dark·타일 격리 | 2대 동시 검은 화면은 별도 |
| 06 | integration, faults | 가상 Agent 단절·재접속 | Android 프로세스 종료 |
| 07 | picture, dark13 + guards 정적 | DisplayNumber OneWay와 제품 타일 | 실제 UI 클릭 |
| 08 | identity + guards 정적 | 저장창 테스트 분기·등록 내보내기 | 실제 파일 대화상자 클릭 |
| 09 | virtual, picture | FIFO 대기·순서 | 실제 UI 스케줄 부하 |
| 10 | picture, dark13 | PNG·영상 디코딩 | 특정 기기 codec |
| 11 | picture, dark13 | 만료·다중 화면 소유권 | 콜백 동시 발생 보장 없음 |
| 12 | integration, diagnostics | 수동 STOP 계약·통신/절전 상태 | 실제 사용자 절전 |
| 13 | perf | PerfChecks 59+와 ZIP 1/4/8/16 | XR 수치 미포함 |
| 14 | xr | XR03 18+ | Quest/Unity 실기 |

## 위험과 미실행

- aggregate source drift 때문에 실시간 720분 전체 실행은 PASS로 인정하지 않는다. 개별 10단계 PASS와 전체 INVALIDATED를 구분한다.
- Unity/Quest, mq.xrboot.300, 물리 HMD, 실제 제품 UI/DPI 상호작용은 범위 밖 또는 NOT_RUN이다.
- `codec.py`, stage05 관찰, resume 계약의 원본 보강은 시작된 장기 사본에 소급 적용하지 않았다.
- 실제 모델·노력·사용량 크레딧은 미노출이므로 미측정이다.
- 커밋, stage, Push, PR, merge, 배포, reset, clean, stash는 수행하지 않았다.
- 임시 Tracker 상세 기록은 `20261226T125818307Z-ba11a978-2dce-41b1-b73e-3399eefc7bba.json`에 17키·correlationId로 저장했다.
