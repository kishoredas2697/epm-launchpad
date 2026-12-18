@echo off
rem Builds Meridian (Excel add-in) with one click. No admin rights needed.
rem Needs the .NET SDK (8 or newer). If it is missing, this script installs it for your user only.
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" (
    set "PATH=%LOCALAPPDATA%\Microsoft\dotnet;%PATH%"
  ) else (
    echo .NET SDK not found. Installing it for your user only ^(no admin^)...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "[Net.ServicePointManager]::SecurityProtocol='Tls12'; iwr https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\dotnet-install.ps1; & $env:TEMP\dotnet-install.ps1 -Channel 8.0 -InstallDir $env:LOCALAPPDATA\Microsoft\dotnet"
    if errorlevel 1 goto :fail
    set "PATH=%LOCALAPPDATA%\Microsoft\dotnet;%PATH%"
  )
)

echo Building Meridian...
dotnet build src\Meridian\Meridian.csproj -c Release -o build\meridian
if errorlevel 1 goto :fail

if not exist dist mkdir dist
copy /y build\meridian\publish\Meridian-AddIn64-packed.xll dist\Meridian64.xll >nul
copy /y build\meridian\publish\Meridian-AddIn-packed.xll dist\Meridian32.xll >nul

echo.
echo Done. Your add-in files are in "%~dp0dist":
echo   Meridian64.xll  ^(64-bit Excel, the usual one^)
echo   Meridian32.xll  ^(32-bit Excel^)
echo.
echo Next: right-click the .xll ^> Properties ^> tick Unblock if shown, then in Excel use File ^> Options ^> Add-ins ^> Manage Excel Add-ins ^> Browse.
echo Full steps: src\Meridian\README.md
exit /b 0

:fail
echo.
echo Build failed. See the messages above.
exit /b 1
