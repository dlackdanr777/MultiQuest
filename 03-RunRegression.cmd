@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%

call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_IDENTITY_TESTS%" --configuration Release --artifacts-path "%MQ_DOTNET_ARTIFACTS%\regression" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%
dotnet "%MQ_DOTNET_ARTIFACTS%\regression\bin\MultiQuest-Management.IdentityTests\release\MultiQuest-Management.IdentityTests.dll" > "%MQ_RESULTS_ROOT%\manager-regression.txt" 2>&1
set "MQ_MANAGER_TEST_EXIT=%ERRORLEVEL%"
type "%MQ_RESULTS_ROOT%\manager-regression.txt"
if not "%MQ_MANAGER_TEST_EXIT%"=="0" exit /b %MQ_MANAGER_TEST_EXIT%

pushd "%MQ_AGENT_ROOT%"
call gradlew.bat testDebugUnitTest --no-daemon --console=plain > "%MQ_RESULTS_ROOT%\agent-regression.txt" 2>&1
set "MQ_AGENT_TEST_EXIT=%ERRORLEVEL%"
popd
type "%MQ_RESULTS_ROOT%\agent-regression.txt"
if exist "%MQ_AGENT_ROOT%\app\build\test-results\testDebugUnitTest" xcopy /E /I /Y /Q "%MQ_AGENT_ROOT%\app\build\test-results\testDebugUnitTest" "%MQ_RESULTS_ROOT%\agent-test-xml" >nul
exit /b %MQ_AGENT_TEST_EXIT%
