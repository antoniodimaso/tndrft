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
  echo ERROR: Typendraft requires a .NET 10 SDK.
  exit /b 1
)
for /f %%V in ('node -p "parseInt(process.versions.node.split('.')[0], 10)"') do set "NODE_MAJOR=%%V"
if not defined NODE_MAJOR (
  echo ERROR: The Node.js version could not be determined.
  exit /b 1
)
if %NODE_MAJOR% LSS 22 (
  echo ERROR: Typendraft requires Node.js 22 or newer.
  exit /b 1
)

echo Building the local editor...
pushd "src\tndrft.Editor.Tiptap"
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
call npm test
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend tests failed.
  exit /b 1
)
call npm run build
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend could not be built.
  exit /b 1
)
popd

echo Building native plug-in web bundles...
node "scripts\build-native-plugin-web.mjs"
if errorlevel 1 (
  echo ERROR: Native plug-in web bundles could not be built.
  exit /b 1
)

echo Removing previous build artifacts...
for %%R in (src tests) do (
  for /d %%P in ("%CD%\%%R\*") do (
    if exist "%%~fP\bin" rmdir /s /q "%%~fP\bin"
    if exist "%%~fP\obj" rmdir /s /q "%%~fP\obj"
  )
)
if exist "%OUTPUT%" rmdir /s /q "%OUTPUT%"

echo Restoring tndrft...
dotnet restore "tndrft.sln"
if errorlevel 1 (
  echo ERROR: Typendraft could not be restored.
  exit /b 1
)

echo Building tndrft...
dotnet build "tndrft.sln" -c Release --no-restore
if errorlevel 1 (
  echo ERROR: Typendraft could not be built.
  exit /b 1
)

echo Running architecture checks...
dotnet test "tests\tndrft.ArchitectureChecks\tndrft.ArchitectureChecks.csproj" -c Release --no-build
if errorlevel 1 (
  echo ERROR: Typendraft architecture checks failed.
  exit /b 1
)

echo Restoring runtime assets for %RUNTIME%...
dotnet restore "src\tndrft.Avalonia\tndrft.Avalonia.csproj" -r "%RUNTIME%"
if errorlevel 1 (
  echo ERROR: Runtime assets for %RUNTIME% could not be restored.
  exit /b 1
)

echo Publishing Typendraft for %RUNTIME%...
dotnet publish "src\tndrft.Avalonia\tndrft.Avalonia.csproj" -c Release -r "%RUNTIME%" --self-contained true --no-restore -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o "%OUTPUT%"
if errorlevel 1 (
  echo ERROR: Typendraft could not be published for %RUNTIME%.
  exit /b 1
)

for %%F in ("%OUTPUT%\*.pdb") do if exist "%%~fF" del /q "%%~fF"

echo Packaging native plug-ins...
node "scripts\package-native-plugins.mjs" Release "%OUTPUT%"
if errorlevel 1 (
  echo ERROR: Native plug-ins could not be packaged.
  exit /b 1
)

if /i "%RUNTIME:~0,3%"=="win" if not exist "%OUTPUT%\tndrft.exe" (
  echo ERROR: Publish completed without producing tndrft.exe.
  exit /b 1
)

echo.
echo Typendraft published successfully to:
echo %CD%\%OUTPUT%
exit /b 0

