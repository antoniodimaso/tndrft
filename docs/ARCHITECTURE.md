# Architecture

MERD separates document rules from desktop and web technologies. The compiled project graph is acyclic and verified against an explicit allowlist.

- `MERD.Kernel` contains dependency-free shared value types.
- `MERD.Domain` defines the document model, content types, assets, and validation rules.
- `MERD.Application` coordinates sessions, document operations, recovery, and conversion contracts.
- `MERD.Presentation` contains workspace state and commands without Avalonia controls.
- `MERD.Infrastructure` implements `.merd` storage, recovery files, clocks, paths, and diagnostics.
- `MERD.Plugin.SDK` defines the host-independent plug-in API.
- `MERD.Extensibility.Contracts` exposes stable host contracts without depending on the plug-in loader.
- `MERD.Extensibility` verifies, loads, and projects plug-in content through host-owned capabilities.
- `MERD.Avalonia` composes the desktop host and owns platform interaction.
- `MERD.Editor.Contracts` defines the versioned editor protocol.
- `MERD.Editor.Tiptap` implements page editing and the packaged Lectern viewer.
- `MERD.Plugins` contains the native plug-ins.

Application and Import/Export do not depend on the plug-in SDK. Infrastructure and Presentation
depend only on the host-contract assembly, never on the Extensibility implementation. Collection
of the plug-in requirements embedded in a document belongs to Domain. Avalonia is the composition
root allowed to connect the implementations.

Domain aggregates expose immutable collections and no public setters or parameterless constructors.
Application commands, importers, persistence mappers, plug-in adapters, and editor mappers all use
the same validated public factories and explicit copy methods. Rehydration builds a complete project
and runs `DomainRules` before returning it. Domain internals are visible only to test assemblies; no
production assembly is a friend of Domain.

## Persistence

Format version 10 stores persistence DTOs, a hash-and-length manifest, and content-addressed immutable assets in a self-contained ZIP package. Saves stream assets through a temporary package, validate it completely, flush it to disk, and then atomically replace the destination; the returned project rebinds lazy assets to that destination. Backups are produced by the same replacement operation.

Every load is bounded by package, entry, document, asset, and expanded-size limits. Paths, checksums, manifest inventory, migrations, plug-in requirements, and domain rules are validated before a project reaches the session. Plug-in migrations are ordered and followed by another validation pass.

## Editor boundary

The Avalonia bridge accepts only the packaged editor origin and blocks other navigation. Messages use a versioned envelope, validated command identifiers, bounded queues, transfer limits, timeouts, and explicit recovery behavior. Large assets are transferred in chunks and retained in the web runtime as revocable blob URLs rather than base64 strings.

Transport coordination, message routing, transfer/replay, structural mapping, plug-in-content mapping, style mapping, export flow, and plug-in UI composition are separated into dedicated components. Unsupported or malformed editor content is rejected before the domain page is changed.

## Plug-ins

Plug-ins register declared capabilities through the SDK. SDK 2.0 uses the same immutable
`PluginValidationResult` contract for document state, block, inline, and host-adapted content;
validators receive typed SDK values and must be pure, deterministic, bounded, and UI-independent.
External packages are disabled until their fingerprint is trusted; packages are copied, verified,
and loaded from a fingerprint-addressed cache. Plug-ins run in process and are fully trusted code.
This is a documented security boundary, not a sandbox.

When a registered plug-in rejects persisted state or content, the host removes it from the active
document projection. Blocks and inline content become fallback text, while the complete typed
payload, asset bindings, fallback, extension data, scope, and content identity are retained once in
the document quarantine. Content owned by an unavailable plug-in remains opaque and active because
unavailability is not a validation failure.

## Operations and diagnostics

Application I/O does not depend on the caller synchronization context. Session mutations are dispatched explicitly by the desktop host. Recoverable operations return structured results; unexpected programming errors trigger diagnostic logging and emergency recovery instead of being silently consumed.

Diagnostics are structured JSON Lines with bounded retention and path redaction. Cache and recovery data have size, age, and version policies.

## Verification

xUnit tests cover dependency boundaries, persistence, recovery, malformed and fuzzed packages, asset ownership, editor mapping, conversion safety, PDF generation, and plug-in isolation. Frontend tests cover bounded transfer assembly and backpressure. CI runs both suites on Windows and Linux, records .NET coverage, and rejects measured time or allocation regressions above 20% of the recorded baseline.

Repository cleanup is enforced as part of the architecture suite: production builds treat warnings as errors, project references must resolve, removed compatibility infrastructure must stay absent, and plug-in-owned icons must remain inside their plug-in packages. Native plug-in packaging is verified from the same scripts used by local development and CI.

Only the canonical v11 archive layout is accepted. A document is one atomically replaced ZIP containing `manifest.json`, `project_data.db`, and content-addressed assets under `assets/sha256/`. SQLite is the authoritative working-copy store; the published ZIP is rebuilt linearly for now, with no append-only physical delta yet. v10 packages are rejected explicitly by the application and converted by the one-off external migration tool.
