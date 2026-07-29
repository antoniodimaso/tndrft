@echo off
setlocal EnableExtensions
cd /d "%~dp0"

echo MERD source launcher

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
echo.
dotnet run --project ".\src\MERD.Wpf\MERD.Wpf.csproj"
set "EXIT_CODE=%ERRORLEVEL%"

if not "%EXIT_CODE%"=="0" (
    echo.
    echo MERD exited with code %EXIT_CODE%.
    pause
)

exit /b %EXIT_CODE%
