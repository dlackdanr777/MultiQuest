# Windows PowerShell 5.1 and .NET 8 SDK. One run, no shared application executable.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'PerfChecks.csproj'
$runDir = Join-Path ([IO.Path]::GetTempPath()) ('MQPerf-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $runDir | Out-Null
Write-Output "Evidence: $runDir"
$dotnet = (Get-Command dotnet.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$old = $env:DOTNET_CLI_TELEMETRY_OPTOUT
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Push-Location $PSScriptRoot
try {
    $art = Join-Path $runDir 'artifacts'
    $phase = 'build'
    & $dotnet build $project -c Debug --artifacts-path $art -p:UseAppHost=false -p:NuGetAudit=false --disable-build-servers 2>&1 |
        Tee-Object -FilePath (Join-Path $runDir 'build.log')
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "Build failed ($code)" }
    $phase = 'resolve'
    $dll = @(Get-ChildItem -LiteralPath (Join-Path $art 'bin') -File -Recurse -Filter PerfChecks.dll |
        Where-Object { Test-Path -LiteralPath ([IO.Path]::ChangeExtension($_.FullName,'runtimeconfig.json')) })
    if ($dll.Count -ne 1) {throw 'Expected exactly one fresh runnable DLL'}
    $phase = 'checks'
    $log = Join-Path $runDir 'checks.log'
    & $dotnet $dll[0].FullName 2>&1 | Tee-Object -FilePath $log
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "Checks failed ($code)" }
    $lines = @(Get-Content -LiteralPath $log)
    if ($lines[-1] -ne 'PERF PASS 58' -or @($lines -match '^PASS zip roundtrip ').Count -ne 4) {
        throw 'Incomplete evidence. Inspect checks.log'
    }
    $phase = 'complete'
} finally {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $old
    Pop-Location
    [pscustomobject]@{phase=$phase;exitCode=$code;passed=($phase -eq 'complete')} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runDir 'result.json') -Encoding UTF8
}
