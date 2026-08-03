# MERD

MERD is a document editor built with Avalonia and Tiptap. Documents are stored locally as `.merd` packages.
Suitable for: 
- students who require a lightweight note-taking app;
- users who don't need feature-bloated text editors (with the ability to easily disable unwanted plug-ins from the menu);
- users who have always desired a fully customizable text editor: develop and add features as you please.

MERD has been extensively tested on Windows. Avalonia provides cross-platform support for macOS and Linux, but MERD has not yet been tested in those environments.


## Features

MERD includes the following core functionalities:

- basic text formatting: size, font, colour, highlighter, text alignment (and more);
- autosave and recovery;

And the following native plug-ins:
- Navigation: organise your notes in chapters and pages;
- Dictionary: personal dictionary for your own definitions;
- Math: write math formulas and expressions (includes inline math);
- Canvas: free drawing;
- Import & Export;
- Code Block.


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

## License

MIT. See [LICENSE](LICENSE).
