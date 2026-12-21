@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
if not defined MQ_EMULATOR_COUNT set "MQ_EMULATOR_COUNT=1"
dotnet build "%MQ_EMULATOR_PROJECT%" --configuration Debug --artifacts-path "%MQ_EMULATOR_ARTIFACTS%" --nologo
if errorlevel 1 exit /b %errorlevel%
dotnet "%MQ_EMULATOR_DLL%" prepare --count %MQ_EMULATOR_COUNT% --manager-root "%MQ_MANAGER_ROOT%" --agent-root "%MQ_AGENT_ROOT%" --output "%MQ_RESULTS_ROOT%\avd-prepare" %*
exit /b %errorlevel%
