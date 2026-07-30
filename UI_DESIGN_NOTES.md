# MERD UI design notes

Version 0.2.7 applies a restrained Fluent-inspired quality-of-life pass without changing the document model or editor protocol.

## Principles applied

- **Spacing establishes relationships.** Controls that act on the same concern are grouped together, while 4/8/12/16-DIP spacing separates unrelated concerns.
- **Hierarchy must be scannable without redundant labels.** Toolbar groups are separated spatially and by dividers, while repeated headings that merely restate the visible content are omitted.
- **Use semantic tokens instead of scattered values.** Window surfaces, borders, text, accent and workspace colors are defined centrally in `App.axaml`.
- **Prefer purpose-built controls.** Text and highlight colors use icon-triggered `ColorView` flyouts instead of CSS hexadecimal prompts; removing a highlight is part of the same flyout.
- **Use familiar symbols.** Formatting, alignment and list commands use Fluent UI System Icons with tooltips and accessible names rather than abbreviations or long text labels.
- **Keep modal content explicit.** Custom dialogs set their own surface and foreground brushes so instructions cannot disappear because of theme inheritance.
- **Keep keyboard and focus behavior visible.** Standard Avalonia controls retain their platform focus treatment; embedded Tiptap object controls add visible `:focus-visible` outlines.
- **Make adjustable panes adjustable.** The document outline uses an accessible `GridSplitter` with keyboard increments and min/max widths.

## Reference guidance

- Microsoft Fluent 2 — Layout: https://fluent2.microsoft.design/layout
- Microsoft Fluent 2 — Accessibility: https://fluent2.microsoft.design/accessibility
- Microsoft Fluent 2 — Design tokens: https://fluent2.microsoft.design/design-tokens
- Avalonia — ColorPicker: https://docs.avaloniaui.net/controls/input/selectors/colorpicker
- Avalonia — GridSplitter: https://docs.avaloniaui.net/controls/layout/panels/gridsplitter

- Avalonia — PathIcon: https://docs.avaloniaui.net/controls/media/pathicon
- Microsoft Fluent UI System Icons: https://github.com/microsoft/fluentui-system-icons
