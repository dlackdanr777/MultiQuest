@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
if not defined MQ_EMULATOR_COUNT set "MQ_EMULATOR_COUNT=1"
set "MQ_SOFTWARE="
if /I "%MQ_ALLOW_SOFTWARE_EMULATOR%"=="1" set "MQ_SOFTWARE=--allow-software"
call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_EMULATOR_PROJECT%" --configuration Debug --artifacts-path "%MQ_EMULATOR_ARTIFACTS%" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%
dotnet "%MQ_EMULATOR_DLL%" start --count %MQ_EMULATOR_COUNT% %MQ_SOFTWARE% --manager-root "%MQ_MANAGER_ROOT%" --agent-root "%MQ_AGENT_ROOT%" --output "%MQ_RESULTS_ROOT%\emulator-start" %*
exit /b %errorlevel%
