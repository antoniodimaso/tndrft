import type { Editor } from '@tiptap/core'
import type { Mark, ResolvedPos } from '@tiptap/pm/model'

export type EditorTextMetrics = { wordCount: number; characterCount: number }

export function collectTextMetrics(editor: Editor): EditorTextMetrics {
  const text = editor.getText({ blockSeparator: '\n' })
  const trimmed = text.trim()
  return {
    wordCount: trimmed ? trimmed.split(/\s+/u).length : 0,
    characterCount: text.length,
  }
}

export function collectEditorStatus(
  editor: Editor,
  pageId: string | null,
  zoomFactor: number,
  textMetrics: EditorTextMetrics,
): Record<string, unknown> {
  const samples = formattingSamples(editor)
  const first = samples[0]
  const mixedFormatting = new Set<keyof FormattingSample>()
  if (first) {
    for (let index = 1; index < samples.length; index += 1) {
      const sample = samples[index]
      if (!sample) continue
      for (const name of formattingKeys) {
        if (!Object.is(sample[name], first[name])) mixedFormatting.add(name)
      }
    }
  }
  const common = <K extends keyof FormattingSample>(name: K): FormattingSample[K] | null =>
    first && !mixedFormatting.has(name) ? first[name] : null
  return {
    pageId,
    wordCount: textMetrics.wordCount,
    characterCount: textMetrics.characterCount,
    canUndo: editor.can().undo(),
    canRedo: editor.can().redo(),
    bold: common('bold'),
    italic: common('italic'),
    underline: common('underline'),
    strike: common('strike'),
    paragraphRole: common('paragraphRole'),
    fontFamily: common('fontFamily'),
    fontSize: common('fontSize'),
    foreground: common('foreground'),
    highlight: common('highlight'),
    alignment: common('alignment'),
    bulletList: common('bulletList'),
    orderedList: common('orderedList'),
    mixedFormatting: [...mixedFormatting],
    zoomFactor,
  }
}

const formattingKeys: (keyof FormattingSample)[] = [
  'bold', 'italic', 'underline', 'strike', 'paragraphRole', 'fontFamily',
  'fontSize', 'foreground', 'highlight', 'alignment', 'bulletList', 'orderedList',
]

type FormattingSample = {
  bold: boolean
  italic: boolean
  underline: boolean
  strike: boolean
  paragraphRole: string
  fontFamily: string
  fontSize: number
  foreground: string
  highlight: string | null
  alignment: string
  bulletList: boolean
  orderedList: boolean
}

function formattingSamples(editor: Editor): FormattingSample[] {
  const { doc, selection, storedMarks } = editor.state
  const styleCache = new WeakMap<Element, ComputedTextStyle>()
  if (selection.empty) {
    return [sampleAt(editor, selection.$from, storedMarks ?? selection.$from.marks(), styleCache)]
  }

  const samples: FormattingSample[] = []
  doc.nodesBetween(selection.from, selection.to, (node, position) => {
    if (!node.isText) return
    const from = Math.max(selection.from, position)
    const to = Math.min(selection.to, position + node.nodeSize)
    if (to <= from) return
    samples.push(sampleAt(editor, doc.resolve(position), node.marks, styleCache))
  })
  return samples.length > 0
    ? samples
    : [sampleAt(editor, selection.$from, storedMarks ?? selection.$from.marks(), styleCache)]
}

function sampleAt(
  editor: Editor,
  position: ResolvedPos,
  marks: readonly Mark[],
  styleCache: WeakMap<Element, ComputedTextStyle>,
): FormattingSample {
  const block = blockContext(position)
  const textStyle = marks.find(mark => mark.type.name === 'textStyle')?.attrs ?? {}
  const highlight = marks.find(mark => mark.type.name === 'highlight')?.attrs ?? null
  const defaults = effectiveTextDefaults(editor, position.pos, block.paragraphRole, styleCache)
  return {
    bold: marks.some(mark => mark.type.name === 'bold'),
    italic: marks.some(mark => mark.type.name === 'italic'),
    underline: marks.some(mark => mark.type.name === 'underline'),
    strike: marks.some(mark => mark.type.name === 'strike'),
    paragraphRole: block.paragraphRole,
    fontFamily: normalizedFontFamily(textStyle.fontFamily) ?? defaults.fontFamily,
    fontSize: positiveNumber(textStyle.fontSize) ?? defaults.fontSize,
    foreground: normalizedColor(textStyle.color) ?? defaults.foreground,
    highlight: normalizedColor(highlight?.color),
    alignment: block.alignment,
    bulletList: block.bulletList,
    orderedList: block.orderedList,
  }
}

function blockContext(position: ResolvedPos): {
  paragraphRole: string
  alignment: string
  bulletList: boolean
  orderedList: boolean
} {
  let paragraphRole = 'normal'
  let alignment = 'left'
  let bulletList = false
  let orderedList = false
  for (let depth = position.depth; depth > 0; depth -= 1) {
    const node = position.node(depth)
    if (node.type.name === 'bulletList') bulletList = true
    if (node.type.name === 'orderedList') orderedList = true
    if (node.isTextblock && paragraphRole === 'normal') {
      paragraphRole = String(node.attrs.role
        ?? (node.type.name === 'heading' ? `heading${node.attrs.level ?? 1}` : 'normal'))
      alignment = String(node.attrs.textAlign
        ?? (paragraphRole === 'title' || paragraphRole === 'caption' ? 'center' : 'left'))
    }
  }
  return { paragraphRole, alignment, bulletList, orderedList }
}

function effectiveTextDefaults(
  editor: Editor,
  position: number,
  paragraphRole: string,
  styleCache: WeakMap<Element, ComputedTextStyle>,
): { fontFamily: string, fontSize: number, foreground: string } {
  const fallback = roleDefaults(paragraphRole)
  try {
    const dom = editor.view.domAtPos(Math.max(0, Math.min(position, editor.state.doc.content.size))).node
    const element = dom instanceof HTMLElement ? dom : dom.parentElement
    if (!element) return fallback
    let style = styleCache.get(element)
    if (!style) {
      const computed = window.getComputedStyle(element)
      style = {
        fontFamily: normalizedFontFamily(computed.fontFamily),
        fontSize: cssFontSizeInPoints(computed.fontSize),
        foreground: normalizedColor(computed.color),
      }
      styleCache.set(element, style)
    }
    return {
      fontFamily: style.fontFamily ?? fallback.fontFamily,
      fontSize: style.fontSize ?? fallback.fontSize,
      foreground: style.foreground ?? fallback.foreground,
    }
  } catch {
    return fallback
  }
}

type ComputedTextStyle = {
  fontFamily: string | null
  fontSize: number | null
  foreground: string | null
}

function roleDefaults(role: string): { fontFamily: string, fontSize: number, foreground: string } {
  const size = role === 'title' ? 30
    : role === 'heading1' ? 24
      : role === 'heading2' ? 18
        : role === 'heading3' ? 14
          : role === 'caption' ? 9
            : 11
  return {
    fontFamily: role === 'code' ? 'Cascadia Mono' : 'Segoe UI',
    fontSize: size,
    foreground: '#202020',
  }
}

function normalizedFontFamily(value: unknown): string | null {
  if (typeof value !== 'string') return null
  const family = value.split(',')[0]?.trim().replace(/^['"]|['"]$/gu, '') ?? ''
  return family || null
}

function positiveNumber(value: unknown): number | null {
  const number = typeof value === 'number' ? value : Number(value)
  return Number.isFinite(number) && number > 0 ? number : null
}

function cssFontSizeInPoints(value: string): number | null {
  const number = Number.parseFloat(value)
  if (!Number.isFinite(number) || number <= 0) return null
  const points = value.trim().toLowerCase().endsWith('px') ? number * 0.75 : number
  const nearestInteger = Math.round(points)
  return Math.abs(points - nearestInteger) < 0.1
    ? nearestInteger
    : Math.round(points * 100) / 100
}

function normalizedColor(value: unknown): string | null {
  if (typeof value !== 'string' || !value.trim()) return null
  const color = value.trim()
  if (/^#[0-9a-f]{6}$/iu.test(color)) return color.toUpperCase()
  const rgb = color.match(/^rgba?\(\s*(\d+)\s*[, ]\s*(\d+)\s*[, ]\s*(\d+)/iu)
  if (!rgb) return color
  return `#${[rgb[1], rgb[2], rgb[3]]
    .map(component => Number(component).toString(16).padStart(2, '0'))
    .join('')}`.toUpperCase()
}
