# Desktop Host Directives

These instructions inherit the repository-root `AGENTS.md`. They add desktop-host constraints and must never weaken or contradict the root directives.

## Workspace boundaries

- Keep Dock.Avalonia and every Dock model type inside the desktop host. Public contracts, presentation projects, and plug-ins must not reference them.
- Drive panel behavior exclusively from generic capabilities and presentation state. Never branch on a concrete panel ID, plug-in ID, provider type, or panel content type.
- Keep the workspace a panel tree without a privileged main surface. Required panels cannot disappear; optional panels must survive repeated hide, show, move, and tab operations without losing their view or canonical placement.
- Prevent native floating windows, pinning, and accidental undocking. A panel view must have exactly one visual parent, and every reparenting operation must complete transactionally or restore the previous valid layout.
- Keep the Toolbar as a required workspace edge band that can occupy the full Top, Bottom, Left, or Right edge. Other panels must not split it, cross it, or join it as a tab.
- Use one host-owned panel chrome. Titles, tabs, actions, drag feedback, and close or hide behavior vary through capabilities and bound state, not parallel templates or special cases.
- Model every panel through a host-neutral definition and instance, an immutable hosting policy, and separate layout state. Dockability, fixed placement, movement, closing, and persistence are contextual policy, never intrinsic properties of panel content.
- Workspace and fixed-slot hosts may implement different interaction adapters, but they must consume the same panel contracts and render the same `PanelHeader` and `PanelTabChrome` control themes. Host-specific selectors and containers may coordinate selection or drag only; they must not define a second visual language.
- Derive effective panel capabilities by intersecting the registered hosting policy with explicit host constraints. A persisted layout may restore state only and must never replace the current definition, policy, content, or lifetime.

## Avalonia UI construction

- Prefer AXAML, bindings, commands, small presentation models, and explicit template parts. Restrict code-behind to framework lifecycle, native WebView integration, drag-and-drop, and other unavoidable platform interaction.
- Use semantic resources, `DynamicResource`, styles, and control themes for all replaceable appearance. Do not hardcode theme-dependent colors, typography, spacing, sizing, borders, radii, icons, or interaction states.
- Do not discover controls by scanning the incidental visual tree in order to wire commands or infer behavior. Bind behavior at construction or expose a deliberate template or control contract.
- Put reusable host-and-plug-in Avalonia primitives in the dedicated public UI toolkit, not in document contracts or concrete plug-ins.

## Panel-first view composition

- Treat a panel as the primary building block for functional UI. When a new view, screen, settings surface, management surface, or other interactive feature is designed, start by modeling it as a panel and use another composition only when a panel cannot express the required lifetime or interaction boundary.
- Use the shared host-owned panel chrome for dockable workspace content. Use the fixed panel host for content that belongs in a window or a fixed tab slot; fixed panels remain non-movable, non-floating, and excluded from layout persistence.
- A window is a shell, not a second panel system. Its functional content must be hosted by one or more panel instances, and a tabbed workflow must switch panel content through the same panel primitives rather than introducing a bespoke tab/header template.
- Keep panel state, commands, lifecycle, and content ownership explicit. Every panel has exactly one visual parent, and switching or reparenting must preserve the active state transactionally.
- Pure visual primitives, overlays, transient notifications, and template parts may remain controls when they do not own an interactive feature. Any other exception to the panel-first rule must be documented at the owning boundary with the reason a panel is not suitable.

## Responsiveness and verification

- Do not perform synchronous file I/O, full-layout serialization, unbounded traversal, or expensive conversion on the UI thread.
- Debounce or coalesce high-frequency layout, resize, search, and state events; persist only the latest valid state and provide an explicit final flush where durability requires it.
- Keep decoded visual resources shared or cached with explicit ownership and disposal. Preserve selection, focus, expansion, and active-panel state when updating collections or rebuilding layout.
- Run `tndrft.WebViewSmoke` for changes to docking, panel lifecycle, WebView ownership, reparenting, editor hosting, or end-to-end desktop interaction. An environment-blocked gesture is not a passing result.
