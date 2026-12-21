# 프로젝트 로컬 영상 도구

전역 설치나 PATH 변경 없이 다음 실행 파일을 이 폴더에 배치할 수 있습니다.

```text
TestTools\LocalTools\
  ffmpeg.exe
  ffprobe.exe
  mediamtx.exe
  mediamtx.yml
```

또는 각 실행 파일 경로를 현재 CMD 프로세스에서만 지정합니다.

```cmd
set "MQ_FFMPEG_PATH=D:\Tools\ffmpeg.exe"
set "MQ_FFPROBE_PATH=D:\Tools\ffprobe.exe"
set "MQ_MEDIAMTX_PATH=D:\Tools\mediamtx.exe"
set "MQ_RTSP_TEST_ENDPOINT=rtsp://127.0.0.1:8554/multiquest-test"
```

영상 입력은 다음 네 프로필 중 하나로 송출 세션을 분리합니다.

- 480x270 / 10fps
- 640x360 / 12fps
- 960x540 / 10fps
- 960x540 / 15fps

예를 들어 별도 RTSP 서버가 `/multiquest-test` publish endpoint를
준비한 뒤 `08-RunAllTests.cmd`에서 아래 값을 설정합니다.

```cmd
set "MQ_RTSP_TEST_ENDPOINT=rtsp://127.0.0.1:8554/multiquest-test"
set "MQ_RTSP_TEST_PROFILE=640x360-12"
08-RunAllTests.cmd
```

`01-CheckEnvironment.cmd`는 FFmpeg, FFprobe, MediaMTX와 endpoint를 각각
구분해 표시합니다. 서버가 없으면 FFmpeg 설치 여부와 관계없이 영상 검사(B)는
SKIP 또는 PREPARE로 기록합니다. 이 폴더의 외부 실행 파일은 Git에 추적하지 않습니다.
