# MQ-08 R4.3.3 HF1 결과

- correlation_id: `036358e4-0296-4d46-a620-d53e40d0d0d0`
- feature_run_id: `fa1f7d70-780e-4b06-a29a-b17f54db9889`
- Manager: `HTTP_Test` `27213e5c251751e59347c6cf642d0809cf877d31`
- 상세 기록: `20261227T094239330Z-ed0c05101fb147018f25815c23a9ef0a.json`
- 실제 적용 위치: `F:\MultiQuest\MultiQuest`
- 지정 위치 `E:\WPF\MultiQuest`는 존재하지 않았다. 동일 HEAD·원격 HEAD의 실제 Manager에서만 적용했다.
- 전체 판정: `COMPLETE` (로컬 검증 범위), 실기 `NOT_RUN`

## 적용

- HF1 SHA-256 `7ea13848b47a12c3bf3aa15c3c4c6a0c385bcb38c2925790014fee1e02328ec7` 확인.
- `git apply --check --whitespace=error`와 실제 적용 및 `git diff --check` 통과.
- 3개 postimage와 reverse check가 일치했다.
- 실제 Agent는 수정하지 않았다.

## 원인과 수정

- Agent `encoderCadence.classroom`은 문자열 `"lesson"`을 보낼 수 있지만, PC DTO의 `bool Classroom`이 직접 바인딩되어 JSON 형식 오류가 기기 등록을 차단할 수 있었다.
- `ClassroomProfileConverter`는 `"lesson"`과 기존 `true`만 수업 프로필로 허용한다. `false`, 다른 문자열, null, object, array는 false로 처리하며 기기 ID와 다른 필드 판정은 완화하지 않았다.
- 시뮬레이터도 실제 Agent 형태의 `"lesson"`을 출력한다.

## 검증

- Manager Debug: 오류 0개, 기존 경고 642개.
- IdentityTests: 114/114. 실제 DTO JSON 9개 입력(`lesson`, true, false, unsupported, setup_fallback, future, null, object, array)을 실행했다.
- LessonChecks: 38/38.
- Integration: 16/16, Diagnostics: 32/32.
- 1대 local-video 30초: ProductTile 1, playing 1, RTSP client 1, player/media 생성 1·해제 0, 디코딩/표시 PASS.
- sleep/LiveSync/일괄 UI 동작은 본 HF1 범위에서 변경하지 않았다.

## 미검증

- Quest 실기 응답과 장비 재검색, ADB, APK 설치, 권한·방화벽 변경은 `NOT_RUN`이다.
- 지정 위치 `E:\WPF\MultiQuest`의 실행은 경로 부재로 `NOT_RUN`이다.
- 커밋, Push, PR, stage, 배포는 수행하지 않았다.
