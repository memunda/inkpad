# Removes the app. Your notes in Documents are not touched.
$to = Join-Path $env:LOCALAPPDATA 'Programs\InkPad'
if (Get-Process InkPad -ErrorAction SilentlyContinue) { Write-Host 'Close InkPad first.'; Read-Host 'Press Enter'; exit 1 }
foreach ($folder in 'Programs', 'Desktop') { Remove-Item (Join-Path ([Environment]::GetFolderPath($folder)) 'InkPad.lnk') -ErrorAction SilentlyContinue }
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\InkPad_is1' -Recurse -ErrorAction SilentlyContinue
Remove-Item (Join-Path $to 'InkPad.exe') -ErrorAction SilentlyContinue
Remove-Item (Join-Path $to 'uninstall.ps1') -ErrorAction SilentlyContinue
if ((Test-Path $to) -and -not (Get-ChildItem $to)) { Remove-Item $to }
