param([Parameter(Mandatory=$true)][string]$Run)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Run)
$gen=[guid]::NewGuid().ToString("N")
$art=Join-Path $root "builds\$gen"
New-Item -ItemType Directory -Path $art -Force | Out-Null
$project=Join-Path $PSScriptRoot 'PerfNight.csproj'
$src=Join-Path $PSScriptRoot '..\..\MultiQuest-Management\Performance'
$files=@($project,(Join-Path $PSScriptRoot 'Program.cs'))
foreach ($name in 'PerfVersions','DischargeSeries','PerfModel','PerfReport','PerfCheckpoints') {
    $files+=Join-Path $src "$name.cs"
}
function Get-InputDigest {
    foreach($path in $files){ (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
}
$before=(Get-InputDigest) -join ','
$before | Set-Content (Join-Path $art 'hashes.txt') -Encoding ASCII
Push-Location $PSScriptRoot
try {
    & dotnet.exe build $project -c Release --artifacts-path (Join-Path $art 'objdir') -o $art -p:UseAppHost=false -p:NuGetAudit=false --disable-build-servers
    if($LASTEXITCODE -or !(Test-Path (Join-Path $art 'PerfNight.dll'))){throw 'isolated build failed'}
} finally { Pop-Location }
if ($before -ne ((Get-InputDigest) -join ',')){throw 'inputs changed during build'}
$temp=Join-Path $root "$gen.tmp"
$dest=Join-Path $root 'ready.txt'
[IO.File]::WriteAllText($temp,$gen,[Text.Encoding]::ASCII)
if(Test-Path -LiteralPath $dest){[IO.File]::Replace($temp,$dest,(Join-Path $root "$gen.previous"))}else{[IO.File]::Move($temp,$dest)}
Write-Output "Ready $gen"
