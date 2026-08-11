# Architecture

MERD separates document rules from desktop and web technologies. Dependencies point toward Domain and Application; platform projects implement their abstractions.

- `MERD.Domain` defines the document model, content types, assets, and validation rules.
- `MERD.Application` coordinates sessions, document operations, recovery, and conversion contracts.
- `MERD.Presentation` contains workspace state and commands without Avalonia controls.
- `MERD.Infrastructure` implements `.merd` storage, recovery files, clocks, paths, and diagnostics.
- `MERD.Plugin.Contracts` defines the current plug-in API.
- `MERD.Extensibility` verifies, loads, migrates, and projects plug-in content.
- `MERD.Avalonia` composes the desktop host and owns platform interaction.
- `MERD.Editor.Contracts` defines the versioned editor protocol.
- `MERD.Editor.Tiptap` implements page editing and the packaged Lectern viewer.
- `MERD.Plugins` contains the native plug-ins.

## Persistence

Format version 9 stores persistence DTOs, a manifest, and content-addressed immutable assets in a self-contained ZIP package. Saves use an isolated document snapshot and share unchanged immutable asset buffers in memory. Package replacement, backups, and export sidecars use temporary paths followed by atomic rename where the platform supports it.

Every load is bounded by package, entry, document, asset, and expanded-size limits. Paths, checksums, manifest inventory, migrations, plug-in requirements, and domain rules are validated before a project reaches the session. Plug-in migrations are ordered and followed by another validation pass.

## Editor boundary

The Avalonia bridge accepts only the packaged editor origin and blocks other navigation. Messages use a versioned envelope, validated command identifiers, bounded queues, transfer limits, timeouts, and explicit recovery behavior. Large assets are transferred in chunks and retained in the web runtime as revocable blob URLs rather than base64 strings.

Transport coordination, message routing, transfer/replay, structural mapping, plug-in-content mapping, style mapping, export flow, and plug-in UI composition are separated into dedicated components. Unsupported or malformed editor content is rejected before the domain page is changed.

## Plug-ins

Plug-ins register declared capabilities through the contract assembly. External packages are disabled until their fingerprint is trusted; packages are copied, verified, and loaded from a fingerprint-addressed cache. Plug-ins run in process and are fully trusted code. This is a documented security boundary, not a sandbox.

## Operations and diagnostics

Application I/O does not depend on the caller synchronization context. Session mutations are dispatched explicitly by the desktop host. Recoverable operations return structured results; unexpected programming errors trigger diagnostic logging and emergency recovery instead of being silently consumed.

Diagnostics are structured JSON Lines with bounded retention and path redaction. Cache and recovery data have size, age, and version policies.

## Verification

xUnit tests cover dependency boundaries, migrations, persistence, recovery, malformed and fuzzed packages, asset ownership, editor mapping, conversion safety, PDF generation, and plug-in isolation. Frontend tests cover bounded transfer assembly and backpressure. CI runs both suites on Windows and Linux, records .NET coverage, and rejects measured time or allocation regressions above 20% of the recorded baseline.

`MERD.Migrator` is a temporary one-way conversion tool. It supports analysis without writes and verified conversion with a `.pre-v9.bak` backup; it is intended to be deleted together with format 1–8 readers after user archives have been converted and checked.
