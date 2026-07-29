@echo off
setlocal EnableExtensions
cd /d "%~dp0"

set "RUNTIME=%~1"
if not defined RUNTIME set "RUNTIME=win-x64"
set "OUTPUT=%CD%\artifacts\publish\%RUNTIME%"

echo MERD publisher

echo Target runtime: %RUNTIME%
echo.

if exist "%CD%\global.json" (
    echo ERROR: A global.json file is present in the repository root.
    echo MERD does not require this file. Delete it and run this script again.
    echo.
    pause
    exit /b 2
)

where dotnet >nul 2>&1
if errorlevel 1 (
    echo ERROR: The dotnet command was not found.
    echo Install the .NET 10 SDK, then open a new terminal.
    echo Command: winget install Microsoft.DotNet.SDK.10
    echo.
    pause
    exit /b 3
)

pushd "%TEMP%" >nul
for /f "delims=" %%S in ('dotnet --list-sdks 2^>nul ^| findstr /b /c:"10."') do set "MERD_DOTNET_SDK=%%S"
popd >nul

if not defined MERD_DOTNET_SDK (
    echo ERROR: No .NET 10 SDK was found.
    echo Install the SDK, not only the runtime:
    echo winget install Microsoft.DotNet.SDK.10
    echo.
    pause
    exit /b 4
)

echo Using SDK: %MERD_DOTNET_SDK%

echo Removing previous WPF build artifacts...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ErrorActionPreference = 'Stop'; Get-ChildItem -Path '.\src' -Directory -Recurse -Force ^| Where-Object { $_.Name -in @('bin','obj') } ^| Remove-Item -Recurse -Force"
if errorlevel 1 goto :publish_failed

if exist "%OUTPUT%" rmdir /s /q "%OUTPUT%"

echo Restoring dependencies...
dotnet restore ".\MERD.sln"
if errorlevel 1 goto :publish_failed

echo Publishing MERD...
dotnet publish ".\src\MERD.Wpf\MERD.Wpf.csproj" ^
  --configuration Release ^
  --runtime "%RUNTIME%" ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:PublishReadyToRun=false ^
  --output "%OUTPUT%"
if errorlevel 1 goto :publish_failed

if not exist "%OUTPUT%\MERD.exe" (
    echo.
    echo ERROR: dotnet publish completed without producing MERD.exe.
    pause
    exit /b 6
)

echo.
echo MERD was published successfully:
echo %OUTPUT%\MERD.exe
pause
exit /b 0

:publish_failed
echo.
echo ERROR: MERD could not be published.
echo Review the build errors above. No success message was generated.
pause
exit /b 5
