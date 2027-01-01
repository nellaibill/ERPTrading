#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Removes the EasyBilling Trading Windows service, its firewall rule and the scheduled backup.

.DESCRIPTION
  The database, the backups and the folder (settings, keys, logs) are kept, so reinstalling picks up where you left off.
  To remove them as well, delete the folder and drop the database yourself after taking a last backup.
#>
param([string]$InstallDir = 'C:\TradingErp')
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

$svc = Get-Service $ServiceName -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') {
        Write-Step "Stopping the service"
        Stop-Service $ServiceName -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }
    Write-Step "Removing the service"
    & sc.exe delete $ServiceName | Out-Null
} else {
    Write-Host "The $ServiceName service is not installed."
}

Get-NetFirewallRule -DisplayName 'EasyBilling Trading (TCP *' -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Step "Removing firewall rule '$($_.DisplayName)'"
    Remove-NetFirewallRule -Name $_.Name
}
if (Get-ScheduledTask -TaskName 'TradingErp nightly backup' -ErrorAction SilentlyContinue) {
    Write-Step "Removing the scheduled backup"
    Unregister-ScheduledTask -TaskName 'TradingErp nightly backup' -Confirm:$false
}

Write-Host ""
Write-Host "Removed. Kept: the database, $InstallDir (settings, keys, logs) and $InstallDir\backups." -ForegroundColor Green
