# MQ-08 R4.2 실행 검토

- 프로젝트: `MultiQuest-Management`
- correlation_id: `243af249-4e43-4fd3-8c1d-c17f992a44d1`
- feature: `MQ-08ABCDE`
- 상세 기록: `20261227T062622530Z-0420986d0b9b498c8ac1e708191b8f81.json`
- 시작/종료 HEAD: `b785ced4749775730890578c98b4681c1b84f695` / 동일, 미커밋
- 전체 판정: `PARTIAL`

## 적용

- MQ-08 R4.2 단일 패치를 기준 R3에 적용했다. 19개 제품 파일의 postimage와 패치 SHA-256이 일치한다.
- 목록 확대와 한 대만 보기 경로는 제거했고, 전체보기 창은 기존 `MirrorSurfaceHost`, HWND, `RtspTileViewModel`, `MediaPlayer`, Media 세션을 이동·복귀하도록 통합했다.
- 외부 전원과 충전 상태를 분리하고, 잔량·전원 아이콘·툴팁·UIA 이름을 유지했다.
- 실행 AI 보완은 시험 전용 3개 파일에 한정했다. local-video 러너의 `--mq-test-shared-mirror` 전달과 RTSP PLAY/capture command 계측을 추가했다.

## 검증

- 정적: R4/R4.2 소스 계약 30건, 이벤트 연결 91건, 업데이트 계약 13건, F03~F09 계약 10건, mirror validator 1개 수용/26개 반례 거부를 통과했다.
- 독립 WPF harness: 전원 29표본, native HWND 10회 왕복, UIA 선택 14건, 대화상자 16/16, 업데이트 10/10을 통과했다.
- 제품: Debug/Release 오류 0개. 기존 nullable 등 경고 642개는 남아 있다. WallChecks `504 + 21 + 10`을 통과했다.
- MQ07 `ui --fresh --run`: `10/32/114/16/32/5`와 13대 local-video 300초, checkpoint 10, dark recovery를 완료했다.
- shared mirror: 1대 local-video 180초, 10회 open/held/return, trace 40/40, 동일 row/tile/host/player/output/session, player 1개 생성·0개 해제, Media 1개 생성·0개 해제.
- shared mirror 소스 계측: RTSP PLAY `1 -> 1`, capture command `0 -> 0`으로 전환 중 신규 PLAY 0건, 재캡처 0건이다.
- 16대 local-video 60초: 16/16 타일 재생·표시, RTSP client 1/기기, player session 1, player/media 생성 16·해제 0. LostPictures 최댓값은 6이다.

## 실패와 수정

- MQ07 첫 실행은 `FFmpeg missing`에서 중단됐다. 이미 설치된 GOM FFmpeg 4.1의 `libx264`를 확인하고 실행별 `MQ_LOCAL_VIDEO_FFMPEG`로 지정한 뒤 새 runId에서 7단계를 모두 완료했다.
- 기존 통합 러너가 shared-mirror 인자를 Manager에 전달하지 않아 해당 실제 시험을 시작할 수 없었다. 시험 전용 전달 경로와 source counter를 추가했고 새 180초 실행에서 통과했다.
- 제품 소스 오류로 인한 재수정은 0건이다.

## 미검증

- 실제 화면 캡처, DPI 125/150%, 고대비, 물리 마우스/Space/F11/Escape/두 모니터의 수동 조작은 이 실행에서 `NOT_RUN`이다. 현재 데스크톱에는 Manager 창이 없어, HTML 시안은 SIMULATED로만 확인 가능했다.
- Quest 실물, ADB, 교실망, 방화벽 및 운영 데이터는 요청 범위에서 제외됐다.
- CPU/GPU 절감률은 동일 전후 측정이 없으므로 산정하지 않았다. 16대 실행은 현재 설정에서만 유효하다.

## Git

- Commit/Push/PR/배포: 수행하지 않았다.
- 공백 검사: 통과.
- 생성된 bin/obj/pycache 파일 1,375개는 제거했으며, 패치 신규 파일 9개는 보존했다.
