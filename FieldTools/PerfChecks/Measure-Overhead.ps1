[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][int]$ManagerPid,
 [Parameter(Mandatory=$true)][ValidateSet('OFF','MONITOR','PRECISE','ADB')][string]$Mode,
 [ValidateRange(15,7200)][int]$Seconds=300,
 [string]$AdapterName=''
)
$ErrorActionPreference='Stop'
$root=Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'TestResults\PerfOverhead'
[void](New-Item -ItemType Directory -Path $root -Force)
$path=Join-Path $root ($Mode+'-'+[guid]::NewGuid().ToString('N')+'.csv')
$p=Get-Process -Id $ManagerPid
if ($p.ProcessName -ne 'MultiQuest-Management') {throw 'Check Manager PID'}
$born=$p.StartTime
$last=$p.CPU
$prev=0.0
$clock=[Diagnostics.Stopwatch]::StartNew()
while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
    Start-Sleep -Seconds 5
    $p=Get-Process -Id $ManagerPid
    if ($p.StartTime -ne $born) {throw 'Process changed'}
    $now=$clock.Elapsed.TotalSeconds
    $cpu=$p.CPU
    $rx=$null
    $tx=$null
    if($AdapterName){
        $a=Get-NetAdapterStatistics -Name $AdapterName
        if (@($a).Count -ne 1) {throw 'Specify exactly one adapter'}
        $rx=$a.ReceivedBytes
        $tx=$a.SentBytes
    }
    [pscustomobject]@{
        Mode=$Mode
        ElapsedSeconds=$now
        CpuPercent=100*($cpu-$last)/($now-$prev)/[Environment]::ProcessorCount
        PrivateMiB=$p.PrivateMemorySize64/1MB
        WorkingMiB=$p.WorkingSet64/1MB
        AdapterTotalRx=$rx
        AdapterTotalTx=$tx
    } | Export-Csv -Path $path -Append -NoTypeInformation -Encoding UTF8
    $last=$cpu
    $prev=$now
}
Write-Output $path
