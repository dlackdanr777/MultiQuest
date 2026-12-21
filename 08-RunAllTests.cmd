@echo off
chcp 65001 >nul
setlocal
set "MQ_RESULTS_ROOT=%~dp0TestResults\run-%RANDOM%-%RANDOM%"
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp001-CheckEnvironment.cmd"
if errorlevel 1 exit /b %errorlevel%
if /I "%MQ_RUN_EMULATOR%"=="1" call "%~dp009-CheckEmulator.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp002-BuildAll.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp003-RunRegression.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp004-StartSimulator.cmd" --duration-seconds 2
if errorlevel 1 exit /b %errorlevel%
call "%~dp005-RunIntegration.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp006-RunNetworkFaults.cmd"
if errorlevel 1 exit /b %errorlevel%
if defined MQ_RTSP_TEST_ENDPOINT (
  if not defined MQ_RTSP_TEST_PROFILE set "MQ_RTSP_TEST_PROFILE=640x360-12"
  dotnet run --project "%MQ_TEST_TOOLS%" -- video --rtsp "%MQ_RTSP_TEST_ENDPOINT%" --profile "%MQ_RTSP_TEST_PROFILE%" --output "%MQ_RESULTS_ROOT%\video"
) else (
  dotnet run --project "%MQ_TEST_TOOLS%" -- video --output "%MQ_RESULTS_ROOT%\video"
)
if errorlevel 1 exit /b %errorlevel%
  if /I "%MQ_RUN_EMULATOR%"=="1" call "%~dp017-RunEmulatorQuick.cmd"
  if errorlevel 1 exit /b %errorlevel%
echo RESULT_ROOT=%MQ_RESULTS_ROOT%
exit /b 0
