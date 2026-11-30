param(
    [string]$BackupPath = (Join-Path $env:ProgramData 'ProjectX\AssignedAccess\previous-configuration.json')
)

$ErrorActionPreference = 'Stop'
$currentIdentity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
if ($currentIdentity.User.Value -ne 'S-1-5-18') {
    throw 'Restoring Assigned Access requires LocalSystem. Run this script through the same approved SYSTEM provisioning method used for configuration.'
}
if (-not (Test-Path -LiteralPath $BackupPath -PathType Leaf)) {
    throw "Assigned Access backup not found: $BackupPath"
}

$backup = Get-Content -LiteralPath $BackupPath -Raw | ConvertFrom-Json
$instance = Get-CimInstance -Namespace 'root\cimv2\mdm\dmmap' -ClassName 'MDM_AssignedAccess'
if ($null -eq $instance) {
    throw 'The Assigned Access WMI Bridge is unavailable on this Windows installation.'
}
$instance.Configuration = if ($backup.HadConfiguration) { [string]$backup.Configuration } else { $null }
Set-CimInstance -CimInstance $instance | Out-Null
Write-Host 'Previous Assigned Access configuration restored. Sign out or restart Windows to apply it.'
Write-Host "Backup retained at: $BackupPath"