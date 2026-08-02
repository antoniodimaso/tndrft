import type { Editor } from '@tiptap/core'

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
  const paragraph = editor.getAttributes('paragraph')
  const heading = editor.getAttributes('heading')
  const codeBlock = editor.getAttributes('codeBlock')
  const textStyle = editor.getAttributes('textStyle')
  const highlight = editor.getAttributes('highlight')
  const isCodeBlock = editor.isActive('codeBlock')
  const isHeading = editor.isActive('heading')
  const activeNode = isCodeBlock ? codeBlock : (isHeading ? heading : paragraph)
  return {
    pageId,
    wordCount: textMetrics.wordCount,
    characterCount: textMetrics.characterCount,
    canUndo: editor.can().undo(),
    canRedo: editor.can().redo(),
    bold: editor.isActive('bold'),
    italic: editor.isActive('italic'),
    underline: editor.isActive('underline'),
    strike: editor.isActive('strike'),
    paragraphRole: String(activeNode.role ?? (isCodeBlock ? 'code' : (isHeading ? `heading${activeNode.level ?? 1}` : 'normal'))),
    fontFamily: textStyle.fontFamily ?? null,
    fontSize: textStyle.fontSize ?? null,
    foreground: textStyle.color ?? null,
    highlight: highlight.color ?? null,
    alignment: String(isCodeBlock ? 'left' : (activeNode.textAlign ?? 'left')),
    zoomFactor,
  }
}
