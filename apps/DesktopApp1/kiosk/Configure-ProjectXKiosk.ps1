param(
    [string]$ApplicationPath = "$env:ProgramFiles\ProjectX\DesktopAppFresh.exe",
    [string]$OutputPath = (Join-Path $PSScriptRoot 'ProjectX.AssignedAccess.xml'),
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$applicationPath = [System.IO.Path]::GetFullPath($ApplicationPath)
if (-not (Test-Path -LiteralPath $applicationPath -PathType Leaf)) {
    throw "Project X executable not found: $applicationPath. Install the complete published folder under Program Files first."
}

$programFilesRoot = [System.IO.Path]::GetFullPath($env:ProgramFiles).TrimEnd('\') + '\'
if (-not $applicationPath.StartsWith($programFilesRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "The kiosk executable must be installed under Program Files so the restricted account cannot replace it: $applicationPath"
}

function Assert-KioskInstallIsReadOnly {
    param([string]$ExecutablePath, [string]$ProgramFilesDirectory)

    $untrustedSids = @('S-1-1-0', 'S-1-5-4', 'S-1-5-11', 'S-1-5-32-545')
    $writeRights = [System.Security.AccessControl.FileSystemRights]::WriteData `
        -bor [System.Security.AccessControl.FileSystemRights]::AppendData `
        -bor [System.Security.AccessControl.FileSystemRights]::CreateFiles `
        -bor [System.Security.AccessControl.FileSystemRights]::CreateDirectories `
        -bor [System.Security.AccessControl.FileSystemRights]::WriteAttributes `
        -bor [System.Security.AccessControl.FileSystemRights]::WriteExtendedAttributes `
        -bor [System.Security.AccessControl.FileSystemRights]::Delete `
        -bor [System.Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles `
        -bor [System.Security.AccessControl.FileSystemRights]::ChangePermissions `
        -bor [System.Security.AccessControl.FileSystemRights]::TakeOwnership

    $paths = @($ExecutablePath)
    $recoveryPublicKeyPath = Join-Path (Split-Path -Parent $ExecutablePath) 'recovery-public-key.txt'
    if (Test-Path -LiteralPath $recoveryPublicKeyPath -PathType Leaf) {
        $paths += $recoveryPublicKeyPath
    }
    $directory = [System.IO.Path]::GetDirectoryName($ExecutablePath)
    while ($directory) {
        $isUnderProgramFiles = $directory.Equals($ProgramFilesDirectory, [System.StringComparison]::OrdinalIgnoreCase) `
            -or $directory.StartsWith($ProgramFilesDirectory + '\', [System.StringComparison]::OrdinalIgnoreCase)
        if (-not $isUnderProgramFiles) { break }
        $paths += $directory
        if ($directory.Equals($ProgramFilesDirectory, [System.StringComparison]::OrdinalIgnoreCase)) { break }
        $directory = [System.IO.Path]::GetDirectoryName($directory.TrimEnd('\'))
    }

    foreach ($path in $paths | Select-Object -Unique) {
        $item = Get-Item -LiteralPath $path -Force
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "The kiosk install path contains a symbolic link or reparse point and cannot be trusted: $path"
        }

        $acl = Get-Acl -LiteralPath $path
        foreach ($rule in $acl.Access) {
            if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) { continue }
            try {
                $sid = $rule.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value
            }
            catch {
                continue
            }

            if ($sid -in $untrustedSids -and (($rule.FileSystemRights -band $writeRights) -ne 0)) {
                throw "The kiosk user could modify the Project X installation through '$($rule.IdentityReference)' on '$path'. Remove write access before applying Assigned Access."
            }
        }
    }
}

Assert-KioskInstallIsReadOnly -ExecutablePath $applicationPath -ProgramFilesDirectory $programFilesRoot.TrimEnd('\')

$appXmlPath = [System.Security.SecurityElement]::Escape($applicationPath)
$profileId = '{6A9A88E2-42F2-4AB2-A87D-A9169B6F2D91}'
$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<AssignedAccessConfiguration xmlns="http://schemas.microsoft.com/AssignedAccess/2017/config"
                             xmlns:rs5="http://schemas.microsoft.com/AssignedAccess/201810/config">
  <Profiles>
    <Profile Id="$profileId" Name="Project X Dealer Kiosk">
      <AllAppsList>
        <AllowedApps>
          <App DesktopAppPath="$appXmlPath" rs5:AutoLaunch="true" />
          <App DesktopAppPath="%SystemRoot%\System32\shutdown.exe" />
        </AllowedApps>
      </AllAppsList>
      <StartLayout><![CDATA[
        <LayoutModificationTemplate xmlns:defaultlayout="http://schemas.microsoft.com/Start/2014/FullDefaultLayout"
                                    xmlns:start="http://schemas.microsoft.com/Start/2014/StartLayout"
                                    Version="1"
                                    xmlns="http://schemas.microsoft.com/Start/2014/LayoutModification">
          <LayoutOptions StartTileGroupCellWidth="6" />
          <DefaultLayoutOverride>
            <StartLayoutCollection>
              <defaultlayout:StartLayout GroupCellWidth="6">
                <start:Group Name="Project X">
                  <start:DesktopApplicationTile Size="2x2" Column="0" Row="0"
                    DesktopApplicationLinkPath="%ALLUSERSPROFILE%\Microsoft\Windows\Start Menu\Programs\Project X.lnk" />
                </start:Group>
              </defaultlayout:StartLayout>
            </StartLayoutCollection>
          </DefaultLayoutOverride>
        </LayoutModificationTemplate>
      ]]></StartLayout>
      <Taskbar ShowTaskbar="false" />
    </Profile>
  </Profiles>
  <Configs>
    <Config>
      <AutoLogonAccount rs5:DisplayName="Project X Dealer Kiosk" />
      <DefaultProfile Id="$profileId" />
    </Config>
  </Configs>
</AssignedAccessConfiguration>
"@

$outputFullPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = [System.IO.Path]::GetDirectoryName($outputFullPath)
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}
[System.IO.File]::WriteAllText($outputFullPath, $xml.Trim(), [System.Text.UTF8Encoding]::new($false))
[xml]$null = Get-Content -LiteralPath $outputFullPath -Raw
Write-Host "Assigned Access configuration generated: $outputFullPath"

if (-not $Apply) {
    Write-Host 'No Windows settings were changed. Review the XML, then rerun with -Apply from a LocalSystem PowerShell session.'
    return
}

$currentIdentity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
if ($currentIdentity.User.Value -ne 'S-1-5-18') {
    throw 'Applying Assigned Access requires LocalSystem. Generate the XML first, then launch this script as SYSTEM using an approved provisioning package, MDM, or PsExec -i -s.'
}

$os = Get-CimInstance Win32_OperatingSystem
if ($os.Caption -notmatch 'Pro|Enterprise|Education') {
    throw "This Windows edition is not supported for the prepared Assigned Access configuration: $($os.Caption)"
}
if ([version]$os.Version -lt [version]'10.0.16299') {
    throw "Windows build $($os.Version) is too old for this multi-app Assigned Access profile."
}

$backupDirectory = Join-Path $env:ProgramData 'ProjectX\AssignedAccess'
$backupMetadataPath = Join-Path $backupDirectory 'previous-configuration.json'
if (Test-Path -LiteralPath $backupMetadataPath) {
    throw "A kiosk backup already exists at $backupMetadataPath. Restore or archive it before applying another configuration."
}
New-Item -ItemType Directory -Path $backupDirectory -Force | Out-Null

$namespace = 'root\cimv2\mdm\dmmap'
$instance = Get-CimInstance -Namespace $namespace -ClassName 'MDM_AssignedAccess'
if ($null -eq $instance) {
    throw 'The Assigned Access WMI Bridge is unavailable on this Windows installation.'
}
$previousConfiguration = [string]$instance.Configuration
$backup = [ordered]@{
    HadConfiguration = -not [string]::IsNullOrWhiteSpace($previousConfiguration)
    Configuration = $previousConfiguration
    CapturedAtUtc = [DateTime]::UtcNow.ToString('O')
}
$backup | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $backupMetadataPath -Encoding UTF8

try {
    $instance.Configuration = [System.Net.WebUtility]::HtmlEncode($xml.Trim())
    Set-CimInstance -CimInstance $instance | Out-Null
    Write-Host 'Assigned Access applied. Sign out or restart Windows to activate the kiosk account.'
}
catch {
    Write-Error "Applying Assigned Access failed. Restore the saved configuration with Restore-ProjectXKiosk.ps1. Backup: $backupMetadataPath"
    throw
}
