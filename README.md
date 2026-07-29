# MERD

**MERD — Minimal Editor for Rich Documents** is a lightweight, local-first, modular document editor for Windows.

> No bullshit. Just documents.

## Requirements

Choose either of these development setups:

- Windows 10 or Windows 11 with the **.NET 10 SDK** installed; or
- Visual Studio 2026 (18.0 or later) with the **.NET desktop development** workload.

The .NET runtime alone is not enough to build MERD. Verify the SDK installation from a new terminal:

```powershell
dotnet --list-sdks
```

At least one installed version must start with `10.`.

To install the SDK with WinGet:

```powershell
winget install Microsoft.DotNet.SDK.10
```

## Run from source

From the repository root, run:

```bat
run.cmd
```

Equivalent command:

```powershell
dotnet run --project .\src\MERD.Wpf\MERD.Wpf.csproj
```

With Visual Studio, open `MERD.sln`, set `MERD.Wpf` as the startup project, and press `F5`.

## Build

```powershell
dotnet restore .\MERD.sln
dotnet build .\MERD.sln --configuration Release
```

Generated `bin`, `obj`, and `artifacts` directories are intentionally ignored by Git.

## Publish a standalone `.exe`

For the common 64-bit Windows target:

```bat
publish.cmd
```

For Windows on ARM64:

```bat
publish.cmd win-arm64
```

The self-contained executable is written to:

```text
artifacts\publish\<runtime>\MERD.exe
```

A self-contained build includes the required .NET runtime, so the destination computer does not need a separate .NET installation.

## Current features

- classic, low-overhead WPF interface with a single dedicated formatting toolbar;
- dark-gray workspace with a centered A4 editing surface and zoom;
- chapters, subchapters, and pages;
- rich-text formatting, paragraph styles, lists, and alignment;
- resizable images;
- LaTeX formulas using `$$...$$` markers;
- resizable freehand drawing boxes;
- local `.merd` package format based on JSON, assets, and ZIP;
- autosave and backup;
- Markdown and DOCX import;
- Markdown and PDF export;
- no backend, account, database, or network dependency.

## Source layout

```text
src/
├── MERD.Domain          Document model and domain rules
├── MERD.Application     Use cases and application contracts
├── MERD.Infrastructure  .merd storage, filesystem, autosave, and backups
├── MERD.ImportExport    Markdown, DOCX, and PDF conversion
├── MERD.Presentation    UI-independent presentation state and view models
└── MERD.Wpf             Windows interface, WPF rendering, and editor controls
```

Only `MERD.Wpf` directly depends on WPF. Document data, application logic, storage, and conversion remain isolated in their own modules.

## Basic usage

1. Create a document with **File > New**.
2. Use the structure pane to add chapters, subchapters, and pages.
3. Select a page and write on the A4 surface.
4. Use the formatting toolbar for typography, colors, alignment, and lists.
5. Insert images, formulas, or drawing boxes from the **Insert** menu.
6. Save the project as a `.merd` file.
7. Export a copy as PDF or Markdown when needed.

MERD autosaves dirty documents. If the previous session ended unexpectedly, the application offers to recover the latest autosave on startup.


## Error handling and logs

User-interface commands are protected by a central error boundary. When an operation fails, MERD keeps the window open whenever recovery is safe, shows a readable error message, and writes the technical stack trace to:

```text
%LOCALAPPDATA%\MERD\Logs
```

Include the newest log file when reporting a reproducible failure.

## Current limitations

- pages are logical A4 editing surfaces, not yet a seamless multi-page Word-style flow;
- images are flow blocks and do not yet support floating text wrapping;
- complex DOCX layouts may be simplified during import;
- PDF output is not guaranteed to be pixel-identical to Microsoft Word;
- PDF files are export targets, not editable import sources.

## Troubleshooting

### `Microsoft.DotNet.Cli.Parser` / JSON error beginning with `<`

MERD does not require a `global.json` file. If an older copy of the project contains one, delete it:

```powershell
Remove-Item .\global.json -Force
```

The `<` error means that the file contains HTML instead of JSON, commonly because a web page was saved under the filename `global.json`.

### No .NET SDK found

Run:

```powershell
dotnet --list-sdks
```

If no version beginning with `10.` is listed, install the .NET 10 SDK and open a new terminal before running the build again.
