# Typendraft

Taking notes in class can mean switching between a PDF reader, a text editor and a notebook for sketches. Typendraft is a desktop app that keeps the lecture PDF beside your notes and lets you type, write equations and draw on the same page.

[Taking notes](#taking-notes) · [Build on Windows](#build-on-windows)

![Typendraft showing a chapter and page tree next to linear algebra notes, with the lecture PDF on the right](docs/media/editor-overview.jpg)

## Taking notes

### Pick up where you left off

When you reopen a notebook, Typendraft remembers which notes page you had open and where you stopped reading in the lecture PDF.

### Organize a course as you go

Organize a course into chapters and pages. Keep several pages open in tabs and rearrange the workspace panels. Format your text and add LaTeX equations, code blocks or images. Your notes are stored locally with autosave and recovery.

### Sketch what's on the board

When your instructor draws a graph or a vector, add a canvas to your notes and sketch it freehand beside the explanation.

![An inline drawing canvas with pen controls and a freehand sketch of how a shear transforms the basis vectors](docs/media/freehand-canvas.jpg)

### Keep the definitions used in your course

Build a glossary using your instructor’s wording and examples. Click a matching term or phrase in your notes to see your definition.

![The phrase basis vector in the notes and its course-specific definition in the dictionary panel](docs/media/course-dictionary.jpg)

### Export the whole notebook

Create a single PDF to share or print. It keeps your chapters and pages in order and preserves the formatting you see in the editor.

![Four pages from a single PDF export](docs/media/ordered-pdf-export.jpg)

Import existing notes from Markdown, plain text or DOCX. You can also export to Markdown or plain text.

## Build on Windows

Install the .NET 10 SDK and Node.js 22 or newer with npm to build the Windows x64 package. The app requires the [Microsoft Edge WebView2 Runtime](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution).

Run this from the repository root in PowerShell.

```powershell
.\publish.cmd win-x64
```

Open `artifacts/publish/win-x64/tndrft.exe` after the build finishes. Keep the editor and plug-in folders alongside the executable.

## Project documentation

- [Architecture and document format](docs/ARCHITECTURE.md)
- [Plug-in development](docs/PLUGIN_DEVELOPMENT.md)
- [Plug-in security](docs/PLUGIN_SECURITY.md)

## Compatibility

Use the corresponding earlier app version to open older document packages and local profiles. External plug-ins must be rebuilt against the current SDK.

## License

MIT. See the [project license](LICENSE) and [third-party notices](docs/THIRD_PARTY_ASSETS.md).
