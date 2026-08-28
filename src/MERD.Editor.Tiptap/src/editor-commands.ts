import type { Editor } from '@tiptap/core'
import { TextSelection } from '@tiptap/pm/state'
import type { JsonRecord } from './editor-contracts'

type PluginMessageSender = (pluginId: string, messageType: string, data?: unknown) => void

export function executeEditorCommand(
  editor: Editor,
  command: string,
  argument: unknown,
  send: (type: string, payload?: JsonRecord | null) => void,
  status: () => JsonRecord,
  refreshMetrics: () => void,
  sendPluginMessage: PluginMessageSender = () => {},
  publishStatus: () => void = () => send('statusChanged', status()),
): void {
  const chain = editor.chain().focus()
  switch (command) {
    case 'undo': chain.undo().run(); break
    case 'redo': chain.redo().run(); break
    case 'toggleBold': toggleSelectionMark(editor, chain, 'bold'); break
    case 'toggleItalic': toggleSelectionMark(editor, chain, 'italic'); break
    case 'toggleUnderline': toggleSelectionMark(editor, chain, 'underline'); break
    case 'toggleStrike': toggleSelectionMark(editor, chain, 'strike'); break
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
    case 'clearFormatting':
      chain
        .unsetMark('bold')
        .unsetMark('italic')
        .unsetMark('underline')
        .unsetMark('strike')
        .unsetMark('code')
        .unsetMark('superscript')
        .unsetMark('subscript')
        .unsetMark('textStyle')
        .unsetMark('highlight')
        .clearNodes()
        .run()
      break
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
    case 'getSelection': getSelection(editor, argument, sendPluginMessage); break
    case 'applyPluginInlineMark': applyPluginMark(editor, argument); break
    case 'insertPluginInlineMark': insertPluginMarkedText(editor, argument); refreshMetrics(); break
    case 'updatePluginInlineMark': updatePluginMark(editor, argument); break
    case 'removePluginInlineMark': removePluginMark(editor, argument); break
    case 'revealAnnotation': revealAnnotation(editor, argument); break
  }
  publishStatus()
}

function toggleSelectionMark(editor: Editor, chain: any, markName: string): void {
  const selection = editor.state?.selection
  if (!selection || selection.empty) {
    chain.toggleMark(markName).run()
    return
  }

  let containsText = false
  let everySelectedTextHasMark = true
  editor.state.doc.nodesBetween(selection.from, selection.to, (node, position) => {
    if (!node.isText) return
    const from = Math.max(selection.from, position)
    const to = Math.min(selection.to, position + node.nodeSize)
    if (to <= from) return
    containsText = true
    if (!node.marks.some(mark => mark.type.name === markName)) everySelectedTextHasMark = false
  })
  if (!containsText) {
    chain.toggleMark(markName).run()
  } else if (everySelectedTextHasMark) {
    chain.unsetMark(markName).run()
  } else {
    chain.setMark(markName).run()
  }
}

export function applyPluginMark(editor: Editor, argument: unknown): void {
  const attributes = pluginMarkAttributes(argument)
  if (!attributes) return
  editor.chain().setMark('pluginMark', attributes).run()
}

export function insertPluginMarkedText(editor: Editor, argument: unknown): void {
  const attributes = pluginMarkAttributes(argument)
  const text = argument && typeof argument === 'object'
    ? String((argument as JsonRecord).text ?? '')
    : ''
  if (!attributes || !text) return

  const markType = editor.schema.marks.pluginMark
  if (!markType) return
  const { state, view } = editor
  const { from, to } = state.selection
  const transaction = state.tr.insertText(text, from, to)
  const end = from + text.length
  transaction.addMark(from, end, markType.create(attributes))
  transaction.setSelection(TextSelection.near(transaction.doc.resolve(end)))
  view.dispatch(transaction.scrollIntoView())
  view.focus()
}

export function updatePluginMark(editor: Editor, argument: unknown): void {
  const annotationId = annotationIdFrom(argument)
  const attributes = pluginMarkAttributes(argument)
  if (!annotationId || !attributes) return

  const markType = editor.schema.marks.pluginMark
  if (!markType) return
  const transaction = editor.state.tr
  editor.state.doc.nodesBetween(0, editor.state.doc.content.size, (node, position) => {
    if (!node.isText) return
    for (const mark of node.marks) {
      if (mark.type.name !== 'pluginMark' || String(mark.attrs.annotationId ?? '') !== annotationId) continue
      transaction.removeMark(position, position + node.nodeSize, mark)
      transaction.addMark(position, position + node.nodeSize, markType.create(attributes))
    }
  })
  if (transaction.docChanged) editor.view.dispatch(transaction)
}

export function removePluginMark(editor: Editor, argument: unknown): void {
  const annotationId = annotationIdFrom(argument)
  if (!annotationId) return

  const transaction = editor.state.tr
  editor.state.doc.nodesBetween(0, editor.state.doc.content.size, (node, position) => {
    if (!node.isText) return
    for (const mark of node.marks) {
      if (mark.type.name === 'pluginMark' && String(mark.attrs.annotationId ?? '') === annotationId) {
        transaction.removeMark(position, position + node.nodeSize, mark)
      }
    }
  })
  if (transaction.docChanged) editor.view.dispatch(transaction)
}

function getSelection(editor: Editor, argument: unknown, sendPluginMessage: PluginMessageSender): void {
  if (!argument || typeof argument !== 'object') return
  const pluginId = String((argument as JsonRecord).pluginId ?? '')
  const requestId = String((argument as JsonRecord).requestId ?? '')
  if (!pluginId || !requestId) return

  const { selection } = editor.state
  sendPluginMessage(pluginId, 'selection', {
    requestId,
    text: editor.state.doc.textBetween(selection.from, selection.to, '\n'),
    isCollapsed: selection.empty,
  })
}

function annotationIdFrom(argument: unknown): string {
  if (!argument || typeof argument !== 'object') return ''
  return String((argument as JsonRecord).annotationId ?? '')
}

function pluginMarkAttributes(argument: unknown): JsonRecord | null {
  if (!argument || typeof argument !== 'object') return null
  const value = argument as JsonRecord
  const annotationId = String(value.annotationId ?? '')
  const pluginId = String(value.pluginId ?? '')
  const typeId = String(value.typeId ?? '')
  const schemaVersion = Number(value.schemaVersion ?? 1)
  if (!annotationId || !pluginId || !typeId || !Number.isSafeInteger(schemaVersion) || schemaVersion < 1) {
    return null
  }
  const data = value.data && typeof value.data === 'object' && !Array.isArray(value.data)
    ? value.data
    : {}
  return { annotationId, pluginId, typeId, schemaVersion, data }
}

function revealAnnotation(editor: Editor, argument: unknown): void {
  const annotationId = argument && typeof argument === 'object'
    ? String((argument as JsonRecord).annotationId ?? '')
    : ''
  if (!annotationId) return

  let start: number | null = null
  let end: number | null = null
  editor.state.doc.descendants((node, position) => {
    if (!node.isText || start !== null) return true
    if (node.marks.some(mark => mark.type.name === 'pluginMark'
      && String(mark.attrs.annotationId ?? '') === annotationId)) {
      start = position
      end = position + node.nodeSize
      return false
    }
    return true
  })
  if (start === null || end === null) return
  editor.chain().focus().setTextSelection({ from: start, to: end }).scrollIntoView().run()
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
