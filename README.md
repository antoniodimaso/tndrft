# Typendraft

Course material often ends up split between a PDF reader, a text editor, and a notebook for whatever was drawn on the board. Typendraft brings the lecture PDF, typed notes, freehand sketches, and your course glossary into one local `.tndrft` document.

[Study workflows](#study-workflows) · [Features](#features) · [Build on Windows](#build-on-windows)

![Typendraft with the chapter and page tree, linear algebra notes and equations on the left, and slide 2 of the lecture PDF on the right](docs/media/editor-overview.jpg)

## Study workflows

### Read the lecture PDF beside your notes

Keep the source visible while you write. Typendraft saves the active notes page and the PDF reading position with the document, so you can pick up where you left off.

### Sketch what's on the board

Insert a canvas into a notes page and draw a vector, graph, or diagram freehand. The sketch stays beside the explanation that gives it context.

![An inline drawing canvas with pen controls and a freehand sketch of how a shear transforms the basis vectors](docs/media/freehand-canvas.jpg)

### Keep the definitions used in your course

Write a definition with the wording, notation, or example your instructor uses. Typendraft recognizes matching terms and multi-word phrases in your notes. Click one to see your definition in the dictionary panel.

![The phrase basis vector in the notes and its course-specific definition in the dictionary panel](docs/media/course-dictionary.jpg)

### Print your notes in chapter order

Export your notes as one PDF in chapter and page order. Typendraft uses the editor's renderer to preserve formatting, equations, images, and freehand sketches. Dictionary definitions keep their styled boxes. Share the file or print the whole set for class.

![Four pages from one exported PDF showing equations, a freehand sketch, boxed course definitions, and an embedded image](docs/media/ordered-pdf-export.jpg)

## Features

- Organize documents in chapters and pages and keep multiple pages open in tabs.
- Format rich text with headings, lists, and inline styles. Insert LaTeX formulas, numbered code blocks, and images.
- Rearrange dockable panels and customize the workspace.
- Save documents locally with autosave and recovery.
- Import Markdown, plain text, and DOCX. Export PDF, Markdown, and plain text with warnings for conversion loss.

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
