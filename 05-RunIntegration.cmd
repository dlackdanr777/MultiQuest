@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
set "MQ_INTEGRATION_ARTIFACTS=%MQ_DOTNET_ARTIFACTS%\integration"
call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_INTEGRATION_TESTS%" --configuration Debug --artifacts-path "%MQ_INTEGRATION_ARTIFACTS%" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%
set "MQ_INTEGRATION_DLL=%MQ_INTEGRATION_ARTIFACTS%\bin\MultiQuest-Management.IntegrationTests\debug\MultiQuest-Management.IntegrationTests.dll"
dotnet "%MQ_INTEGRATION_DLL%" --suite integration --output "%MQ_RESULTS_ROOT%\integration" %*
if errorlevel 1 exit /b %errorlevel%
dotnet "%MQ_INTEGRATION_DLL%" --suite diagnostics --output "%MQ_RESULTS_ROOT%\diagnostics" %*
exit /b %errorlevel%
