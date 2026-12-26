# Typendraft

Typendraft is a desktop notebook for courses where taking notes means reading slides, writing equations, and sketching what goes on the board. It brings that work together in one local document you can come back to when it’s time to study.

[Taking notes](#taking-notes) · [Build on Windows](#build-on-windows)

![Typendraft with the chapter and page tree, linear algebra notes and equations on the left, and slide 2 of the lecture PDF on the right](docs/media/editor-overview.jpg)

## Taking notes

### Read the lecture PDF beside your notes

Open the lecture PDF next to the page you’re writing on. When you reopen the document, Typendraft returns you to the same notes page and the same place in the PDF.

### Organize a course as you go

Group your notes into chapters and pages, and keep the pages you’re working on open in tabs. The editor supports rich text, LaTeX equations, code blocks, and images. You can rearrange the workspace panels, and your notes are saved locally with autosave and recovery.

### Sketch what's on the board

Drop a canvas into your notes and draw directly on it. If the instructor sketches a graph or a vector mid-explanation, you can get it down quickly and keep it beside the relevant notes.

![An inline drawing canvas with pen controls and a freehand sketch of how a shear transforms the basis vectors](docs/media/freehand-canvas.jpg)

### Keep the definitions used in your course

Build a glossary using the wording and examples from your own course. When a term or phrase comes up again in your notes, click it to pull up your definition.

![The phrase basis vector in the notes and its course-specific definition in the dictionary panel](docs/media/course-dictionary.jpg)

### Print your notes in chapter order

Export the whole notebook as a single PDF to share, print, or take to class. It follows the order of your chapters and pages and keeps the formatting you see in the editor.

![Four pages from a single PDF export](docs/media/ordered-pdf-export.jpg)

You can also import Markdown, plain text, and DOCX, and export notes as Markdown or plain text.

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
