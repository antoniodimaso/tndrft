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

MERD loads packaged plug-ins from `plugins` beside the application and from `%LOCALAPPDATA%\MERD\Plugins`. Plug-ins authored by `antoniodim` are classified as Native; bundled Native capabilities use the same registry and public contracts as external plug-ins.

