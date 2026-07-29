@echo off
setlocal
cd /d "%~dp0"
dotnet run --project ".\src\MERD.Wpf\MERD.Wpf.csproj"
if errorlevel 1 pause
endlocal
