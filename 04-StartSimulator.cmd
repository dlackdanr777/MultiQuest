@echo off
chcp 65001 >nul
setlocal
call "%~dp0TestTools\_common.cmd"
if errorlevel 1 exit /b %errorlevel%
if not defined MQ_SIMULATOR_COUNT set "MQ_SIMULATOR_COUNT=16"
if not defined MQ_SIMULATOR_ADDRESS_MODE set "MQ_SIMULATOR_ADDRESS_MODE=same-ip"
if not defined MQ_SIMULATOR_MANIFEST set "MQ_SIMULATOR_MANIFEST=%MQ_RESULTS_ROOT%\simulator-manifest.json"
dotnet run --project "%MQ_SIMULATOR%" -- --count %MQ_SIMULATOR_COUNT% --address-mode %MQ_SIMULATOR_ADDRESS_MODE% --seed 303 --manifest "%MQ_SIMULATOR_MANIFEST%" %*
exit /b %errorlevel%
