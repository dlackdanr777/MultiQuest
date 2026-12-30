# R5 UI 관찰 타임라인

| 증거 ID | 대상 | 관찰 |
|---|---|---|
| UI-R5-001 | Main 1대 | 등록/연결/표시/명령 1, LibVLC Direct3D11 영상, 1대 30초간 초당 5회 이상 표시 |
| UI-R5-002 | Main 1대 | 최대화/복원 버튼과 캡션 더블클릭이 각각 한 번만 전환 |
| UI-R5-003 | Main 8대 | 8/8 표시, 3+3+2, 확인 타일 631×292 |
| UI-R5-004 | DeviceWindow | 별도 전체보기 창, 재생 중 HWND, 닫기 후 원본 타일의 `목록으로 복귀`와 메인 복귀 |
| UI-R5-005 | Main 20대 | 안정화 후 20/20 표시, 5열, 확인 타일 378×219, 30초간 초당 5회 이상 |
| UI-R5-006 | Notice31Z | 제품 실제 12시간 종료 질문, 다크 제목줄/브랜드/본문, `예` 기본 포커스, Enter 후 계속 실행 |
| UI-R5-007 | ZIP Release | `Publish/Extracted-Release`에서 실제 `MultiQuest-Management.exe` 창과 고유 제목 확인 |

CUA 스크린샷은 세션 관찰 이미지로 제공됐지만 파일 경로를 반환하지 않아 외부 PNG/MP4로 저장하지 못했다. WPF RenderTargetBitmap만으로 HWND 영상을 판정하지 않았다. DWM 녹화/30회 연속 resize 증거는 없다.
