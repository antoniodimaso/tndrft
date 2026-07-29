@echo off
setlocal EnableExtensions
cd /d "%~dp0"

set "RUNTIME=%~1"
if not defined RUNTIME set "RUNTIME=win-x64"

set "PROJECT=.\src\MERD.Wpf\MERD.Wpf.csproj"
set "OUTPUT=.\artifacts\publish\%RUNTIME%"
set "HAS_SDK="

where dotnet >nul 2>&1
if errorlevel 1 goto :missing_dotnet

for /f "delims=" %%S in ('dotnet --list-sdks 2^>nul') do set "HAS_SDK=1"
if not defined HAS_SDK goto :missing_sdk

if not exist "%PROJECT%" goto :missing_project

echo Pubblicazione di MERD per %RUNTIME%...
echo.

dotnet publish "%PROJECT%" ^
  -c Release ^
  -r "%RUNTIME%" ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o "%OUTPUT%"

if errorlevel 1 goto :publish_failed
if not exist "%OUTPUT%\MERD.exe" goto :missing_exe

echo.
echo MERD pubblicato correttamente in:
echo %OUTPUT%\MERD.exe
pause
exit /b 0

:missing_dotnet
echo.
echo ERRORE: il comando dotnet non e' disponibile.
echo Installa il .NET 10 SDK, non soltanto il runtime:
echo winget install Microsoft.DotNet.SDK.10
echo.
pause
exit /b 1

:missing_sdk
echo.
echo ERRORE: dotnet e' presente, ma non risulta installato alcun SDK.
echo Installa il .NET 10 SDK:
echo winget install Microsoft.DotNet.SDK.10
echo.
pause
exit /b 1

:missing_project
echo.
echo ERRORE: progetto non trovato:
echo %PROJECT%
echo Metti publish.cmd nella cartella principale, accanto a MERD.sln.
echo.
pause
exit /b 1

:publish_failed
echo.
echo ERRORE: la pubblicazione di MERD e' fallita.
echo Nessun messaggio di successo e' stato emesso.
echo.
pause
exit /b 1

:missing_exe
echo.
echo ERRORE: dotnet publish e' terminato, ma MERD.exe non e' stato trovato in:
echo %OUTPUT%
echo.
pause
exit /b 1
