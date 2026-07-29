@echo off
setlocal
cd /d "%~dp0"
set "RUNTIME=%~1"
if "%RUNTIME%"=="" set "RUNTIME=win-x64"

dotnet publish ".\src\MERD.Wpf\MERD.Wpf.csproj" -c Release -r "%RUNTIME%" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ".\artifacts\publish\%RUNTIME%"
if errorlevel 1 (
    pause
    exit /b 1
)

echo.
echo MERD pubblicato in artifacts\publish\%RUNTIME%
pause
endlocal
