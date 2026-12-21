param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $DotNetArguments
)

$ErrorActionPreference = 'Stop'
$mutex = [Threading.Mutex]::new(
    $false,
    'Local\MultiQuestTestDotNetBuild')
try {
    if (-not $mutex.WaitOne([TimeSpan]::FromMinutes(10))) {
        throw 'MultiQuest 테스트 빌드 lock 제한 시간(10분)을 초과했습니다.'
    }
    & dotnet build @DotNetArguments
    exit $LASTEXITCODE
}
finally {
    try {
        $mutex.ReleaseMutex()
    }
    catch [ApplicationException] {
    }
    $mutex.Dispose()
}
