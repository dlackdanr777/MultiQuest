# MQ-08 HF31G WPF 창 통일

- 새 현장 폴더: `C:\Users\PC\Desktop\MQ20-Field-HF31G-04f68364`
- 실행 EXE: `C:\Users\PC\Desktop\MQ20-Field-HF31G-04f68364\MultiQuest-Management.exe`
- 자동 기록 만료 KST: `2026-12-29 13:28:30` — 기존 HF31F 플래그를 그대로 복사했고 연장하지 않았다.
- Release evidence: `F:\MQ-HF31G-Results\63e28814-3387-421b-a912-10b571c5d6e3\artifacts\bin\MultiQuest-Management\release`
- 최종 재빌드 EXE: `F:\MQ-HF31G-Results\63e28814-3387-421b-a912-10b571c5d6e3\artifacts\bin\MultiQuest-Management\release\MultiQuest-Management.exe` — SHA-256 `96B94A9157CBC54F8111C1F16288EEAAB03DA6880ABC5293DBE32FCCFA236CD4`
- 최종 재빌드 DLL SHA-256: `14C40531D768507FE2B7A9A657C7EDCB0D9E7530FB85E445A4BFE13BE3ED5C08`
- Loopback result: `F:\MQ-HF31G-Results\63e28814-3387-421b-a912-10b571c5d6e3\UI-Loopback-1-Results\result.json`

- 기준: Manager HEAD/upstream `0bbb27d93c3fe7e9b67eaafb5f0ee04db6d1793a`, 작업 트리 clean. 회사 규칙은 v1.14.23이며 원격 Development-Rules main은 작성 기준 `bfcb122e`에서 `29c785c6`로 앞서 있어 조회만 기록했다.
- 적용: 패키지 3개 SHA 일치, 기존 4파일 외부 백업, 신규 XAML/코드 충돌 없음, `APPLIED 6/6`와 최종 `ALREADY_APPLIED 6/6`, XML 3개 파싱 통과. SDK `UseWPF` 기본 Page/Compile로 `ClassroomBar31G.g.cs`/BAML 생성 확인.
- 빌드: 외부 artifacts Release `--no-incremental` 1회, 오류 0/경고 642. libvlc x86/x64/arm64과 plugin 962개, EXE/DLL 생성 확인.
- UI 관찰: 1대 loopback의 일괄 실행 창에서 검은 40 DIP 공통 제목줄, 최소화/최대화/닫기, 수업 관리 제목, 6개 상위 그룹, XR 10개 옵션, 하단 취소/비활성 1대 실행, 대상 1대, 스크롤 본문을 확인했다. 실제 학급 명령은 보내지 않았다.
- DeviceWindow 정적/빌드 경로: F11 `CaptionHeight=0`, ResizeBorder 0, normal Chrome 저장/복원, teacher visibility/size/bounds 복원 코드가 컴파일됐다. 실제 F11/HWND/PLAY 계측은 보안창 차단으로 `NOT_RUN`이다.
- 1대 local-video는 76.196초 PASS, remaining process/port 0. Manager working set 271.48MiB, handle max 1535, thread max 82. 이 결과는 RTSP 디코딩이지 발표 모드 UI PASS가 아니다.
- 보안 범위: 실행 중 Windows 보안/방화벽 창이 나타나 후속 취소, 최소화 복귀, 드래그/리사이즈, Alt+F4, F11, DeviceWindow 조작을 차단했다. 보안창·권한·방화벽은 조작하지 않았다. 해당 항목과 20대 모의, 추가 DPI는 `NOT_RUN`이다.

## 산출물

- EXE SHA-256: `B93B79382DF989D00DB9BF7901AC6FE496377D445C82270312658ADCA67E3595`
- DLL SHA-256: `ECEF8E34D55B1AB27CEE6616D2837956DE19D89FA4CC0B054B7788FECFDBC8D9`
- Watch31E MQWatch SHA-256: `1A897919AD1B082A33CAE3C91B770F75155AAA40EFC2D71A0EB1067B4EBC8530`
- `result.json` SHA-256: `FA609789A8CC2D494FB8A1C0FCB80FDC85975A49D44A623F27FE226D53F615FC`
- HF31F 기존 폴더와 Recorder/네트워크/Agent/APK는 변경하지 않았다.
- stage, commit, Push, PR, 설치, 배포, 방화벽/권한 변경, 프로세스 강제 종료를 실행하지 않았다.
- 실제 모델, 노력 수준, 비용은 세션에서 노출되지 않아 Unknown/null이다.
- Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T045937063Z-94ee047a-c7ac-4a19-a594-6c8ddd575edf.json`
- 재빌드 Tracker: `C:\Users\PC\AppData\Local\CopilotUsageTracker\reports\20261228T050810790Z-4629c2f4-8d31-4867-a27b-bbf965d1c836.json`
