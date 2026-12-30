# HF31Z R3 + 추가 패스스루/003728 검증

## 결과

- Manager HTTP_Test 기준 `676fec07940b30ae38fbf2177564e13a46708bf9`에 R3 `Manager.patch`와 추가 보조 판정 변경을 적용했다.
- R5/R6의 `lowBatteryHold`, lease expiry, thermal hold를 변경하지 않았다.
- `Pass31Z.Read`는 기존 확정 상태만 반환하며 R6 [CT] 보조 후보는 정식 판정을 `UNKNOWN`으로 유지한다.
- [CT]는 같은 PID, 같은 기상 구간, 중복 제거, 1~3.5초 간격, 3개 이상, 마지막 4초 이내, numLayers 0/1일 때만 후보가 된다.
- 후보만 있으면 ⋯ 항목을 비활성화하고 “추정 · 확인 필요”로 표시한다. 독립 신호와 방향 충돌, PID 변경, 시간 역순, PT OFF, numLayers 2+, Guardian/app 사용은 UNKNOWN이다.
- 메뉴/활성 홈/안전 패널/기기·전원·발열·수동중지와 패스스루 후보를 별도 판정해 후보만으로 KEYCODE 125나 전환 브로드캐스트를 보내지 않는다.

## 검증

- Extra pass-through: 후보 5/5, 제어 승인 0/5, 33 checks PASS
- Replay: 기존 351 + 003728 추가 12 = 363 PASS
- 시계열: 기존 48 + 003728 6 = 54경로, 추가 경로 최초 판정 `00:41:47~00:41:49`
- Mock ADB: 34/34
- 기존 진단: 1,537/1,537
- R3/Heat regression: 13,287/13,287
- Manager Debug/Release: 오류 0
- Identity: 115/115
- Integration 20대: 18/18
- 0/21/30대: 모두 제품 기동 전 종료 코드 2
- 003728: 단조 카운터 gap/session/generation reset, 1회 제한, 120초 cooldown + 30초 clean 재무장, 다른 기기 영향 0 PASS
- 3초 호출 경로: `ObserveVideo31Z` → `RecoverVideo31Z` → 해당 Device의 `Reconnect31KAsync(d,true,current)` 정적 확인 PASS
- ko-KR 1대: DeviceWindow 메뉴, 빠른 재개방, F11 전환/복귀 PASS. Displayed +546, Lost 0
- en-US 1대: 메뉴/F11 및 1366×768, 1920×1032 window layout PASS. Displayed +565, Lost 0
- 20대: 한 기기 메뉴/오류 UI만 열고 전 기기 Displayed +252~285, Lost 불변, RTSP client 1 PASS

## 입력/환경 제한

- `C:\Users\PC\Downloads\MQ-HF31Z-R3-ExtraTests.zip`은 존재하지 않았고, `R6-observed.json`과 원본 003728 행도 제공되지 않았다. 이 두 항목은 BLOCKED이며 프롬프트의 정규화 값/합성 데이터로만 검증했다.
- 실제 Quest, 근접센서, 실제 ADB/패스스루 입력, 120초 물리 복구 성공은 NOT_RUN이다.
- Windows 실제 화면은 1920×1080 100% DPI 1대였다. 125/150/200% DPI, 멀티모니터는 NOT_RUN이다.
- fr-FR UIAutomation 버튼 tree가 준비되지 않아 동일 원인 반복을 중단했고 NOT_RUN으로 기록했다.
- 자동 WPF timer에서 실제 재생성 후 화면 진행은 pure/fixture와 call-path 증거이며 실기 PC player recovery는 NOT_RUN이다.
- 실제 모델, 노력 수준, 총시간, 비용은 Unknown이다.

## Git

- Manager 변경은 미stage/미commit/미push 상태다.
- 기존 ADB 서버, Manager, 다른 harness PID와 Agent/배포 설정은 종료·변경하지 않았다.
- 기준 R3 패치와 extra 변경을 결합해 `Evidence/Manager/HF31Z-Combined.patch`로 저장했다.
