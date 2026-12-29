# MQ-HF31X Labels/R2 검증

## 결과

- HF31V 기준의 `HF31X-R2.patch`와 `Taskbar.patch`를 검증된 격리 사본에 적용한 뒤 Manager 원본에 보존 병합했다.
- 버튼 벡터/배경과 실제 지역화 문구를 분리했다. `ko-KR`, `en-US`, 미지원 `fr-FR` 모두 키 누락 없이 표시되며 기본 한국어 fallback을 유지한다.
- 제공한 4칸 보라 ICO를 ApplicationIcon/Resource/MainWindow/DeviceWindow에 함께 연결했다.

## 검증

- Debug/Rebuild: 오류 0
- Release/Debug self-contained win-x64 publish: 성공
- IdentityTests: 115/115
- Integration 20대: 18/18
- 0/21/30대: 모두 제품 기동 전 종료 코드 2
- ko-KR/en-US/fr-FR: 각각 실제 WPF 화면 확인, French는 중립 한국어 fallback
- MainWindow/DeviceWindow icon: 실제 en-US 화면과 taskbar 캡처 확인
- 1대 10초 icon run: Displayed delta 133, Lost 0, RTSP client 1, pending 0, DeviceWindow 종료 0.141초
- Release ZIP 재개봉: 1,779/1,779 파일 대조, 추출본 10초 run PASS

## 제한

- 실제 Quest, APK, ADB, 배포 및 외부 전송은 실행하지 않았다.
- 사용 가능한 실제 화면은 1920x1080, 100% DPI 1대뿐이므로 125/150/200% DPI, 멀티모니터, 전자칠판 실기는 NOT_RUN이다.
- 12시간 시험은 새로 시작하지 않았다.

## 상태

- Manager 소스 변경은 미커밋/미stage 상태다.
- Agent/APK는 변경하지 않았다.
- 기준 HEAD: `6c43c73791d309985859bce85f73e0b0bc97223b`.
