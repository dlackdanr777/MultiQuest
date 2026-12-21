@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_TEST_TOOLS%" --configuration Debug --artifacts-path "%MQ_TOOLS_ARTIFACTS%" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%
if defined MQ_REAL_DEVICE_ENDPOINT (
  dotnet "%MQ_TOOLS_ARTIFACTS%\bin\TestTools\debug\TestTools.dll" real-device --endpoint "%MQ_REAL_DEVICE_ENDPOINT%" --output "%MQ_RESULTS_ROOT%\real-device" %*
) else (
  dotnet "%MQ_TOOLS_ARTIFACTS%\bin\TestTools\debug\TestTools.dll" real-device --output "%MQ_RESULTS_ROOT%\real-device" %*
)
exit /b %errorlevel%
