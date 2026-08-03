# MERD

MERD is a local-first rich-document editor built with Avalonia and Tiptap. Documents are stored locally as `.merd` packages.

Status: beta. The project is suitable for public testing; pre-1.0 compatibility changes remain possible.

## Features

- Page and chapter organization.
- Rich text, media, math, code, dictionary, and embedded PDF reference tools.
- Local autosave recovery and atomic document writes.
- Native and external plug-in support.

## Requirements

- .NET 10 SDK.
- Node.js 22 or newer.

## Build and run

Windows:

```bat
run.cmd
```

Linux or macOS:

```bash
./run.sh
```

## Verification

```bash
cd src/MERD.Editor.Tiptap
npm ci
npm run typecheck
npm run build
cd ../../
dotnet build MERD.sln -c Release
dotnet run --project tests/MERD.ArchitectureChecks -c Release --no-build
```

## Publish

```bat
publish.cmd win-x64
```

Output is written to `artifacts/publish/<runtime>`.

## Security

External plug-ins run with the current user's permissions and are disabled until trusted. See [SECURITY.md](SECURITY.md) and [plug-in security](docs/PLUGIN_SECURITY.md).

Architecture and contribution guidance are available in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) and [CONTRIBUTING.md](CONTRIBUTING.md).

## License

MIT. See [LICENSE](LICENSE).
