@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%

set "MQ_LOCAL_VIDEO_ARTIFACTS=%MQ_DOTNET_ARTIFACTS%\local-video"
if not defined MQ_LOCAL_VIDEO_COUNT set "MQ_LOCAL_VIDEO_COUNT=2"
if not defined MQ_LOCAL_VIDEO_DURATION_SECONDS set "MQ_LOCAL_VIDEO_DURATION_SECONDS=180"
if not defined MQ_LOCAL_VIDEO_PROFILE set "MQ_LOCAL_VIDEO_PROFILE=640x360-12"
if not defined MQ_LOCAL_VIDEO_OUTPUT set "MQ_LOCAL_VIDEO_OUTPUT=%MQ_RESULTS_ROOT%\local-video"

call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_INTEGRATION_TESTS%" --configuration Debug --artifacts-path "%MQ_LOCAL_VIDEO_ARTIFACTS%" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%

set "MQ_LOCAL_VIDEO_DLL=%MQ_LOCAL_VIDEO_ARTIFACTS%\bin\MultiQuest-Management.IntegrationTests\debug\MultiQuest-Management.IntegrationTests.dll"
if defined MQ_LOCAL_VIDEO_DURATION_MINUTES (
  set "MQ_LOCAL_VIDEO_DURATION_ARGS=--duration-minutes %MQ_LOCAL_VIDEO_DURATION_MINUTES%"
) else (
  set "MQ_LOCAL_VIDEO_DURATION_ARGS=--duration-seconds %MQ_LOCAL_VIDEO_DURATION_SECONDS%"
)

if defined MQ_LOCAL_VIDEO_FFMPEG (
  dotnet "%MQ_LOCAL_VIDEO_DLL%" %* --suite local-video --count %MQ_LOCAL_VIDEO_COUNT% %MQ_LOCAL_VIDEO_DURATION_ARGS% --profile "%MQ_LOCAL_VIDEO_PROFILE%" --ffmpeg "%MQ_LOCAL_VIDEO_FFMPEG%" --output "%MQ_LOCAL_VIDEO_OUTPUT%"
) else (
  dotnet "%MQ_LOCAL_VIDEO_DLL%" %* --suite local-video --count %MQ_LOCAL_VIDEO_COUNT% %MQ_LOCAL_VIDEO_DURATION_ARGS% --profile "%MQ_LOCAL_VIDEO_PROFILE%" --output "%MQ_LOCAL_VIDEO_OUTPUT%"
)
exit /b %errorlevel%
