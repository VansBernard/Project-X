param(
    [ValidateSet("Release")]
    [string]$Configuration = "Release",
    [ValidateSet("win-x64")]
    [string]$Runtime = "win-x64",
    [string]$RecoveryPublicKeyPath = $env:PROJECTX_RECOVERY_PUBLIC_KEY_FILE,
    [string]$PackageOutputPath
)

$ErrorActionPreference = "Stop"
$projectPath = Join-Path $PSScriptRoot "DesktopAppFresh\DesktopAppFresh.csproj"
$workspaceRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$outputPath = if ([string]::IsNullOrWhiteSpace($PackageOutputPath)) {
    Join-Path $workspaceRoot "artifacts\desktop\$Runtime"
} elseif ([System.IO.Path]::IsPathRooted($PackageOutputPath)) {
    [System.IO.Path]::GetFullPath($PackageOutputPath)
} else {
    [System.IO.Path]::GetFullPath((Join-Path $workspaceRoot $PackageOutputPath))
}

if ([string]::IsNullOrWhiteSpace($RecoveryPublicKeyPath) -or -not (Test-Path -LiteralPath $RecoveryPublicKeyPath -PathType Leaf)) {
    throw "Recovery public key file not found. Provide -RecoveryPublicKeyPath with the deployed recovery public key in Base64-encoded DER SubjectPublicKeyInfo format."
}

$recoveryPublicKeyBase64 = (Get-Content -LiteralPath $RecoveryPublicKeyPath -Raw).Trim()
$keyValidatorPath = Join-Path $workspaceRoot 'scripts\validate-recovery-public-key.js'
node $keyValidatorPath $RecoveryPublicKeyPath
if ($LASTEXITCODE -ne 0) {
    throw "Recovery public key file is not a valid RSA-4096 SubjectPublicKeyInfo key."
}

Push-Location $workspaceRoot
try {
    dotnet publish $projectPath `
        --configuration $Configuration `
        --runtime $Runtime `
        --self-contained true `
        --output $outputPath `
        -p:PublishSingleFile=false `
        -p:PublishTrimmed=false `
        -p:PublishReadyToRun=false

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    [System.IO.File]::WriteAllText(
        (Join-Path $outputPath 'recovery-public-key.txt'),
        $recoveryPublicKeyBase64,
        [System.Text.UTF8Encoding]::new($false))

    $kioskSourcePath = Join-Path $PSScriptRoot 'kiosk'
    $kioskOutputPath = Join-Path $outputPath 'kiosk'
    if (Test-Path -LiteralPath $kioskSourcePath) {
        New-Item -ItemType Directory -Path $kioskOutputPath -Force | Out-Null
        Copy-Item -Path (Join-Path $kioskSourcePath '*') -Destination $kioskOutputPath -Recurse -Force
    }
    Write-Host "Windows package created at: $outputPath"
    Write-Host "Run DesktopAppFresh.exe from that directory for a local smoke check."
}
finally {
    Pop-Location
}
