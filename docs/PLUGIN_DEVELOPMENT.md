# Plug-in development

MERD accepts packages that target plug-in SDK 5.1 and declare the capabilities they use in `plugin.json`.
Older SDK packages are rejected explicitly; there is no compatibility shim.

## Toolbar groups

A package that declares the `toolbar` capability may register exactly one immutable
`PluginToolbarGroupContribution`. Its ID and every button ID must be owned by the plug-in namespace. The
group has a display title and between one and sixteen `PluginToolbarButtonContribution` values. Each button
references a command registered by the same plug-in and supplies a tooltip plus an icon path, visible text,
or both.

```csharp
registry.AddCommand(new PluginCommandContribution(
    "sample.notes.insert",
    "Insert note",
    (context, cancellationToken) => InsertNoteAsync(context, cancellationToken)));

registry.AddToolbarGroup(new PluginToolbarGroupContribution(
    "sample.notes.toolbar",
    "Notes",
    [new PluginToolbarButtonContribution(
        "sample.notes.toolbar.insert",
        "sample.notes.insert",
        "Insert a note",
        Icon: "assets/insert.png",
        Text: "Insert")
    {
        Layout = PluginToolbarButtonLayout.Large
    }]));
```

`Layout` is an optional non-positional property, so a binary built against SDK 5.0 continues to load and uses
`Compact`. The current choices are:

- `Compact`: one standard cell;
- `Large`: both horizontal lanes, with a 32-DIP icon and visible text below;
- `Wide`: one intrinsically sized horizontal lane, with visible text.

Large and Wide commands require non-empty visible text. If a Large command has an icon, it must be a
package-owned transparent PNG, at least 32×32 pixels and no larger than 1 MiB. Plug-ins cannot provide pixel
dimensions: the host owns the two-lane/two-column packer, clamps Wide presentation to its semantic range, and
keeps declaration order unchanged.

Registration is atomic: invalid identifiers, duplicate buttons, unknown layouts, missing Large/Wide text,
missing or foreign commands, missing assets, assets outside the package, invalid or undersized Large PNGs,
empty assets, icon files larger than 1 MiB, more than one group, or more than sixteen buttons reject the complete
plug-in registration. The host creates the Avalonia buttons and isolates command failures; plug-ins cannot
supply Toolbar controls.

The host appends a new group after existing groups and owns rendering, paging, footer drag reordering, the
two-item previous/next options menu, orientation, and persistence. A plug-in must not assume a numerical
position or inspect the Toolbar. Disabled packages keep their saved position; uninstalling removes it, and a
later reinstall appends the group as new. Layout is definition data and is not persisted with the group order.

## Manifest

Set `sdkMajorVersion` to `5` and list every capability actually registered. A toolbar-only declaration is:

```json
{
  "sdkMajorVersion": 5,
  "capabilities": ["commands", "toolbar"]
}
```

Package-owned icons remain inside the package and are resolved through the SDK asset boundary. External
packages execute in process with the current user's permissions and require explicit trust.
