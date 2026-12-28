@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 goto nosdk
dotnet --list-sdks | findstr /b "10. 11. 12." >nul
if errorlevel 1 goto nosdk
echo Building InkPad. This takes a minute or two.
dotnet publish InkPad\InkPad.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish
if errorlevel 1 goto failed
powershell -NoProfile -ExecutionPolicy Bypass -File installer\install.ps1
if errorlevel 1 goto failed
exit /b 0
:nosdk
echo.
echo Building InkPad needs the .NET 10 SDK. Get it from:
echo https://dotnet.microsoft.com/download/dotnet/10.0
echo Then run this file again.
pause
exit /b 1
:failed
echo.
echo That didn't work. Copy the text above and send it to Claude.
pause
exit /b 1
