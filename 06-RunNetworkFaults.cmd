@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
set "MQ_INTEGRATION_ARTIFACTS=%MQ_DOTNET_ARTIFACTS%\integration"
if not exist "%MQ_INTEGRATION_ARTIFACTS%\bin\MultiQuest-Management.IntegrationTests\debug\MultiQuest-Management.IntegrationTests.dll" (
  dotnet build "%MQ_INTEGRATION_TESTS%" --configuration Debug --artifacts-path "%MQ_INTEGRATION_ARTIFACTS%" --nologo --disable-build-servers -m:1
  if errorlevel 1 exit /b %errorlevel%
)
dotnet "%MQ_INTEGRATION_ARTIFACTS%\bin\MultiQuest-Management.IntegrationTests\debug\MultiQuest-Management.IntegrationTests.dll" --suite faults --output "%MQ_RESULTS_ROOT%\network-faults" %*
exit /b %errorlevel%
