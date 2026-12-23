#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
runtime="${1:-linux-x64}"
output="artifacts/publish/$runtime"
command -v dotnet >/dev/null || { echo "ERROR: Install the .NET 10 SDK."; exit 1; }
command -v node >/dev/null || { echo "ERROR: Install Node.js 22 or newer."; exit 1; }
command -v npm >/dev/null || { echo "ERROR: npm was not found."; exit 1; }
dotnet --list-sdks | grep -q '^10\.' || { echo "ERROR: Typendraft requires a .NET 10 SDK."; exit 1; }
node_major="$(node -p "parseInt(process.versions.node.split('.')[0], 10)")"
(( node_major >= 22 )) || { echo "ERROR: Typendraft requires Node.js 22 or newer."; exit 1; }
(
  cd src/tndrft.Editor.Tiptap
  if [[ -f package-lock.json ]]; then npm ci --no-audit --no-fund; else npm install --no-audit --no-fund; fi
  npm run typecheck
  npm test
  npm run build
)
find src tests -type d \( -name bin -o -name obj \) -prune -exec rm -rf {} +
rm -rf "$output"
dotnet restore tndrft.sln
dotnet build tndrft.sln -c Release --no-restore
dotnet test tests/tndrft.ArchitectureChecks/tndrft.ArchitectureChecks.csproj -c Release --no-build
dotnet restore src/tndrft.Avalonia/tndrft.Avalonia.csproj -r "$runtime"
dotnet publish src/tndrft.Avalonia/tndrft.Avalonia.csproj -c Release -r "$runtime" --self-contained true --no-restore -p:PublishSingleFile=false -o "$output"
node scripts/package-native-plugins.mjs Release "$output"
node scripts/package-distribution-notices.mjs "$output" src/tndrft.Avalonia/obj/project.assets.json "src/tndrft.Avalonia/bin/Release/net10.0/$runtime/tndrft.deps.json"
echo "Typendraft published successfully to $output"
