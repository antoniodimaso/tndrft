# Editor plug-ins in printed documents

The desktop PDF exporter renders the saved document revision in a separate, read-only editor. It loads the registered editor extensions and their styles through the same instrumentation used by the interactive editor. Text, node views, images, and canvases are printed by the browser engine. SDK 7 removes the previous PDF fragment projection contract.

The JavaScript SDK passed to `createExtensions(sdk)` exposes `sdk.renderMode`. It is `interactive` in the workspace and `print` in the read-only renderer. Register the same content nodes and marks in both modes. Keep visible content based on the node or mark payload, the theme, and document assets obtained through `sdk.getAssetSource`. The print editor has no live plug-in host session for interactive messages.

- Set `data-editor-interactive` on controls that should be omitted from the PDF. In print mode the editor hides the element and its contents while keeping surrounding document content.
- Use `sdk.renderMode === 'print'` to omit interaction-only extensions or decorations. Keep the corresponding text or content node registered.
- Scope hover and selection styling to `[data-editor-render-mode="interactive"]` on the editor document root.
- If content cannot be rendered, throw through the editor node-view error boundary or set `data-editor-print-error` on the affected content. The host rejects the export and preserves any existing destination.
- Render node views synchronously from document data. Use ordinary image source elements for document assets so the print editor can wait for decoding. The host also waits for fonts before printing.

The native WebView smoke test registers an independent extension with a formula, an asset, a canvas, a print-hidden control, and an explicit render failure.
