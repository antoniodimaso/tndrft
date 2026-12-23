# Third-party notices

## Microsoft Fluent System Icons

Source revision `08de156447cfacf9aabc971cf59a407114b6ae98` of [Microsoft Fluent System Icons](https://github.com/microsoft/fluentui-system-icons/tree/08de156447cfacf9aabc971cf59a407114b6ae98).

License: MIT, copyright Microsoft Corporation. The complete text is distributed as `licenses/Fluent-Icons.txt`.
The SVGs were rasterized to transparent PNGs at the size used by each control. Some icons were recolored for their roles in the interface.

| Typendraft asset | Fluent source icon |
| --- | --- |
| `src/tndrft.Avalonia/Assets/Icons/align-center.png` | `text_align_center` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/align-left.png` | `text_align_left` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/align-right.png` | `text_align_right` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/bold.png` | `text_bold` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/bullets.png` | `text_bullet_list` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/eraser.png` | `eraser` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/folder.png` | `folder` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/highlight.png` | `highlight` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/italic.png` | `text_italic` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/numbering.png` | `text_number_list_ltr` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/page.png` | `document` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/polaroid.png` | `image` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/strike.png` | `text_strikethrough` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/text-color.png` | `text_color` 24 Regular |
| `src/tndrft.Avalonia/Assets/Icons/underline.png` | `text_underline` 24 Regular |
| `src/tndrft.Avalonia/Assets/Workspace/close.png` | `dismiss` 24 Regular |
| `src/tndrft.Avalonia/Assets/Workspace/collapse.png` | `chevron_up` 24 Regular |
| `src/tndrft.Avalonia/Assets/Workspace/expand.png` | `chevron_down` 24 Regular |
| `src/tndrft.Avalonia/Assets/Workspace/menu.png` | `more_horizontal` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Math/Assets/math-formula.png` | `math_formula` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Math/Assets/math-function.png` | `math_symbols` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Media/Assets/canvas.png` | `draw_shape` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Media/Assets/insert-image.png` | `image_add` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Navigation/Assets/folder.png` | `folder` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Navigation/Assets/page.png` | `document` 24 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Code/Assets/code-block.png` | `braces_variable` 48 Regular |
| `src/tndrft.Plugins/tndrft.Plugin.Dictionary/Assets/dictionary.png` | `book_open` 48 Regular |

## Editor and Lectern web assets

- `editor/THIRD-PARTY-NOTICES.txt` contains the license texts for npm packages included in the editor bundle, including Tiptap, ProseMirror and KaTeX.
- `editor/KaTeX-Fonts-OFL.txt` contains the SIL Open Font License 1.1 and the copyright and reserved names from the [KaTeX fonts](https://github.com/KaTeX/KaTeX/issues/339).
- Lectern retains the [PDF.js](https://github.com/mozilla/pdf.js/tree/v6.2.108) Apache 2.0 license and the notices distributed with its CMaps, ICC profiles, standard fonts and native WebAssembly resources. The bundle includes a generated npm notice and separate texts for [core-js](https://github.com/zloirock/core-js/blob/v3.49.0/LICENSE), [QuickJS](https://github.com/bellard/quickjs/blob/master/LICENSE) and [the PDF.js QuickJS wrapper](https://github.com/mozilla/pdf.js.quickjs/blob/6c9562b0fbe2aa344e66a11a39a9f1898ea1f32d/LICENSE).

## Desktop and native plug-in dependencies

`licenses/nuget/` contains the texts for the NuGet libraries and self-contained .NET runtime identified in the published dependency manifests. It includes the QuestPDF license and its native dependency notices, the Inter font notice from [Inter 3.19](https://github.com/rsms/inter/blob/v3.19/LICENSE.txt), and the Lato notice shipped with QuestPDF. The app license is at the package root.

When a distributed NuGet package supplies a license or notice, publication copies it from that exact installed package. The versioned entries in `licenses/nuget-notices.json` identify packages whose texts or supplemental font or native-code notices are maintained in the repository. Update those entries and check the upstream license when changing those dependency versions. QuestPDF retains its own [licensing terms](https://www.questpdf.com/license/).
