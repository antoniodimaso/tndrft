# Architecture

Typendraft separates document rules from desktop and web technologies. The compiled project graph is acyclic and verified against an explicit allowlist.

- `tndrft.Kernel` contains dependency-free shared value types.
- `tndrft.Domain` defines the document model, content types, assets, and validation rules.
- `tndrft.Application` coordinates sessions, document operations, recovery, and conversion contracts.
- `tndrft.Presentation` contains workspace state and commands without Avalonia controls.
- `tndrft.Infrastructure` implements `.tndrft` storage, recovery files, clocks, paths, and diagnostics.
- `tndrft.Plugin.SDK` defines the host-independent plug-in API (SDK 7.0, assembly contract 7.0).
- `tndrft.Extensibility.Contracts` exposes stable host contracts (`IPluginCatalog`, `IWorkspaceNavigator`,
  `IEditorHost`, `IEditorPluginChannel`, and `IFileDropRouter`) without depending on the plug-in loader.
- `tndrft.Extensibility` verifies, loads, and projects plug-in content through host-owned capabilities.
- `tndrft.Avalonia` composes the desktop host and owns platform interaction.
- `tndrft.Editor.Contracts` defines the versioned editor protocol.
- `tndrft.Editor.Tiptap` implements page editing and the packaged Lectern viewer.
- `tndrft.Plugins` contains the native plug-ins.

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
Panel moves use the current hosting policy to authorize destinations. The layout manager records accepted
placements and plans edge-band moves from the original workspace snapshot. The Dock.Avalonia adapter handles
pointer targets, previews, the visual tree, and reparenting. Layout persistence waits for the gesture to resolve.
Hiding a panel records its stable group, tab position and split dimensions in the workspace layout. The
restore planner reserves positions for hidden tabs and chooses either the surviving group or a split with
the saved proportion. The Dock adapter executes that plan with the registered panel's existing view and
leaves the live proportion of an existing group intact. Restore slots in schema 10 can identify the adjacent
split node. Existing slots continue to resolve their saved neighboring panel.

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

The Typendraft document format (version 13) is a single-file append-only container. Metadata, one compressed chunk per page, and content-addressed asset records are referenced by a checksummed commit footer. Unchanged page and asset hashes are reused, so a normal edit does not rewrite the whole live document.

SQLite remains the authoritative durable working copy. Package publication is
background work over an immutable revision; a complete working-copy commit is
not rolled back when publication fails. Append recovery uses the last valid
footer and ignores an incomplete tail. Automatic and manual compaction create a
new validated package in a temporary file and replace it atomically.

Every load is bounded by package, entry, document, asset, and expanded-size limits. Paths, checksums, manifest inventory, migrations, plug-in requirements, and domain rules are validated before a project reaches the session. Plug-in migrations are ordered and followed by another validation pass.

## Editor boundary

Desktop menus and formatting controls send typed actions and arguments through the presentation gateway.
The Avalonia editor bridge translates them into Tiptap command identifiers and JSON payloads. Plug-in
commands enter through the existing string-based extension contract and use the same validated transport.

The Avalonia bridge accepts only the packaged editor origin and blocks other navigation. Messages use a versioned envelope, validated command identifiers, bounded queues, transfer limits, timeouts, and explicit recovery behavior. Large assets are transferred in chunks and retained in the web runtime as revocable blob URLs rather than base64 strings.

Transport coordination, message routing, transfer/replay, structural mapping, plug-in-content mapping, style mapping, export flow, and plug-in UI composition are separated into dedicated components. Unsupported or malformed editor content is rejected before the domain page is changed.

Navigation uses an explicit editor synchronization state. A clean WebView is not
asked for a full snapshot when the user only changes page selection; unknown state
remains conservative and pending state is flushed before navigation. Page payloads
are retained in a bounded eight-entry LRU keyed by immutable page identity and
mapping version. The interactive editor and print renderer use the same page
transfer writer. A page may retain asset URLs from the previous page when their
content hashes match. The browser releases URLs the incoming page does not use.

On Windows, PDF export loads each notes page in a dedicated, read-only WebView
using the editor bundle, plug-in node views, and active theme. The browser reports
readiness after fonts and images are ready and rejects known rendering failures.
The host assembles the printed pages in document order without re-rendering them.
See the [print contract](PLUGIN_DEVELOPMENT.md) for plug-in author guidance.

## Product identity and plug-ins

`ProductIdentity` supplies the Typendraft display labels and the `tndrft` storage namespace from the desktop
composition root. `tndrft` and `tndrft.*` are the technical assembly and namespace identities. Assembly
identities, persisted plug-in IDs, protocol identifiers, and file extensions are compatibility boundaries.

Plug-ins register declared capabilities through SDK 7.0. The host validates the manifest and SDK major
version before loading; SDK 6 and earlier packages are rejected with a typed incompatibility diagnostic and no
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

SDK 7.0 uses the same immutable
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
The desktop registers format factories before loading plug-ins and invokes each factory once after the registry
is sealed. Built-in factories supply their format's projection contributions when constructing the converter.
Export preparation binds the selected exporter, the document revision, and its loss warnings. The desktop
asks the user to confirm those warnings, then publishes the prepared revision even if the session changed
while the prompt was open. Export overloads without a confirmation step report any warnings as an operation failure.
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
edits against a separate resolved palette. Native plug-in panels and the editor share that palette during
preview. Cancel restores the committed palette. Apply validates the resource bindings on the UI dispatcher,
persists the profile and active selection, then publishes the palette and its change notification on the UI dispatcher.

Document change sets expose dependency helpers for host components and plug-ins.
The host caches the plug-in document projection by immutable document snapshot. Each SDK reply pairs that
projection with the current page selection from the session, so navigation can reuse the projected content.
Workspace commits use a page-only SQLite update when the change set proves that
structure, plug-in state, and assets are unaffected; broader changes retain the
complete transactional replacement path. The publisher coalesces pending
revisions and does not republish an already published revision for the same path.

Diagnostics are structured JSON Lines with bounded retention and path redaction. Cache and recovery data have size, age, and version policies.

## Verification

xUnit tests cover dependency boundaries, persistence, recovery, malformed and fuzzed packages, asset ownership, editor mapping, conversion safety, and plug-in isolation. Frontend tests cover bounded transfer assembly and backpressure. The Windows WebView smoke test verifies PDF generation and preservation of existing output on render failure. CI runs the xUnit and frontend suites on Windows and Linux and records .NET coverage. The Linux performance check rejects increases above 15% for time and 10% for allocations against the recorded baseline. The medium-document save benchmark uses the current append-only format and its allocation baseline reflects the measured Linux run at commit `689cc93`.

The .NET coverage gate in `tests/verify-coverage.ps1` enforces a minimum for each assembly. Where an earlier target exceeded coverage on the Windows and Linux runners, the minimum uses the lower measured rate at commit `67f9369`, rounded down to a whole percentage point. Raise these minimums with additional coverage. The targets are 75% branch coverage for Application and Infrastructure, 85% line and 75% branch coverage for Extensibility, and 60% branch coverage for ImportExport.

Repository cleanup is enforced as part of the architecture suite: production builds treat warnings as errors, project references must resolve, removed compatibility infrastructure must stay absent, and plug-in-owned icons must remain inside their plug-in packages. Native plug-in packaging is verified from the same scripts used by local development and CI.

Typendraft reads and writes version 13 documents with the `.tndrft` extension. Older packages require
the release that created them. The public plug-in API keeps the container format private. Plug-in
manifest version 2 uses `minimumHostVersion` and requires SDK major 7. Plug-ins built for earlier
assembly identities must be rebuilt against the current SDK. The desktop and its bundled editor use
protocol version 8 with the current bridge globals and plug-in registration contract.
