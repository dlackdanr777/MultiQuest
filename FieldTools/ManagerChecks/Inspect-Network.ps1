# Read-only. Call with the exact .exe path shown by Windows Security.
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Program)
$ErrorActionPreference = 'Stop'
$item = Get-Item -LiteralPath $Program
if ($item.PSIsContainer -or $item.Extension -ne '.exe') { throw 'Expected an executable path.' }
$fullPath = $item.FullName
$owned = @(Get-Process -Name $item.BaseName -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $fullPath } | Select-Object -ExpandProperty Id)
Write-Output "Process count for exact path: $($owned.Count)"
Get-NetConnectionProfile | Select-Object InterfaceIndex,NetworkCategory
if ($owned.Count -gt 0) {
    Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue |
        Where-Object { $owned -contains $_.OwningProcess } |
        Select-Object OwningProcess,LocalPort,@{Name='Loopback';Expression={[IPAddress]::IsLoopback([IPAddress]$_.LocalAddress)}}
    Get-NetUDPEndpoint -ErrorAction SilentlyContinue |
        Where-Object { $owned -contains $_.OwningProcess } |
        Select-Object OwningProcess,LocalPort,@{Name='Loopback';Expression={[IPAddress]::IsLoopback([IPAddress]$_.LocalAddress)}}
}
$matches = @(Get-NetFirewallApplicationFilter -PolicyStore ActiveStore |
    Where-Object { [Environment]::ExpandEnvironmentVariables([string]$_.Program) -eq $fullPath })
Write-Output "Matching application filters: $($matches.Count)"
foreach ($filter in $matches) {
    Get-NetFirewallRule -AssociatedNetFirewallApplicationFilter $filter |
        Select-Object Enabled,Direction,Profile,Action,PolicyStoreSourceType
}
