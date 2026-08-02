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

Logs are written to:

```text
%LOCALAPPDATA%\MERD\Logs\0.4.0\
```

## Plug-ins

Bundled plug-ins are published in `plugins` beside the application. Install an external plug-in by copying its complete package folder, including `plugin.json`, into `%LOCALAPPDATA%\MERD\Plugins`. Enabled states are stored in `%LOCALAPPDATA%\MERD\plugin-settings.json` and take effect after restarting MERD.
