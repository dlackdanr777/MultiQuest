# MultiQuest HF31Z R4 Windows 검증

## 판정

부분 완료. R4 patch를 요청한 5개 제품 파일에 적용했고, Replay 382·Gate 85·Debug/Release·Identity 115/115·20대 Integration 18/18·0/21/30 exit 2·self-contained win-x64 ZIP CRC를 통과했다.

## 미검증

- 실제 3초 `DispatcherTimer → ObserveVideo31Z → ... → 새 표시 프레임`은 `IntegrationTestRuntime.IsEnabled`가 `ObserveVideo31Z`를 즉시 종료하므로 NOT_RUN이다.
- 실제 두 창·ADB/Quest·FieldRuns runtime과 이전 추가 33/회귀 13287 현행 재실행은 실행기/승인 증거가 없어 NOT_RUN이다.
- `MQ-HF31Z-FieldTest-R3.zip`과 `InspectField.py`는 실행하지 않았다.

## 기준과 Git

- MultiQuest HEAD/HTTP_Test 원격: `8c3a8eacdb34d3d2334334a7292c56a0755f437b`
- Development-Rules 기준: `a95e8bda0ac1505b741fad6f8ca850b6a3edfa8e` v1.14.42
- 제품 변경: `Evidence31Z.cs`, `Monitor31Z.cs`, `MainWindow.xaml.cs`, `MainWindow.FieldRecorder.cs`, `Repair31Z.Actions.cs`
- stage/commit/push/PR/배포 없음

상세 JSON: 외부 `F:\MultiQuest\ReviewResults\HF31Z-R4-dcac229a\Tracker.json`
