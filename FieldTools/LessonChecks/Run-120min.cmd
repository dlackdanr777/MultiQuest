@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet run --project LessonChecks.csproj --configuration Release -- --soak-minutes 120
set "rc=%errorlevel%"
popd
exit /b %rc%
