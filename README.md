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
