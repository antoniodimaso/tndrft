# Tiptap Editor Directives

These instructions inherit the repository-root `AGENTS.md`. They add editor-runtime constraints and must never weaken or contradict the root directives.

## Protocol and extension boundary

- Treat the Avalonia/editor message envelope as a versioned validated protocol. Update both sides, protocol tests, and compatibility policy atomically when its shape or semantics change.
- Do not hardcode concrete plug-in IDs, payload schemas, assets, or behavior in the core editor bundle. Load plug-in extensions through declared contributions and package-owned assets.
- Preserve structurally valid unknown plug-in content and inline marks through editor round trips according to the public contracts. Reject malformed or unsupported mutations before they reach document state.
- Keep editor generation, caret and selection state, snapshot ownership, queued commands, and WebView recreation explicit. Never replay state or a message against an obsolete generation.
- Keep Lectern and every other plug-in-owned script, stylesheet, worker, image, and HTML resource out of the core editor source and bundle.

## Implementation and verification

- Keep schema, commands, status calculation, transport, and plug-in extension loading in separate cohesive modules. Do not solve protocol or state defects with DOM-shape assumptions scattered through unrelated files.
- Revoke temporary URLs, detach listeners, cancel obsolete work, and bound queues or transfers when a page or WebView generation is replaced.
- After TypeScript changes, run type-checking, the JavaScript test suite, and the production bundle build. Add a cross-boundary .NET or WebView smoke test when the change affects the native bridge or packaged assets.
