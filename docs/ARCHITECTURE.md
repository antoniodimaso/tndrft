# Architecture

MERD separates document rules from desktop and web technologies. The compiled project graph is acyclic and verified against an explicit allowlist.

- `MERD.Kernel` contains dependency-free shared value types.
- `MERD.Domain` defines the document model, content types, assets, and validation rules.
- `MERD.Application` coordinates sessions, document operations, recovery, and conversion contracts.
- `MERD.Presentation` contains workspace state and commands without Avalonia controls.
- `MERD.Infrastructure` implements `.merd` storage, recovery files, clocks, paths, and diagnostics.
- `MERD.Plugin.SDK` defines the host-independent plug-in API (SDK 5.1, assembly contract 5.0).
- `MERD.Extensibility.Contracts` exposes stable host contracts (`IPluginCatalog`, `IWorkspaceNavigator`,
  `IEditorHost`, `IEditorPluginChannel`, and `IFileDropRouter`) without depending on the plug-in loader.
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

Definitions, contextual policies, mutable state, and technology adapters are separate throughout the
system. The composition root assigns policy; a host applies the intersection of that policy and its own
constraints. Persisted DTOs restore state only and cannot override current registrations or policy.
Desktop panels follow this model through `PanelDefinition`, `PanelInstance`, `PanelHostingPolicy`, and
`PanelLayoutState`. `DockWorkspaceHost` is the sole Dock.Avalonia adapter, while fixed-window hosting uses
the same panel contracts and shared chrome without participating in workspace layout persistence.

The Toolbar is a required workspace edge-band panel, not a Ribbon or a second shell. It can occupy Top,
Bottom, Left, or Right and cannot join ordinary tab groups. Its immutable group definitions, ownership,
persisted global order, pagination state, Avalonia rendering, and docking policy remain separate. Pages are
computed linearly from measured whole-group extents; no scrollbar or control-level reordering is used.
Reordering moves existing group controls in place, preserving their bindings and current values.
`toolbar-layout.json` stores only schema version and group IDs, while workspace schema 10 stores edge and size.
Each `ToolbarCommandGroup` is a toolbar-local mini-group rather than a workspace panel: an independently
colored, spaced box with a permanent semantic border contains a host-owned two-lane command layout, an
internal `PanelDivider`, and a compact footer with its own color. The group surface, border, and footer are
separate host theme slots in Customize Colors; toolbar command buttons have no outline at rest, hover, or
selection, while editable ComboBoxes retain their input outline. The
core Text group owns font family, font size, emphasis, highlight, and text-color commands in a compact two-row
arrangement; the separate Colors group is not part of the current core composition.
footer title starts a toolbar-local drag after a movement threshold: a non-interactive snapshot follows the
pointer while existing group boxes show a temporary insertion preview. Leaving the Toolbar and releasing, losing
pointer capture, or pressing Esc restores the original order without persistence; a valid drop uses the same
transactional reorder operation as the options menu's previous/next actions. Top and Bottom pack commands into
two rows, while Left and Right rotate the
same stable declaration order into two columns. `Compact`, `Large`, and `Wide` are immutable definition data;
resize changes pagination, never the selected command footprint.

## Persistence

Format v11 stores persistence DTOs, a hash-and-length manifest, and content-addressed immutable assets in a self-contained ZIP package. MERD 0.10 reads that format and upgrades it automatically on the first save. Format v12 is a single-file append-only container: metadata, one compressed chunk per page, and content-addressed asset records are referenced by a checksummed commit footer. Unchanged page and asset hashes are reused, so a normal edit does not rewrite the whole live document.

SQLite remains the authoritative durable working copy. Package publication is
background work over an immutable revision; a complete working-copy commit is
not rolled back when publication fails. Append recovery uses the last valid
footer and ignores an incomplete tail. Automatic and manual compaction create a
new validated package in a temporary file and replace it atomically.

Every load is bounded by package, entry, document, asset, and expanded-size limits. Paths, checksums, manifest inventory, migrations, plug-in requirements, and domain rules are validated before a project reaches the session. Plug-in migrations are ordered and followed by another validation pass.

## Editor boundary

The Avalonia bridge accepts only the packaged editor origin and blocks other navigation. Messages use a versioned envelope, validated command identifiers, bounded queues, transfer limits, timeouts, and explicit recovery behavior. Large assets are transferred in chunks and retained in the web runtime as revocable blob URLs rather than base64 strings.

Transport coordination, message routing, transfer/replay, structural mapping, plug-in-content mapping, style mapping, export flow, and plug-in UI composition are separated into dedicated components. Unsupported or malformed editor content is rejected before the domain page is changed.

Navigation uses an explicit editor synchronization state. A clean WebView is not
asked for a full snapshot when the user only changes page selection; unknown state
remains conservative and pending state is flushed before navigation. Page payloads
are retained in a bounded eight-entry LRU keyed by immutable page identity and
mapping version, while project assets already transferred to the current WebView
are reused by content hash. Both caches are invalidated when their dependencies
change or the WebView is recreated.

## Product identity and plug-ins

`ProductIdentity` is the immutable product-name, URL, icon, and asset contract. It is configured once at
the desktop composition root; domain, application, persistence, and plug-ins consume semantic values and
never derive behavior from the `MERD` assembly or display name. `MERD.*` assembly and namespace names,
persisted plug-in IDs, protocol identifiers, and file extensions remain external compatibility boundaries.

Plug-ins register declared capabilities through SDK 5.1. The host validates the manifest and SDK major
version before loading; SDK 4 and earlier packages are rejected with a typed incompatibility diagnostic and no
compatibility shim. Each package owns its implementation, UI, protocol, state, and assets and can be
packaged independently of the host.

A plug-in with the `toolbar` capability may declare exactly one `PluginToolbarGroupContribution` containing
one to sixteen command buttons. The host validates the complete contribution atomically and realizes its
controls; plug-ins cannot inject arbitrary Avalonia controls into the Toolbar. Core and plug-in groups share
one persisted order. New groups are appended deterministically, disabled plug-in positions remain latent,
and absent packages are removed during reconciliation.
Buttons declare one of three semantic layouts without numeric dimensions: `Compact` occupies one lane,
`Large` spans the full command depth, and `Wide` occupies one intrinsically sized lane. Large and Wide require
visible text. A package-owned Large icon must be a transparent PNG of at least 32×32 pixels and at most 1 MiB.
The layout remains authoritative registration data and is never copied into `toolbar-layout.json`.

Appearance is also a declared plug-in capability. Native panels receive a host-provided, panel-local
semantic palette; editor extensions opt in with `PluginAppearanceContribution`. The host stores colors by
plug-in, surface, and slot, but never interprets a concrete plug-in ID or label. Panel borders, chrome,
docking, and focus behavior remain host-owned. Plug-ins place explicit `PanelDivider` controls between
their own functional regions and can theme those dividers only within their panel-local scope. Missing
packages retain their saved color overrides without exposing an inactive customization tab.

The host exposes generic capabilities only. A failed plug-in is isolated at its boundary and represented by
the explicit `PluginRecoveryRepresentation` quarantine/export contract; no plug-in-specific fallback path
is selected by the host. SDK validators receive typed values and must be pure, deterministic, bounded, and
UI-independent. External packages are copied, verified, and loaded from a fingerprint-addressed cache.
The composition root declares the public contract and supported UI-framework assembly roots shared with
plug-ins. The loader derives their exact dependency closure and never selects assembly identity from the
product name or a namespace prefix. Native panel controls can bind host semantic resources before attachment;
the public UI contract resolves those values from the application resource owner and keeps the binding dynamic.

SDK 5.1 uses the same immutable
`PluginValidationResult` contract for document state, block, inline, and host-adapted content;
validators receive typed SDK values and must be pure, deterministic, bounded, and UI-independent.
External packages are disabled until their fingerprint is trusted; packages are copied, verified,
and loaded from a fingerprint-addressed cache. Plug-ins run in process and are fully trusted code.
This is a documented security boundary, not a sandbox.

When a registered plug-in rejects persisted state or content, the host removes it from the active
document projection and records the complete typed payload, asset bindings, recovery representation,
extension data, scope, and content identity once in document quarantine. Content owned by an unavailable
plug-in remains opaque and active because unavailability is not a validation failure.

## Operations and diagnostics

Application I/O does not depend on the caller synchronization context. Session mutations are dispatched explicitly by the desktop host. Recoverable operations return structured results; unexpected programming errors trigger diagnostic logging and emergency recovery instead of being silently consumed.

Application selects importers and exporters and delegates publication through `IDocumentExportPublisher`.
Infrastructure owns the atomic export transaction, including staging, validation, backup, rollback, and cleanup.
The desktop composition supplies a stable storage namespace independently from the display name; `AppPaths`
is the sole source of settings, workspace, diagnostics, cache, plug-in, and recovery locations.

Desktop color settings use schema version 4. `ui-settings.json` stores the active theme ID and non-color
appearance settings; each personal color theme is a separate, bounded JSON file in `Themes` with a complete
Core palette, optional plug-in colors, and an ID naming the reset base. Classic and Blue use the same schema
as read-only embedded assets. Blue maps Windows XP Luna-inspired colors to the same semantic roles.
The desktop uses Avalonia Compact density and shared semantic sizing tokens across host and public plug-in UI;
fixed-window panel shells retain the common panel chrome inside an outlined frame with a separated action footer.
The default UI font is Segoe UI, while saved user font choices and document typography remain independent.
The explicit one-time upgrade maps the old Modern selection to Classic and moves the old Customized palette,
including colors for unavailable plug-ins, into a personal `Custom` profile. Missing or damaged active themes
require an explicit recovery choice; their files are not overwritten. The modal color editor previews completed
edits in memory and restores the active theme on Close; Apply persists the profile. See [color themes](THEMES.md)
for the file contract and operations.

Document change sets expose dependency helpers for host components and plug-ins.
Workspace commits use a page-only SQLite update when the change set proves that
structure, plug-in state, and assets are unaffected; broader changes retain the
complete transactional replacement path. The publisher coalesces pending
revisions and does not republish an already published revision for the same path.

Diagnostics are structured JSON Lines with bounded retention and path redaction. Cache and recovery data have size, age, and version policies.

## Verification

xUnit tests cover dependency boundaries, persistence, recovery, malformed and fuzzed packages, asset ownership, editor mapping, conversion safety, PDF generation, and plug-in isolation. Frontend tests cover bounded transfer assembly and backpressure. CI runs both suites on Windows and Linux, records .NET coverage, and rejects measured time or allocation regressions above 20% of the recorded baseline.

Repository cleanup is enforced as part of the architecture suite: production builds treat warnings as errors, project references must resolve, removed compatibility infrastructure must stay absent, and plug-in-owned icons must remain inside their plug-in packages. Native plug-in packaging is verified from the same scripts used by local development and CI.

MERD 0.10 accepts canonical v11 ZIP packages for reading and v12 containers
for reading and writing. v10 packages are rejected explicitly and require the
external migration tool used by the previous release. The public plugin API
does not expose either container. SDK 5.1 is the current contract; its unchanged 5.0 assembly identity and
non-positional layout property preserve binary compatibility with SDK 5.0 plug-ins.
