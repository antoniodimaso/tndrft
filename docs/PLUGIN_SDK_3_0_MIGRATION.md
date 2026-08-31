# Plug-in SDK 3.0 migration

SDK 3.0 is the only supported plug-in contract. The migration is intentionally atomic: packages compiled
against SDK 2.x are rejected during manifest validation with an explicit incompatible-SDK diagnostic. No
type-forwarders, aliases, or runtime shims are provided.

## Source changes

Update package references and manifest metadata to major version `3`. Rename host contracts as follows:

| SDK 2.x | SDK 3.0 |
| --- | --- |
| `IMerdPluginCatalog` | `IPluginCatalog` |
| `IMerdWorkspaceNavigator` | `IWorkspaceNavigator` |
| `IMerdEditorHost` | `IEditorHost` |
| `IMerdEditorPluginChannel` | `IEditorPluginChannel` |
| `IMerdFileDropRouter` | `IFileDropRouter` |
| `MerdPluginMetadata` / `MerdPluginStatus` / `MerdPluginSettings` | `PluginMetadata` / `PluginStatus` / `PluginSettings` |

The document SDK remains UI-framework independent. UI implementations reference the dedicated UI contract
and toolkit packages only. A plug-in owns its views, state, protocol, and assets and must package and load
without a host-project reference.

## Appearance contributions

Use `IPluginContributionRegistry.AddAppearance` to expose configurable colors for an editor extension or
to override the standard palette supplied automatically to a native panel. A contribution identifies a
local panel/editor target and declares semantic `PluginThemeColorSlot` values. Defaults may reference a
`PluginThemeRole` or provide an explicit hex color. Legacy setting names belong in the slot's `LegacyKeys`;
the host migration engine remains generic.

Native custom renderers can implement `IPluginThemeParticipant` from `MERD.Plugin.UI.Contracts`. Ordinary
Avalonia controls consume the scoped semantic resources automatically. Plug-ins cannot theme the host's
panel header, tab, close/menu buttons, docking indicators, or workspace dividers.

## Runtime and persisted compatibility

Plug-in IDs, type IDs, message IDs, payload shapes, protocol versions, and asset identifiers are stable
external contracts. Keep their serialized strings unchanged and use the typed `PluginId`, `PluginTypeId`,
and `PluginMessageId` values internally. `.merd` v11 and v12 files are unchanged by this migration.

If a plug-in cannot validate persisted state or content, return the typed validation result. The host records
the explicit `PluginRecoveryRepresentation` quarantine/export contract and isolates the failure; it does not
invent a success value or select a plug-in-specific fallback.

## Verification checklist

1. Build the plug-in against SDK 3.0 with warnings as errors.
2. Validate the manifest and package independently of the host project.
3. Exercise the plug-in's editor bundle and protocol tests.
4. Load a document containing the existing persisted IDs and confirm semantic equivalence.
5. Confirm an SDK 2.x package is rejected with the expected diagnostic.
