# MQ-08 HF31I 앱 종료와 화면 공유 중지 분리

- 결과: Manager `bd95d06`의 HF31G 입력에서 HF31I 21/21을 적용했다. 최종 Apply 재검증은 `ALREADY_APPLIED 21/21`, `git diff --check`는 통과했다.
- 종료 계약: AgentApi 개별 STOP, 일반 STOP_ALL, 빠른 STOP_ALL 3곳이 `disableUi=false`, `goHome=false`를 명시한다. 원본 blob `b110c1015ce9789501ce2b7f1d3e29fe75b13129`와 비교해 통합됐다.
- 직접 중지 보호: `CheckStop.py` 10/10이 통과했고 Agent `2bcbd49c`의 `STOP_ALL_UI_DISABLED`/`APP_STOP_UI_DISABLED`는 `disableUi=true`일 때만 pause되는 조건이다. 직접 공유 중지된 상태를 앱 종료가 자동 재개하는 경로는 추가되지 않았다.
- JSON 검증: 가짜 Agent에서 1대 단일 STOP·일반 STOP_ALL·빠른 STOP_ALL, 구형 STOP_ALL 404 후 개별 STOP fallback, 취소 0 HTTP 요청, 모의 10대 빠른 STOP_ALL을 확인했다. 모든 기록 body에 `disableUi=false`, `goHome=false`, scoped target path가 있었다.
- PowerCheck: 격리 net8 콘솔에서 `ClassroomPower.Read` 16/16 통과. 외부 전원 null의 Unknown은 연결/충전으로 간주하지 않고 상세 설명에 외부 전원 미확인을 유지했다.
- UI: 격리 STA WPF에서 1대/20대/종료창을 렌더링해 40 DIP 공통 title bar, 카테고리/선택 전 실행 비활성, 20대 긴 ID 스크롤, Escape→false, 종료창 기본 아니요, 하단 버튼 가시성을 통과했다. headless 환경에서 최대화/최소화 시스템 명령은 미실행으로 분리했다.
- 빌드: 외부 artifacts Release `--no-incremental` 오류 0/경고 642, DeskChrome31H/DeskFields31H BAML 생성, libvlc plugin 962개.
- 미검증: 실제 앱 프로세스 종료 후 홈 영상 갱신, 실제 Agent pause 해제/미해제, 20대 실기, Recorder/Watch31E 실기, 배터리 편집/Update UI/F11/실제 DPI는 미실행이다. JSON 통신 성공을 미러링 PASS로 해석하지 않는다.

## 산출물

- Release: `F:\MQ-HF31I-Results\a784536d-e484-4cb8-8798-ad0e04b15b26\artifacts\bin\MultiQuest-Management\release`
- EXE: `F:\MQ-HF31I-Results\a784536d-e484-4cb8-8798-ad0e04b15b26\artifacts\bin\MultiQuest-Management\release\MultiQuest-Management.exe`
- EXE SHA-256: `BCC97CA93E0D6154E77BE76A43DF678374827CBBF9B3338BEA22C3DD95E7C5B3`
- DLL SHA-256: `73348D0ECFD4BE6518E952ECCBAB0B2ED9A255A54A75CBA460BD89E4D44AC743`
- 원본 백업: `F:\MQ-HF31I-Results\a784536d-e484-4cb8-8798-ad0e04b15b26\PreApply-Backup`

## 실기 1대 체크리스트

1. 움직이는 홈 화면 확인 후 StoryWing 앱을 실행하고, 앱 종료 명령 후 30초 동안 홈 화면 프레임이 계속 갱신되는지 확인한다.
2. 앱 자체가 종료됐는지와 화면 공유가 살아 있는지를 별도 판정한다. JSON accepted/completed만으로 미러링 성공을 판정하지 않는다.
3. 기기에서 화면 공유를 직접 중지한 뒤 앱 종료를 수행하고, 종료 후에도 `STOP_ALL_UI_DISABLED`/`APP_STOP_UI_DISABLED` 상태가 유지되는지 확인한다.
4. 이전에 중지된 기기는 사용자가 Agent에서 수동 시작하고 필요한 승인만 현장 담당자가 처리한다. 자동 재연결/새로고침으로 우회하지 않는다.
5. 우주앱은 기기별 공간 설정을 완료한 뒤 재시험한다. 검은 화면, 근접센서, 패스스루, 서명은 이번 판정에서 제외한다.

## 작업 경계

- Agent/APK/ADB/Recorder/Watch31E/기존 현장 폴더는 수정하지 않았다.
- stage, commit, Push, PR, 설치, 배포, 방화벽/권한 변경, 사용자 프로세스 종료를 실행하지 않았다.
- 실제 모델, 노력 수준, 비용은 세션에서 노출되지 않아 Unknown/null이다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T064246254Z-7ef849d3-a295-45b9-aba5-bcc960910fda.json`
