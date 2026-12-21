@echo off
set "MQ_COPILOT_SCRIPT_DIR=%~dp0"
if not defined MULTIQUEST_REPO set "MULTIQUEST_REPO=%MQ_COPILOT_SCRIPT_DIR%.."
if not defined MQ_MANAGER_ROOT set "MQ_MANAGER_ROOT=%MULTIQUEST_REPO%"
if exist "%MQ_MANAGER_ROOT%\TestTools\multiquest-test-paths.local.cmd" call "%MQ_MANAGER_ROOT%\TestTools\multiquest-test-paths.local.cmd"
for %%I in ("%MQ_MANAGER_ROOT%") do set "MQ_MANAGER_ROOT=%%~fI"
if not defined MQ_AGENT_ROOT set "MQ_AGENT_ROOT=%MQ_MANAGER_ROOT%\..\MultiQuestAgent"
for %%I in ("%MQ_AGENT_ROOT%") do set "MQ_AGENT_ROOT=%%~fI"
if not exist "%MQ_MANAGER_ROOT%\MultiQuest-Management.sln" (
  echo [ERROR] MultiQuest 관리자 저장소를 찾지 못했습니다: "%MQ_MANAGER_ROOT%"
  exit /b 2
)
if not exist "%MQ_AGENT_ROOT%\gradlew.bat" (
  echo [ERROR] MultiQuestAgent 저장소를 찾지 못했습니다: "%MQ_AGENT_ROOT%"
  echo MULTIQUEST_REPO 또는 MQ_AGENT_ROOT를 설정하거나 multiquest-test-paths.local.cmd를 사용하세요.
  exit /b 2
)
if not defined MQ_RUN_ID (
  for /f %%T in ('powershell -NoProfile -Command "[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')"') do set "MQ_RUN_ID=%%T"
)
if not defined MQ_RESULTS_ROOT set "MQ_RESULTS_ROOT=%MQ_MANAGER_ROOT%\TestResults\%MQ_RUN_ID%"
if not defined MQ_TEST_ARTIFACTS_ROOT set "MQ_TEST_ARTIFACTS_ROOT=%MQ_MANAGER_ROOT%\TestArtifacts"
if not defined MQ_DOTNET_ARTIFACTS set "MQ_DOTNET_ARTIFACTS=%MQ_TEST_ARTIFACTS_ROOT%\dotnet"
if not defined MQ_EMULATOR_ARTIFACTS set "MQ_EMULATOR_ARTIFACTS=%MQ_DOTNET_ARTIFACTS%\emulator"
if not defined MQ_SIMULATOR_ARTIFACTS set "MQ_SIMULATOR_ARTIFACTS=%MQ_DOTNET_ARTIFACTS%\simulator"
if not defined MQ_TOOLS_ARTIFACTS set "MQ_TOOLS_ARTIFACTS=%MQ_DOTNET_ARTIFACTS%\tools"
if not exist "%MQ_RESULTS_ROOT%" mkdir "%MQ_RESULTS_ROOT%"
if not exist "%MQ_TEST_ARTIFACTS_ROOT%" mkdir "%MQ_TEST_ARTIFACTS_ROOT%"

if not defined JAVA_HOME (
  for /d %%D in ("%ProgramFiles%\Eclipse Adoptium\jdk-17*") do if not defined JAVA_HOME set "JAVA_HOME=%%~fD"
)
if not defined JAVA_HOME if exist "%ProgramFiles%\Android\Android Studio\jbr\bin\java.exe" set "JAVA_HOME=%ProgramFiles%\Android\Android Studio\jbr"
if not defined ANDROID_HOME set "ANDROID_HOME=%LOCALAPPDATA%\Android\Sdk"
if not defined ANDROID_SDK_ROOT set "ANDROID_SDK_ROOT=%ANDROID_HOME%"
set "MQ_TEST_TOOLS=%MQ_MANAGER_ROOT%\TestTools\TestTools.csproj"
set "MQ_SIMULATOR=%MQ_MANAGER_ROOT%\MultiQuest-AgentSimulator\MultiQuest-AgentSimulator.csproj"
set "MQ_INTEGRATION_TESTS=%MQ_MANAGER_ROOT%\MultiQuest-Management.IntegrationTests\MultiQuest-Management.IntegrationTests.csproj"
set "MQ_IDENTITY_TESTS=%MQ_MANAGER_ROOT%\MultiQuest-Management.IdentityTests\MultiQuest-Management.IdentityTests.csproj"
set "MQ_EMULATOR_PROJECT=%MQ_MANAGER_ROOT%\MultiQuest-EmulatorTools\MultiQuest-EmulatorTools.csproj"
set "MQ_EMULATOR_DLL=%MQ_EMULATOR_ARTIFACTS%\bin\MultiQuest-EmulatorTools\debug\MultiQuest-EmulatorTools.dll"
exit /b 0
