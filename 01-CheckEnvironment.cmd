@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_TEST_TOOLS%" --configuration Debug --artifacts-path "%MQ_TOOLS_ARTIFACTS%" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%
dotnet "%MQ_TOOLS_ARTIFACTS%\bin\TestTools\debug\TestTools.dll" environment --manager-root "%MQ_MANAGER_ROOT%" --agent-root "%MQ_AGENT_ROOT%" --output "%MQ_RESULTS_ROOT%\environment"
exit /b %errorlevel%
