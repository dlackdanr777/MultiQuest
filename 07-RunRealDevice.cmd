@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
if defined MQ_REAL_DEVICE_ENDPOINT (
  dotnet run --project "%MQ_TEST_TOOLS%" -- real-device --endpoint "%MQ_REAL_DEVICE_ENDPOINT%" --output "%MQ_RESULTS_ROOT%\real-device" %*
) else (
  dotnet run --project "%MQ_TEST_TOOLS%" -- real-device --output "%MQ_RESULTS_ROOT%\real-device" %*
)
exit /b %errorlevel%
