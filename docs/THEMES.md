# Color themes

The View → Interface → Choose theme window lists Classic, Blue, and personal themes. Selecting a row does not
change the application; Apply does. Classic and Blue are built in and read-only. They can be duplicated or
exported. New Custom, Edit, Duplicate, Delete, Import, and Export operate on local files only.

Each theme file contains one JSON object with `schemaVersion: 1`, a stable `id`, a display `name`, a
`baseThemeId` used by Reset, `coreColors` containing every semantic Core color, and `pluginColors` mapping
plug-in IDs to surface IDs and color slot IDs. Colors are opaque `#RRGGBB` values. No font, shape, or size
setting is stored in a theme file. Classic and Blue are embedded assets using precisely this format. Personal
files live in the profile's `Themes` directory under `<id>.json`; the active ID and non-color settings live in
`ui-settings.json` schema 4.

The desktop chrome uses Avalonia's Compact density with shared semantic metrics for menus, dialog controls,
lists, panel chrome, and plug-in UI. Segoe UI is the default interface font; an explicitly saved font setting
remains in effect. Theme files still change colors only. Classic uses neutral desktop surfaces and subtle
outlines; Blue retains its Windows XP-inspired palette.

The Core color editor groups roles under Toolbar, Editor, General UI, Panels, and Interactions. Plug-in
sections are generated from their public appearance declarations. The picker and HEX field edit an in-memory
draft. Completed picker interactions and valid HEX edits preview colors in the application without writing files;
Close, including the window close button, restores the active theme. Reset this color affects only the selected
role, while Reset [owner] colors affects all roles of the selected Core or plug-in owner. Apply validates and
writes the theme, then activates it. A reset base may be any existing theme other than the theme being edited. Changing it before
color edits loads its colors; changing it afterward retains the draft and changes only future Reset results.

Import validates the entire file before publication. A colliding ID is replaced with a new ID in the imported
copy. When its reset base is unavailable, the imported colors are retained and Classic becomes the base; the
chooser reports the change. Colors for unavailable plug-ins remain in the file and become effective when those
plug-ins register their appearance surfaces. Export writes one theme as JSON.

Deleting a theme reassigns its dependents to Classic without changing their colors. Deleting the active theme
requires confirmation and activates Classic. An unavailable or damaged active theme prompts at startup to
select Classic or cancel; the problematic theme file remains untouched.
