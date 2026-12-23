# Typendraft

Typendraft is a desktop editor for documents and notes organized into chapters and pages. It uses Avalonia for the workspace and Tiptap for rich-text editing. Documents are stored locally as `.tndrft` packages.

## Features

- Text formatting and page layout.
- Local package persistence, autosave, and recovery.
- Import and export with explicit warnings for lossy conversions.
- Dockable panels and plug-ins for navigation, dictionary entries, math, drawing, media, code blocks, PDF viewing, and additional formats.

## Build on Windows

The desktop app is tested on Windows. To build the Windows x64 package, install the .NET 10 SDK and Node.js 22 or newer with npm. Make sure `dotnet`, `node`, and `npm` are on your `PATH`. The app uses the [Microsoft Edge WebView2 Runtime](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution) when it runs.

Run this from the repository root in PowerShell.

```powershell
.\publish.cmd win-x64
```

The script builds the web bundles, compiles the solution in Release, runs the web and architecture tests, and packages the app with its native plug-ins and third-party notices. Open `artifacts/publish/win-x64/tndrft.exe` from the generated folder. Keep the editor and plug-in folders alongside the executable.

You can also double-click `publish.cmd` to build for Windows x64. The window stays open so you can read the result.

## Code walkthroughs

1. **Export the reviewed document revision.** The [desktop export workflow](src/tndrft.Avalonia/Services/DesktopExportCoordinator.cs) prepares an export before asking for confirmation. The [import/export coordinator](src/tndrft.Application/Services/ImportExportCoordinator.cs) analyzes conversion loss and writes the same document snapshot, even if the current document changes while the confirmation is open.
2. **Follow an editor command across the bridge.** The desktop starts with a typed [editor command](src/tndrft.Presentation/Abstractions/EditorCommand.cs). The [desktop bridge](src/tndrft.Avalonia/Editor/EditorCommandCoordinator.cs) translates it into a protocol message that the [Tiptap dispatcher](src/tndrft.Editor.Tiptap/src/editor-commands.ts) turns into an editing operation.
3. **Restore a hidden panel.** The [restore planner](src/tndrft.Avalonia/Docking/WorkspacePanelRestorePlanner.cs) uses the saved layout to decide where the panel belongs. It selects a tab position in the original group or plans a split with the saved proportion. The [docking host](src/tndrft.Avalonia/Docking/DockWorkspaceHost.axaml.cs) applies that plan to the existing view.

See the [architecture guide](docs/ARCHITECTURE.md) for the application layers, document format, and plug-in boundaries.

## Compatibility

Use the corresponding earlier app version to open older document packages and local profiles. External plug-ins must be rebuilt against the current SDK.

## Security

External plug-ins run with the current user's permissions and are disabled until trusted. Plug-in security details are maintained in [docs/PLUGIN_SECURITY.md](docs/PLUGIN_SECURITY.md).

## License

MIT. See the [project license](LICENSE) and [third-party notices](docs/THIRD_PARTY_ASSETS.md).
