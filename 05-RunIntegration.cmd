@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
dotnet run --project "%MQ_INTEGRATION_TESTS%" -- --suite integration --output "%MQ_RESULTS_ROOT%\integration" %*
exit /b %errorlevel%
