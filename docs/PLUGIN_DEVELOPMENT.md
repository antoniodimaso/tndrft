# Plug-in development

MERD accepts packages that target plug-in SDK 5 and declare the capabilities they use in `plugin.json`.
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
        Text: "Insert")]));
```

Registration is atomic: invalid identifiers, duplicate buttons, missing or foreign commands, missing assets,
assets outside the package, empty assets, icon files larger than 1 MiB, more than one group, or more than
sixteen buttons reject the complete plug-in registration. The host creates the Avalonia buttons and isolates
command failures; plug-ins cannot supply Toolbar controls.

The host appends a new group after existing groups and owns rendering, paging, drag reordering, accessible
move actions, orientation, and persistence. A plug-in must not assume a numerical position or inspect the
Toolbar. Disabled packages keep their saved position; uninstalling removes it, and a later reinstall appends
the group as new.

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
