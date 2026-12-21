@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%

call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_MANAGER_ROOT%\MultiQuest-Management.sln" --configuration Debug --artifacts-path "%MQ_DOTNET_ARTIFACTS%\debug" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%
call "%~dp0TestTools\BuildDotNet.cmd" "%MQ_MANAGER_ROOT%\MultiQuest-Management.sln" --configuration Release --artifacts-path "%MQ_DOTNET_ARTIFACTS%\release" --nologo --disable-build-servers
if errorlevel 1 exit /b %errorlevel%

pushd "%MQ_AGENT_ROOT%"
call gradlew.bat assembleDebug assembleRelease --no-daemon --console=plain
set "MQ_EXIT=%ERRORLEVEL%"
popd
if not "%MQ_EXIT%"=="0" exit /b %MQ_EXIT%
echo PASS 관리자 및 Agent Debug/Release 빌드
exit /b 0
