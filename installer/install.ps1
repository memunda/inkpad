# Installs the copy that Install.bat just built, for this Windows user only.
$ErrorActionPreference = 'Stop'
$from = Join-Path $PSScriptRoot '..\publish'
$to = Join-Path $env:LOCALAPPDATA 'Programs\InkPad'
$exe = Join-Path $to 'InkPad.exe'

# Ask an open copy to close, which makes it save. Never force it.
$open = @(Get-Process InkPad, InkNotebook -ErrorAction SilentlyContinue)
foreach ($p in $open) { [void]$p.CloseMainWindow() }
foreach ($p in $open) { if (-not $p.WaitForExit(15000)) { Write-Host 'InkPad is still open. Close it, then run Install.bat again.'; exit 1 } }

New-Item -ItemType Directory -Force $to | Out-Null
Copy-Item (Join-Path $from '*') $to -Recurse -Force
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $to -Force

# Remove the copy from before the rename, when the app was called Ink Notebook. Notes are not touched.
$old = Join-Path $env:LOCALAPPDATA 'Programs\Ink Notebook'
Remove-Item (Join-Path $old 'InkNotebook.exe'), (Join-Path $old 'uninstall.ps1') -ErrorAction SilentlyContinue
if ((Test-Path $old) -and -not (Get-ChildItem $old)) { Remove-Item $old }
foreach ($folder in 'Programs', 'Desktop') { Remove-Item (Join-Path ([Environment]::GetFolderPath($folder)) 'Ink Notebook.lnk') -ErrorAction SilentlyContinue }
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\InkNotebook_is1' -Recurse -ErrorAction SilentlyContinue

$shell = New-Object -ComObject WScript.Shell
foreach ($folder in 'Programs', 'Desktop') {
    $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath($folder)) 'InkPad.lnk'))
    $link.TargetPath = $exe
    $link.WorkingDirectory = $to
    $link.Save()
}

# Lists the app under Installed apps. The real installer uses the same entry, so it takes over cleanly later.
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\InkPad_is1'
New-Item $key -Force | Out-Null
$values = @{
    DisplayName = 'InkPad'
    DisplayVersion = (Get-Item $exe).VersionInfo.ProductVersion
    DisplayIcon = $exe
    InstallLocation = $to
    UninstallString = "powershell -NoProfile -ExecutionPolicy Bypass -File `"$to\uninstall.ps1`""
}
foreach ($v in $values.GetEnumerator()) { Set-ItemProperty $key $v.Key $v.Value }

Write-Host 'Installed. You can delete this folder now.'
Start-Process $exe
