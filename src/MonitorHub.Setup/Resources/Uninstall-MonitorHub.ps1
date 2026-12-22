param([switch]$Elevated)
$ErrorActionPreference = 'Stop'
if (-not $Elevated) {
    $arguments = "-NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevated"
    try { Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $arguments -Verb RunAs -Wait } catch { exit 1 }
    exit 0
}
Add-Type -AssemblyName System.Windows.Forms
$answer = [System.Windows.Forms.MessageBox]::Show(
    'Keep MonitorHub history in ProgramData? Choose No to permanently remove it.',
    'Uninstall MonitorHub',
    [System.Windows.Forms.MessageBoxButtons]::YesNoCancel,
    [System.Windows.Forms.MessageBoxIcon]::Question)
if ($answer -eq [System.Windows.Forms.DialogResult]::Cancel) { exit 0 }
$installRoot = Split-Path -Parent $PSCommandPath
$serviceName = 'MonitorHub.Engine'
$sc = Join-Path ([Environment]::SystemDirectory) 'sc.exe'
& $sc stop $serviceName *> $null
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) {
    $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if (-not $service -or $service.Status -eq 'Stopped') { break }
    Start-Sleep -Milliseconds 400
}
& $sc delete $serviceName *> $null
Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MonitorHub' -Recurse -Force -ErrorAction SilentlyContinue
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'MonitorHub.lnk'
Remove-Item -LiteralPath $shortcut -Force -ErrorAction SilentlyContinue
if ($answer -eq [System.Windows.Forms.DialogResult]::No) {
    Remove-Item -LiteralPath (Join-Path $env:ProgramData 'MonitorHub') -Recurse -Force -ErrorAction SilentlyContinue
}
$command = "/d /c timeout /t 2 /nobreak >nul & rmdir /s /q `"$installRoot`""
Start-Process -FilePath $env:ComSpec -ArgumentList $command -WindowStyle Hidden
[System.Windows.Forms.MessageBox]::Show('MonitorHub has been removed.', 'Uninstall MonitorHub', 'OK', 'Information') | Out-Null
