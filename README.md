# MERD

MERD is a local-first rich-document editor. Avalonia provides the desktop shell, Tiptap edits each page, and documents are stored locally as `.merd` files.

## Run

```bat
run.cmd
```

## Publish

```bat
publish.cmd win-x64
```

Published files are written to:

```text
artifacts\publish\win-x64\
```

La pubblicazione è self-contained e single-file: nella cartella principale rimangono `MERD.exe` e le sole directory di runtime (`editor`, `plugins` ed eventualmente `MERD.exe.WebView2`). Le DLL del runtime .NET non vengono più esposte una per una nella directory principale.

Logs are written to:

```text
%LOCALAPPDATA%\MERD\Logs\0.4.0\
```

## Plug-ins

Bundled plug-ins are published in `plugins` beside the application. Install an external plug-in by copying its complete package folder, including `plugin.json`, into `%LOCALAPPDATA%\MERD\Plugins`.

External plug-ins are disabled by default because they can execute .NET and JavaScript code with the current user's permissions. Enable one from **Plug-ins > Open plug-ins list** only after verifying its source. MERD stores a fingerprint of the trusted package in `%LOCALAPPDATA%\MERD\plugin-settings.json`; any package change invalidates that trust and requires confirmation again after restart.

Plug-in versions are independent from the MERD application version. Each bundled plug-in starts at `0.1.0`; `minimumMerdVersion` separately declares host compatibility.

## Recovery

Dirty documents are snapshotted every 30 seconds under `%LOCALAPPDATA%\MERD\Recovery`. After an interrupted session, MERD offers to restore the newest valid snapshot. A successful save or an explicit discard removes the corresponding recovery copy.
