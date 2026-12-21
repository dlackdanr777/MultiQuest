@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
if exist "%MQ_EMULATOR_DLL%" (
  dotnet "%MQ_EMULATOR_DLL%" stop --manager-root "%MQ_MANAGER_ROOT%" --agent-root "%MQ_AGENT_ROOT%" --output "%MQ_RESULTS_ROOT%\emulator-stop" %*
) else (
  call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_EMULATOR_PROJECT%" --configuration Debug --artifacts-path "%MQ_EMULATOR_ARTIFACTS%" --nologo --disable-build-servers
  if errorlevel 1 exit /b %errorlevel%
  dotnet "%MQ_EMULATOR_DLL%" stop --manager-root "%MQ_MANAGER_ROOT%" --agent-root "%MQ_AGENT_ROOT%" --output "%MQ_RESULTS_ROOT%\emulator-stop" %*
)
exit /b %errorlevel%
