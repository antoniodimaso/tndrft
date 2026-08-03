# Architecture

MERD separates document rules from desktop and web technologies.

- `MERD.Domain` defines documents, blocks, assets, and validation.
- `MERD.Application` coordinates sessions, persistence, recovery, import, and export.
- `MERD.Presentation` contains UI state and commands without Avalonia controls.
- `MERD.Infrastructure` implements package storage and platform services.
- `MERD.Extensibility` discovers, validates, and projects plug-in content.
- `MERD.Avalonia` composes the desktop application and hosts the editor bridge.
- `MERD.Editor.Tiptap` provides page editing and the PDF viewer.
- `MERD.Plugins` contains bundled capabilities.

## Persistence

`.merd` files are ZIP packages containing a manifest, document JSON, and assets. Lectern PDFs are stored as package assets; local source paths are not persisted. Saves and exports use isolated snapshots and atomic replacement. Unsupported editor content is rejected before the domain page is changed.

## Boundaries

Domain and application projects do not depend on Avalonia or Tiptap. Plug-ins use contracts and registered services. Architecture checks enforce project and editor ownership boundaries.
