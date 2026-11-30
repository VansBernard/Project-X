$exe = Join-Path $PSScriptRoot 'DesktopAppFresh\bin\Debug\net8.0-windows\DesktopAppFresh.exe'
$process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
Start-Sleep -Seconds 8
$process.Refresh()
$result = "PID=$($process.Id);EXITED=$($process.HasExited);HANDLE=$($process.MainWindowHandle);TITLE=$($process.MainWindowTitle)"
$result | Set-Content (Join-Path $PSScriptRoot 'launch-check-result.txt')
if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
