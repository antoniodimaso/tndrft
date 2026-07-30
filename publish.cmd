@echo off
setlocal
cd /d "%~dp0"

set "RUNTIME=%~1"
if "%RUNTIME%"=="" set "RUNTIME=win-x64"
set "OUTPUT=artifacts\publish\%RUNTIME%"

where dotnet >nul 2>nul || (
  echo ERROR: .NET SDK was not found. Install .NET 10 SDK.
  exit /b 1
)
where node >nul 2>nul || (
  echo ERROR: Node.js was not found. Install Node.js 22 or newer.
  exit /b 1
)
where npm >nul 2>nul || (
  echo ERROR: npm was not found.
  exit /b 1
)

dotnet --list-sdks | findstr /b "10." >nul || (
  echo ERROR: MERD requires a .NET 10 SDK.
  exit /b 1
)
for /f %%V in ('node -p "parseInt(process.versions.node.split('.')[0], 10)"') do set "NODE_MAJOR=%%V"
if not defined NODE_MAJOR (
  echo ERROR: The Node.js version could not be determined.
  exit /b 1
)
if %NODE_MAJOR% LSS 22 (
  echo ERROR: MERD requires Node.js 22 or newer.
  exit /b 1
)

echo Building the local Tiptap editor...
pushd "src\MERD.Editor.Tiptap"
if exist package-lock.json (
  call npm ci --no-audit --no-fund
) else (
  call npm install --no-audit --no-fund
)
if errorlevel 1 goto :frontend_error
call npm run typecheck
if errorlevel 1 goto :frontend_error
call npm run build
if errorlevel 1 goto :frontend_error
popd

echo Removing previous build artifacts...
for /d %%P in ("%CD%\src\*") do (
  if exist "%%~fP\bin" rmdir /s /q "%%~fP\bin"
  if exist "%%~fP\obj" rmdir /s /q "%%~fP\obj"
)
if exist "%OUTPUT%" rmdir /s /q "%OUTPUT%"

echo Restoring MERD...
dotnet restore "MERD.sln"
if errorlevel 1 goto :dotnet_error

echo Building MERD...
dotnet build "MERD.sln" -c Release --no-restore
if errorlevel 1 goto :dotnet_error

echo Restoring runtime assets for %RUNTIME%...
dotnet restore "src\MERD.Avalonia\MERD.Avalonia.csproj" -r "%RUNTIME%"
if errorlevel 1 goto :dotnet_error

echo Publishing MERD for %RUNTIME%...
dotnet publish "src\MERD.Avalonia\MERD.Avalonia.csproj" -c Release -r "%RUNTIME%" --self-contained true --no-restore -p:PublishSingleFile=false -o "%OUTPUT%"
if errorlevel 1 goto :dotnet_error

if /i "%RUNTIME:~0,3%"=="win" if not exist "%OUTPUT%\MERD.exe" (
  echo ERROR: Publish completed without producing MERD.exe.
  exit /b 1
)

echo.
echo MERD published successfully to:
echo %CD%\%OUTPUT%
exit /b 0

:frontend_error
popd
echo ERROR: The Tiptap frontend could not be built.
exit /b 1

:dotnet_error
echo ERROR: MERD could not be built or published.
exit /b 1
