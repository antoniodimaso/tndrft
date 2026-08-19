import type { Editor } from '@tiptap/core'
import type { JsonRecord } from './editor-contracts'

export function executeEditorCommand(
  editor: Editor,
  command: string,
  argument: unknown,
  send: (type: string, payload?: JsonRecord | null) => void,
  status: () => JsonRecord,
  refreshMetrics: () => void,
): void {
  const chain = editor.chain().focus()
  switch (command) {
    case 'undo': chain.undo().run(); break
    case 'redo': chain.redo().run(); break
    case 'toggleBold': chain.toggleBold().run(); break
    case 'toggleItalic': chain.toggleItalic().run(); break
    case 'toggleUnderline': chain.toggleUnderline().run(); break
    case 'toggleStrike': chain.toggleStrike().run(); break
    case 'toggleSuperscript': chain.toggleMark('superscript').run(); break
    case 'toggleSubscript': chain.toggleMark('subscript').run(); break
    case 'alignLeft': chain.setTextAlign('left').run(); break
    case 'alignCenter': chain.setTextAlign('center').run(); break
    case 'alignRight': chain.setTextAlign('right').run(); break
    case 'alignJustify': chain.setTextAlign('justify').run(); break
    case 'toggleBulletList': chain.toggleBulletList().run(); break
    case 'toggleOrderedList': chain.toggleOrderedList().run(); break
    case 'setFontFamily': chain.setMark('textStyle', { fontFamily: String(argument ?? 'Segoe UI') }).run(); break
    case 'setFontSize': chain.setMark('textStyle', { fontSize: safeNumber(argument, 11) }).run(); break
    case 'setColor': chain.setMark('textStyle', { color: String(argument ?? '#000000') }).run(); break
    case 'setHighlight': chain.setMark('highlight', { color: String(argument ?? '#fff59d') }).run(); break
    case 'unsetHighlight': chain.unsetMark('highlight').run(); break
    case 'clearFormatting': chain.unsetAllMarks().clearNodes().run(); break
    case 'selectAll': chain.selectAll().run(); break
    case 'cut': document.execCommand('cut'); break
    case 'copy': document.execCommand('copy'); break
    case 'paste':
      void navigator.clipboard.readText()
        .then(text => {
          editor.chain().focus().insertContent(text).run()
          refreshMetrics()
        })
        .catch(error => send('error', {
          message: `Paste failed: ${error instanceof Error ? error.message : String(error)}`,
        }))
      break
    case 'setParagraphRole': setParagraphRole(editor, String(argument ?? 'Normal')); break
  }
  send('statusChanged', status())
}

function setParagraphRole(editor: Editor, displayRole: string): void {
  const normalized = displayRole.toLowerCase().replaceAll(' ', '')
  if (normalized === 'title' || normalized.startsWith('heading')) {
    const level = normalized === 'heading2' ? 2 : normalized === 'heading3' ? 3 : 1
    const role = normalized === 'title' ? 'title' : `heading${level}`
    editor.chain().focus().setHeading({ level: level as 1 | 2 | 3 })
      .updateAttributes('heading', { role }).run()
  } else {
    const role = normalized === 'quote' || normalized === 'caption' ? normalized : 'normal'
    editor.chain().focus().setParagraph().updateAttributes('paragraph', { role }).run()
  }
}

function safeNumber(value: unknown, fallback: number): number {
  const number = Number(value)
  return Number.isFinite(number) ? number : fallback
}
