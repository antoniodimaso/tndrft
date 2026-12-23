# Typendraft

Typendraft is a local document and note editor built with Avalonia and Tiptap. It is intended for structured notes organized into chapters and pages, with optional tools supplied as plug-ins. Documents are stored locally as `.tndrft` packages. Older documents and local profiles remain accessible through their original app version. External plug-ins must be rebuilt against the current SDK.

Typendraft is tested on Windows. Avalonia supports macOS and Linux, but Typendraft has not been validated on those platforms.

## Features

Core functionality:

- Text formatting and page layout.
- Local package persistence, autosave, and recovery.
- Import and export with explicit warnings for lossy conversions.
- Optional native and external plug-ins.

Native plug-ins provide navigation, a document dictionary, math, drawing and media, code blocks, PDF viewing, and import/export.

## Requirements

- .NET 10 SDK.
- Node.js 22 or newer with npm on PATH.

## Publish

```bat
publish.cmd win-x64
```

Output is written to `artifacts/publish/<runtime>`.
The output includes the application license and the notices for bundled dependencies and assets. See [Third-party notices](docs/THIRD_PARTY_ASSETS.md).
On Windows, double-clicking `publish.cmd` uses `win-x64` and keeps the window open so you can read the result.
Pass the runtime explicitly when running from a terminal or automation to return immediately with the publish exit code.

## Security

External plug-ins run with the current user's permissions and are disabled until trusted. Plug-in security details are maintained in [docs/PLUGIN_SECURITY.md](docs/PLUGIN_SECURITY.md).

Architecture guidance is available in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## License

MIT. See [LICENSE](LICENSE).
