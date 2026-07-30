# MERD

**MERD — Minimal Editor for Rich Documents** is a local-first, modular document editor built with Avalonia and Tiptap.

> No bullshit. Just documents.

## Architecture

MERD deliberately separates application concerns:

- `MERD.Domain` defines documents, chapters, pages, blocks, styles and assets.
- `MERD.Application` contains use cases and platform contracts.
- `MERD.Infrastructure` reads and writes `.merd` ZIP packages, autosaves, backups and logs.
- `MERD.ImportExport` imports Markdown/DOCX and exports Markdown/PDF.
- `MERD.Presentation` contains UI state and commands without Avalonia types.
- `MERD.Editor.Contracts` defines the versioned JSON protocol between C# and the editor.
- `MERD.Avalonia` is the cross-platform desktop shell: menus, navigator, dialogs and native platform integration.
- `MERD.Editor.Tiptap` is the embedded Tiptap/ProseMirror editor, including formulas, images and drawing boxes.

Avalonia controls the application. Tiptap controls the open page. C# controls data, files and formats.

Dependency direction is intentionally one-way:

```text
MERD.Domain
    ↑
MERD.Application
    ↑                 ↑
MERD.Infrastructure  MERD.ImportExport
    ↑                 ↑
MERD.Presentation     │
    ↑                 │
MERD.Avalonia (composition root)

MERD.Editor.Contracts ← MERD.Avalonia → MERD.Editor.Tiptap through JSON messages
```

`MERD.Avalonia` is the outer composition root, so it is the only .NET module allowed to know the concrete storage, import/export and UI adapters at startup. The inner modules never reference Avalonia, NativeWebView, HTML, Tiptap or ProseMirror. Infrastructure and import/export implement contracts declared by `MERD.Application`; they do not call the desktop shell.

## Current features

- minimal desktop UI with classic menus and one compact formatting toolbar;
- Avalonia desktop shell for Windows, macOS and Linux;
- local Tiptap/ProseMirror editor hosted in Avalonia `NativeWebView`;
- rich-text formatting, headings, alignment, lists, keyboard shortcuts, undo and redo;
- chapters, subchapters and logical A4 pages;
- resizable images stored as project assets;
- block LaTeX formulas rendered locally with KaTeX, including `$$...$$` input;
- resizable freehand drawing boxes;
- `.merd` documents stored as versioned JSON and assets inside ZIP packages;
- autosave, backups, guarded page switching and diagnostic logs;
- Markdown and DOCX import;
- Markdown and PDF export.

Logical A4 pages are independent document pages selected from the navigator. Automatic Word-style text flow from one physical sheet into the next is not part of this release.

## Requirements

- .NET 10 SDK;
- Node.js 22 or newer with npm;
- a native web runtime:
  - Windows: Microsoft Edge WebView2;
  - macOS: WKWebView is included with the operating system;
  - Linux: WPE WebKit, for example `libwpewebkit-2.0-1` on recent Debian/Ubuntu.

Node.js is needed only to compile the local editor bundle. The published application runs locally, does not start a Node.js server and does not require a MERD backend or database.

## Run from source

### Windows

```bat
run.cmd
```

### macOS or Linux

```bash
./run.sh
```

The script installs the version-pinned frontend dependencies, type-checks and bundles Tiptap locally, then launches the Avalonia project. On the first successful frontend install, npm creates `package-lock.json`; commit that file to make transitive dependency resolution reproducible.

## Build manually

```powershell
cd src/MERD.Editor.Tiptap
npm install --no-audit --no-fund
npm run typecheck
npm run build
cd ../..

dotnet restore MERD.sln
dotnet build MERD.sln -c Release
```

## Publish

### Windows x64

```bat
publish.cmd win-x64
```

Output:

```text
artifacts\publish\win-x64\
```

### Other targets

```bat
publish.cmd win-arm64
publish.cmd linux-x64
publish.cmd osx-x64
publish.cmd osx-arm64
```

On macOS or Linux:

```bash
./publish.sh linux-x64
./publish.sh osx-arm64
```

The application is published as a self-contained folder rather than a single executable because the local HTML, JavaScript, CSS, fonts and native WebView components are application resources.

## Visual Studio / Rider

Before building from an IDE, build the editor bundle once:

```powershell
cd src/MERD.Editor.Tiptap
npm install
npm run typecheck
npm run build
```

Then open `MERD.sln` and use `MERD.Avalonia` as the startup project.

## MERD file format

A `.merd` file is a ZIP package containing a manifest, the platform-neutral document model and binary assets. Tiptap JSON is converted at the editor boundary; Avalonia, HTML, DOM and browser-specific objects are never serialized into the document.

This preserves the existing neutral MERD format while allowing the editor implementation to evolve independently.

## Data locations

Autosaves and logs are kept under the platform's local application-data directory in a `MERD` folder. On Windows this is usually:

```text
%LOCALAPPDATA%\MERD
```

When an operation fails, check the newest file under the version-specific directory inside `Logs`, for example:

```text
%LOCALAPPDATA%\MERD\Logs\0.2.7
```

Separating diagnostics by application version prevents obsolete WPF and current Avalonia failures from being mixed in the same daily log. Recoverable editor and UI errors are reported instead of silently terminating the process whenever continuing is considered safe.

## Version 0.2.7

Streamlines the formatting toolbar with locally bundled Fluent UI System Icons, removes justify, superscript and subscript commands, gives alignment and list controls separate groups, and moves the remove-highlight action into the highlight picker. Redundant toolbar and navigator headings are gone, the Help menu has been removed, and custom dialogs now apply explicit surface and foreground brushes so confirmation and prompt text remains visible.

## Version 0.2.5

Refreshes the desktop and embedded-editor interface using Fluent-style spacing, semantic design tokens, stronger section hierarchy and clearer control grouping. The document outline is resizable, status information is divided into scannable segments, and interactive image, formula and drawing controls now share a consistent command-bar treatment. Text and highlight colors use Avalonia's native drop-down `ColorPicker`; raw hexadecimal prompts are no longer part of the normal workflow.

## Version 0.2.4

Fixes interactive Tiptap node views for images, formulas and drawings. Vanilla JavaScript node views now update and delete nodes through `getPos()` and explicit ProseMirror transactions instead of framework-only helper props. Node actions are guarded so JavaScript failures retain their operation name and stack trace, and drawing data is normalized before rendering.

## Version 0.2.3

Adds a Windows application manifest declaring supported operating systems, per-monitor DPI awareness and long-path support. This allows Avalonia's native control host to create the child window required by `NativeWebView` on Windows. Diagnostic logs are separated by MERD version.

## Version 0.2.2

Fixes the Avalonia multiline-dialog scrollbar API, null-safe NativeWebView messages, deterministic logging and resource disposal. It also documents and revalidates the one-way module dependency boundaries.
