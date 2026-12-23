@echo off
setlocal
set "RUNTIME=%~1"
set "PAUSE_ON_EXIT="
set "PUBLISH_EXIT=0"
if not defined RUNTIME (
  set "RUNTIME=win-x64"
  set "PAUSE_ON_EXIT=1"
)

cd /d "%~dp0" || (
  echo ERROR: The Typendraft source directory could not be opened.
  goto :failed
)
set "OUTPUT=artifacts\publish\%RUNTIME%"

set "MISSING_PREREQUISITES="
where dotnet >nul 2>nul
if errorlevel 1 (
  echo ERROR: Install the .NET 10 SDK and make dotnet available on PATH.
  set "MISSING_PREREQUISITES=1"
) else (
  dotnet --list-sdks | findstr /l /b "10." >nul || (
    echo ERROR: The .NET 10 SDK was not found. The .NET runtime alone cannot build Typendraft.
    set "MISSING_PREREQUISITES=1"
  )
)

where node >nul 2>nul
if errorlevel 1 (
  echo ERROR: Install Node.js 22 or newer and make node available on PATH.
  set "MISSING_PREREQUISITES=1"
) else (
  node -e "process.exit(Number(process.versions.node.split('.')[0]) >= 22 ? 0 : 1)"
  if errorlevel 1 (
    echo ERROR: Typendraft requires Node.js 22 or newer.
    set "MISSING_PREREQUISITES=1"
  )
)

where npm.cmd >nul 2>nul || (
  echo ERROR: npm was not found on PATH. Install Node.js with npm.
  set "MISSING_PREREQUISITES=1"
)
if defined MISSING_PREREQUISITES goto :failed

echo Building the local editor...
pushd "src\tndrft.Editor.Tiptap" || (
  echo ERROR: The Tiptap editor directory could not be opened.
  goto :failed
)
if exist package-lock.json (
  call npm ci --no-audit --no-fund
) else (
  call npm install --no-audit --no-fund
)
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend dependencies could not be installed.
  goto :failed
)
call npm run typecheck
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend failed type checking.
  goto :failed
)
call npm test
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend tests failed.
  goto :failed
)
call npm run build
if errorlevel 1 (
  popd
  echo ERROR: The Tiptap frontend could not be built.
  goto :failed
)
popd

echo Building native plug-in web bundles...
node "scripts\build-native-plugin-web.mjs"
if errorlevel 1 (
  echo ERROR: Native plug-in web bundles could not be built.
  goto :failed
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
  goto :failed
)

echo Building tndrft...
dotnet build "tndrft.sln" -c Release --no-restore
if errorlevel 1 (
  echo ERROR: Typendraft could not be built.
  goto :failed
)

echo Running architecture checks...
dotnet test "tests\tndrft.ArchitectureChecks\tndrft.ArchitectureChecks.csproj" -c Release --no-build
if errorlevel 1 (
  echo ERROR: Typendraft architecture checks failed.
  goto :failed
)

echo Restoring runtime assets for %RUNTIME%...
dotnet restore "src\tndrft.Avalonia\tndrft.Avalonia.csproj" -r "%RUNTIME%"
if errorlevel 1 (
  echo ERROR: Runtime assets for %RUNTIME% could not be restored.
  goto :failed
)

echo Publishing Typendraft for %RUNTIME%...
dotnet publish "src\tndrft.Avalonia\tndrft.Avalonia.csproj" -c Release -r "%RUNTIME%" --self-contained true --no-restore -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o "%OUTPUT%"
if errorlevel 1 (
  echo ERROR: Typendraft could not be published for %RUNTIME%.
  goto :failed
)

for %%F in ("%OUTPUT%\*.pdb") do if exist "%%~fF" del /q "%%~fF"

echo Packaging native plug-ins...
node "scripts\package-native-plugins.mjs" Release "%OUTPUT%"
if errorlevel 1 (
  echo ERROR: Native plug-ins could not be packaged.
  goto :failed
)

echo Packaging distribution notices...
node "scripts\package-distribution-notices.mjs" "%OUTPUT%" "src\tndrft.Avalonia\obj\project.assets.json" "src\tndrft.Avalonia\bin\Release\net10.0\%RUNTIME%\tndrft.deps.json"
if errorlevel 1 (
  echo ERROR: Distribution notices could not be packaged.
  goto :failed
)

if /i "%RUNTIME:~0,3%"=="win" if not exist "%OUTPUT%\tndrft.exe" (
  echo ERROR: Publish completed without producing tndrft.exe.
  goto :failed
)

echo.
echo Typendraft published successfully to:
echo %CD%\%OUTPUT%
goto :finish

:failed
echo.
echo Typendraft publish failed. See the errors above.
set "PUBLISH_EXIT=1"

:finish
if defined PAUSE_ON_EXIT pause
exit /b %PUBLISH_EXIT%

