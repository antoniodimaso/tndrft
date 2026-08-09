# MERD

MERD is a local document and note editor built with Avalonia and Tiptap. It is intended for structured notes organized into chapters and pages, with optional tools supplied as plug-ins. Documents are stored locally as `.merd` packages.

MERD is tested on Windows. Avalonia supports macOS and Linux, but MERD has not been validated on those platforms.

## Features

Core functionality:

- Text formatting and page layout.
- Local package persistence, autosave, recovery, and backups.
- Import and export with explicit warnings for lossy conversions.
- Optional native and external plug-ins.

Native plug-ins provide navigation, a document dictionary, math, drawing and media, code blocks, PDF viewing, and import/export.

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

## Publish

```bat
publish.cmd win-x64
```

Output is written to `artifacts/publish/<runtime>`.

## Security

External plug-ins run with the current user's permissions and are disabled until trusted. See [SECURITY.md](SECURITY.md) and [plug-in security](docs/PLUGIN_SECURITY.md).

Architecture and contribution guidance are available in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) and [CONTRIBUTING.md](CONTRIBUTING.md).
Current constraints are documented in [docs/LIMITATIONS.md](docs/LIMITATIONS.md).

## License

MIT. See [LICENSE](LICENSE).
