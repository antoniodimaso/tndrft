# Typendraft

Typendraft is a desktop rich-text editor for documents organized into chapters and pages. It saves each document as a local `.tndrft` file.

[Features](#features) · [Editor demo](#editor-demo) · [Build on Windows](#build-on-windows)

![Typendraft showing the formatting toolbar, the chapter and page tree, and an open page with a formula and an embedded chart](docs/media/editor-overview.jpg)

## Features

- Organize documents in chapters and pages and keep multiple pages open in tabs.
- Format rich text with headings, lists, and inline styles.
- Insert LaTeX formulas, numbered code blocks, images, drawings, and dictionary entries.
- Rearrange dockable panels and view PDFs alongside the editor.
- Save documents locally with autosave and recovery.
- Import Markdown, plain text, and DOCX. Export PDF, Markdown, and plain text with warnings for conversion loss.

## Editor demo

Switch pages, edit a LaTeX formula, and add a line to a code block.

![Typendraft switching pages, editing and rendering a LaTeX formula, and adding a line to a code block](docs/media/plugin-demo.gif)

[View the code block screenshot](docs/media/editor-code.jpg)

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
