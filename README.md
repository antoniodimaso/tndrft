## Requirements

- .NET 10 SDK;
- Node.js 22 or newer with npm;
- a native web runtime.

## Run from source

### Windows

```bat
run.cmd
```

### macOS or Linux

```bash
./run.sh
```

## Build manually

```powershell
cd src/MERD.Editor.Tiptap
npm install --no-audit --no-fund
npm run typecheck
npm run build
cd ../..

dotnet restore MERD.sln
dotnet build MERD.sln -c Release
```

## Data locations
Autosaves and logs are kept under the platform's local application-data directory in a `MERD` folder. On Windows this is usually:

```text
%LOCALAPPDATA%\MERD
```
<<<<<<< Updated upstream
=======

When an operation fails, check the newest file under the version-specific directory inside `Logs`, for example:

```text
%LOCALAPPDATA%\MERD\Logs\0.2.4
```

Separating diagnostics by application version prevents obsolete WPF and current Avalonia failures from being mixed in the same daily log. Recoverable editor and UI errors are reported instead of silently terminating the process whenever continuing is considered safe.

## Version 0.2.4

Fixes interactive Tiptap node views for images, formulas and drawings. Vanilla JavaScript node views now update and delete nodes through `getPos()` and explicit ProseMirror transactions instead of framework-only helper props. Node actions are guarded so JavaScript failures retain their operation name and stack trace, and drawing data is normalized before rendering.

## Version 0.2.3

Adds a Windows application manifest declaring supported operating systems, per-monitor DPI awareness and long-path support. This allows Avalonia's native control host to create the child window required by `NativeWebView` on Windows. Diagnostic logs are separated by MERD version.

## Version 0.2.2

Fixes the Avalonia multiline-dialog scrollbar API, null-safe NativeWebView messages, deterministic logging and resource disposal. It also documents and revalidates the one-way module dependency boundaries.
>>>>>>> Stashed changes
