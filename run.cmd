@echo off
setlocal
cd /d "%~dp0"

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
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend dependencies could not be installed.
  exit /b 1
)
call npm run typecheck
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend failed type checking.
  exit /b 1
)
call npm run build
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend could not be built.
  exit /b 1
)
popd

echo Starting MERD...
dotnet build "MERD.sln" -c Debug
if errorlevel 1 exit /b 1
node "scripts\package-native-plugins.mjs" Debug "src\MERD.Avalonia\bin\Debug\net10.0"
if errorlevel 1 exit /b 1
dotnet run --project "src\MERD.Avalonia\MERD.Avalonia.csproj" -c Debug --no-build
exit /b %errorlevel%

