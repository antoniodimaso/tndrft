# Plug-in SDK 4.0 migration

SDK 4.0 is the only supported plug-in contract. Packages targeting SDK 3 or earlier are rejected during
manifest validation with an explicit incompatible-SDK diagnostic. There are no aliases, type forwarders,
or runtime shims. Persisted plug-in IDs, payloads, protocols, assets, and `.merd` formats are unchanged.

## Appearance contract

The ambiguous `PluginThemeRole.Border` and `PluginThemeSlots.Border` members were removed. Replace each
use according to its actual responsibility:

| SDK 3 | SDK 4 |
| --- | --- |
| `Border` used around a control or content item | `ControlOutline` |
| `Border` used between functional regions of one panel | `Divider` |

Native Avalonia panels insert `PanelDivider` from `MERD.Plugin.UI.Contracts` explicitly. The control draws
one logical pixel and supports horizontal or vertical, full or inset placement. Plug-ins can customize their
panel-local divider and control-outline colors; borders between adjacent workspace panels remain exclusively
host-owned and cannot be overridden by a plug-in.

`MERD.Plugin.UI.Contracts` 1.1 adds typed semantic resources for native panels. Use
`PluginSemanticResources` with `SemanticTheme.BindRequired` for replaceable typography, spacing, padding,
dimensions, and corner radii. Missing resources and resources of the wrong type fail immediately with
`UiThemeContractException`. `PanelSearchHeader`, `PanelEmptyState`, and `PanelLinkButton` provide the shared
search, empty-state, and link-button primitives used by native panels.

Legacy appearance aliases were removed. Upgrading UI settings from schema 1 or 2 resets the complete
appearance to Modern and writes schema 3 atomically. Documents and workspace layouts are not affected.

## Verification checklist

1. Reference SDK 4.0 and set `sdkMajorVersion` to `4` in the manifest.
2. Replace the removed Border theme role and slot with the semantic SDK 4 members.
3. Use `PanelDivider` only between functional regions inside a panel.
4. Build and package the plug-in independently of the host.
5. Confirm an SDK 3 package is rejected with the incompatible-SDK diagnostic.
