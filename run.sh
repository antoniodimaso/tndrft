#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
command -v dotnet >/dev/null || { echo "ERROR: Install the .NET 10 SDK."; exit 1; }
command -v node >/dev/null || { echo "ERROR: Install Node.js 22 or newer."; exit 1; }
command -v npm >/dev/null || { echo "ERROR: npm was not found."; exit 1; }
dotnet --list-sdks | grep -q '^10\.' || { echo "ERROR: MERD requires a .NET 10 SDK."; exit 1; }
node_major="$(node -p "parseInt(process.versions.node.split('.')[0], 10)")"
(( node_major >= 22 )) || { echo "ERROR: MERD requires Node.js 22 or newer."; exit 1; }
(
  cd src/MERD.Editor.Tiptap
  if [[ -f package-lock.json ]]; then npm ci --no-audit --no-fund; else npm install --no-audit --no-fund; fi
  npm run typecheck
  npm run build
)
dotnet build MERD.sln -c Debug
node scripts/package-native-plugins.mjs Debug src/MERD.Avalonia/bin/Debug/net10.0
dotnet run --project src/MERD.Avalonia/MERD.Avalonia.csproj -c Debug --no-build
