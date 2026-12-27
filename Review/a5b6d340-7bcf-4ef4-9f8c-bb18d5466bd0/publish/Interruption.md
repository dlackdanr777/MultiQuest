# MQ-07 overnight aggregate 중단/무효화

## 판정

- 장기 trial: `8bab96d0187b48bb89161e85ca012239`
- 상태: **FAILED / INPUT DRIFT / INVALIDATED**
- stage01~10: 모두 C# `PASS`
- 영상 실행 합계: 43,313.797초
- 단일 빌드: 1회
- 잔여 단계: 0개
- 자동 재시작: 0회
- 소유 프로세스 잔여: 0개

## 최초 원인

실행 셸이 표준 출력 보존을 위해 격리 저장소 루트에 `overnight-console.log`를 만들었다. MQ07 `source()`는 `TestResults`, `TestArtifacts`, `Review`, `.vs`만 제외하고 나머지 미추적 파일도 fingerprint에 포함한다. 실행 중 로그 크기가 증가하자 최종 source fingerprint가 시작 fingerprint와 달라졌고, 모든 단계 이후 `source drift; invalid batch`가 발생했다.

이것은 Manager 제품 코드, Unity, Agent, 빌드 DLL의 변경이 아니라 시험 산출물을 소스 영역에 둔 실행 방법 문제다. 원본 C# 단계 판정은 모두 성공했지만 aggregate fingerprint 계약은 실패했다.

## 보존한 원본

- `report.json`
- `failure.json`
- 10개 단계별 `stdout.log`
- 각 단계 `checkpoints.json`
- 각 단계 `resource-samples.json`
- 각 단계 `performance-summary.json`
- build log와 최종 Manager·프로세스 정리 결과
- 시험 실행 로그 사본: `local/overnight-console-8bab96d0187b48bb89161e85ca012239.log`
- 로그 사본 SHA-256: `753dbf95a35e0db348703875c59aac0715a3c3a5699ddc899d7ebac0b99421e2`

## 후속 조치

- 재생산용 console redirection은 `Review/<correlation>/local/` 또는 `TestResults/MQ07/`처럼 제외된 경로에 둔다.
- source drift를 원인으로 무시하거나 report를 수동으로 COMPLETE로 바꾸지 않는다.
- 승인 없이 720분을 다시 시작하지 않는다.
- 개별 10단계 증거를 원본 그대로 유지하고, 현재 aggregate 판정을 INVALIDATED로 보고한다.
- 최종 quick 실행/재사용과 PerfChecks/XR03은 long run과 별도로 검증했다.
