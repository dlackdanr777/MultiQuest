# MultiQuest Agent HTTP 계약

기준 구현은 MultiQuestAgent `AgentStatus.kt`,
`SimpleStatusHttpServer.kt`, `AgentCommandHandler.kt`와 관리자
`AgentApi.cs`, `QuestAgentInfo`입니다. 관리자는 JSON 속성 이름의
대소문자를 구분하지 않으며, 일부 진단 필드는 선택적으로 수용합니다.

## 연결 정보

- 기본 포트: `18080/tcp`
- mDNS 서비스: `_multiquest-agent._tcp.local.`
- API 버전: `7`
- Content-Type: 요청/응답 JSON, `/health`만 `text/plain`
- 최대 헤더: 16 KiB
- 최대 요청 본문: 256 KiB
- 서버 동시 요청 제한: 24

## 조회 API

| Method | 경로 | 성공 | 응답 |
| --- | --- | --- | --- |
| GET | `/` | 200 | `/status`와 동일한 JSON |
| HEAD | `/` 또는 `/status` | 200 | 본문 없음 |
| GET | `/status` | 200 | Agent 상태 JSON |
| GET | `/health` | 200 | 문자열 `ok` |
| GET | `/logs` | 200 | Agent 로그 JSON |
| GET | `/operations/latest` | 200 | `{ok, operation}` |
| GET | `/operations/{operationId}` | 200 / 404 | `{ok, operation}` 또는 `operation_not_found` |
| OPTIONS | 모든 경로 | 204 | 본문 없음 |

`/status` 필수 필드는 다음 그룹으로 구성됩니다.

| 그룹 | 필드 |
| --- | --- |
| 계약 | `ok:boolean`, `apiVersion:number`, `timestamp:number` |
| 식별 | `deviceName:string`, `deviceNameSource:string`, `deviceId:string`, `deviceIdAvailable:boolean`, `deviceIdState:string`, `model:string`, `serial:string`, `ip:string`, `statusPort:number` |
| 미러링 | `rtspPort:number`, `rtspUrl:string`, `streamState:string`, `streamGeneration:number`, `encodedFrameCount:number`, `lastFrameAtMs:number`, `frameAgeMs:number`, `rtspClientCount:number` |
| 송출 | `streamWidth:number`, `streamHeight:number`, `streamFps:number`, `streamBitrate:number`, `captureServiceAlive:boolean`, `captureCleanupInProgress:boolean`, `activeCaptureOperationId:string`, `lastCaptureError:string` |
| 기기 | `battery:number`, `isCharging:boolean`, `chargingStatus:string`, `interactive:boolean`, `deviceIdle:boolean`, `agentVersion:string` |

이름 revision, 온도, 열 상태, uptime, `captureRecovery`,
`autoCapturePause`, `appLaunchGuard`, `lastApp`, `latestOperation`,
wake lock 상태는 현재 Android가 제공하는 선택/확장 필드입니다.

관리자 MQ-03B DTO는 `captureRecovery`와 `autoCapturePause`를
`JsonElement`로 보존해 하위 호환성을 유지합니다. 구형 Agent에서 이 필드가
없거나 선택 bool 필드가 없을 때는 false로 해석하지 않고 `Unknown`으로
표시합니다. 실제 응답에 포함된 필드는 `ReportedFields`로 전달됩니다.

## 명령 API

모든 명령은 `POST /command/{name}`입니다.

| name | 관리자 사용 JSON |
| --- | --- |
| `setDeviceName` | `deviceName:string`; 초기화는 `deviceName:""`, `explicitClear:true` |
| `launch` | `packageName:string` 필수, `activityName`, `forceRestart`, `stopOthers`, `fastDispatch`, `focusGuard`, `extras` 선택 |
| `stop` | `packageName:string` 필수, `goHome`, `disableUi`, `retryCount`, `retryIntervalMs`, `goHomeDelayMs` 선택 |
| `restartCapture` | `{}` |
| `startCaptureUi` | `{}` |
| `home` | `{}` |
| `appCommand` | `packageName`, `command`, `args`, `requestId`, `retryCount`, `retryIntervalMs` |
| `wake` | `showActivity`, `delayMs` 등 선택 |
| `keepAwake` | duration/옵션 |
| `showKeepAwake` | `{}` |
| `hideKeepAwake` | `{}` |
| `stopAllStoryWing` | 종료 정책과 재시도 옵션 |

성공 응답은 공통으로 `ok`, `accepted`, `completed`, `retryable`를
포함합니다. 비동기 접수는 HTTP 202와 `operationId`를 반환하고,
완료는 HTTP 200 또는 `GET /operations/{operationId}`로 확인합니다.
오류는 HTTP 400(요청), 404(경로/operation), 409(재시도 가능),
500(실행 오류)과 `error`, `message`로 표현합니다.

operation 객체는 `exists`, `accepted`, `completed`, `failed`,
`cancelled`, `retryable`, `operationId`, `type`, `target`, `reason`,
`state`, `message`와 시간 필드를 포함합니다. terminal 상태는
`COMPLETED`, `FAILED`, `CANCELLED`입니다.

## 계약 검증

`TestTools.AgentHttpContract`는 가상 Agent와 명시적으로 지정한 실제
Quest의 `/status`를 같은 필수 필드·자료형·API 버전 기준으로 검사합니다.
Android도 `AgentHttpContract.verifyStatus()`로 응답 직전 필수 필드를
검사하므로 어느 한쪽에서 필드가 제거되거나 API 버전이 어긋나면 통합
테스트 또는 실제 기기 응답에서 발견됩니다.

`AgentApi.GetStatusDetailedAsync`는 기존
`GetStatusAsync`/`GetStatusFastAsync`의 null 반환 계약을 유지하면서
연결 시간 초과와 응답 본문 시간 초과, 연결 거절, HTTP 오류, 손상 JSON,
응답 형식 오류, DeviceId 불일치를 별도 결과로 제공합니다. 헤더 수신 후
본문 읽기에도 동일한 취소 토큰과 제한 시간이 적용됩니다.
