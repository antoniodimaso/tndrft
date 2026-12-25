import { Editor, Extension, Mark, Node as TiptapNode, mergeAttributes, nodeInputRule } from '@tiptap/core'
import { StarterKit } from '@tiptap/starter-kit'
import TextAlign from '@tiptap/extension-text-align'
import { UniqueID } from '@tiptap/extension-unique-id'
import { NodeSelection, Plugin, PluginKey, TextSelection } from '@tiptap/pm/state'
import { Decoration, DecorationSet } from '@tiptap/pm/view'
import katex from 'katex'
import 'katex/dist/katex.min.css'
import './styles.css'
import { collectEditorStatus, collectTextMetrics, type EditorTextMetrics } from './editor-status'
import {
  isStalePluginMessageError,
  stalePluginMessageError,
  targetsCurrentEditor,
} from './plugin-envelope'
import { createEditorBridge, guid } from './editor-bridge'
import type { EditorEnvelope, JsonRecord } from './editor-contracts'
import { EditorTransferRuntime, requiredTransferString } from './editor-transfer'
import { executeEditorCommand } from './editor-commands'
import { loadEditorPluginExtensions } from './editor-plugin-runtime'
import { createDocumentSchemaExtensions } from './editor-schema'
import { EditorMetricsController } from './editor-metrics'
import { applyEditorTheme } from './theme-runtime'
import { configurePrintPage, waitForPrintContent } from './editor-print'

declare const __TNDRFT_VERSION__: string
declare const __TNDRFT_PROTOCOL_VERSION__: number

const protocolVersion = __TNDRFT_PROTOCOL_VERSION__
const renderMode = window.location.hash === '#print' ? 'print' : 'interactive'
document.documentElement.dataset.editorRenderMode = renderMode
let suppressUpdates = false
let zoomFactor = 1
let currentPageId: string | null = null
let currentGeneration = 0
let currentRevision = 0
const pluginBlockNodeTypes = Array.from(new Set(window.__editorPluginBlockNodeTypes ?? []))
  .filter(type => typeof type === 'string' && type.trim().length > 0)
const pluginEnvelopeNodeTypes = Array.from(new Set(window.__editorPluginNodeTypes ?? []))
  .filter(type => typeof type === 'string' && type.trim().length > 0)

const bridge = createEditorBridge(protocolVersion, () => ({
  pageId: currentPageId,
  generation: currentGeneration,
}))
const { send, acknowledge, sendSnapshot, sendPluginMessage, reportEditorError } = bridge
bridge.installPluginApi()
const transfers = new EditorTransferRuntime(setDocument)

function isRecord(value: unknown): value is JsonRecord {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

const documentSchema = createDocumentSchemaExtensions(
  pluginBlockNodeTypes, pluginEnvelopeNodeTypes, reportEditorError,
)
const { safeNumber, mm } = documentSchema


const editorPluginSdkBase: Record<string, unknown> = Object.freeze({
  renderMode,
  Extension,
  Mark,
  Node: TiptapNode,
  mergeAttributes,
  nodeInputRule,
  Plugin,
  PluginKey,
  NodeSelection,
  TextSelection,
  Decoration,
  DecorationSet,
  katex,
  nodeView: documentSchema.nodeView,
  getAssetSource: (assetId: string): string | null => transfers.getAssetSource(assetId),
  getDocumentContext: (): Readonly<{ pageId: string | null }> => Object.freeze({ pageId: currentPageId }),
})

const externalEditorExtensions = loadEditorPluginExtensions(editorPluginSdkBase, send)

function insertAtTopLevelAfterSelection(nodeJson: unknown): void {
  if (!nodeJson || typeof nodeJson !== 'object') return

  const node = editor.schema.nodeFromJSON(nodeJson as JsonRecord)

  const { state, view } = editor
  const anchor = state.selection.$from
  const insertionPosition = anchor.depth >= 1 ? anchor.after(1) : anchor.pos
  const transaction = state.tr.insert(insertionPosition, node)
  const cursorPosition = Math.min(insertionPosition + 1, transaction.doc.content.size)
  transaction.setSelection(TextSelection.near(transaction.doc.resolve(cursorPosition), 1))
  view.dispatch(transaction.scrollIntoView())
  view.focus()
}

const editorElement = document.querySelector<HTMLElement>('#editor')
if (!editorElement) throw new Error('tndrft editor host element was not found.')

let textMetrics: EditorTextMetrics = { wordCount: 0, characterCount: 0 }
let metricsController: EditorMetricsController | null = null
let statusFrame: number | null = null
const editorIndent = '  '

function handleEditorTab(view: any, event: KeyboardEvent): boolean {
  if (event.key !== 'Tab') return false

  event.preventDefault()
  const { state } = view
  const { selection } = state
  if (!(selection instanceof TextSelection)) return true

  if (!event.shiftKey) {
    view.dispatch(state.tr.insertText(editorIndent, selection.from, selection.to).scrollIntoView())
    view.focus()
    return true
  }

  const { $from } = selection
  const offset = $from.parentOffset
  const lineStartOffset = Math.max(0, $from.parent.textContent.lastIndexOf('\n', offset - 1) + 1)
  const linePrefix = $from.parent.textContent.slice(lineStartOffset, offset)
  const removable = linePrefix.match(/^ {1,2}/u)?.[0].length ?? 0
  if (removable > 0) {
    const start = $from.start() + lineStartOffset
    view.dispatch(state.tr.delete(start, start + removable).scrollIntoView())
  }
  view.focus()
  return true
}

const editor = new Editor({
  element: editorElement,
  editable: renderMode === 'interactive',
  extensions: [
    StarterKit.configure({ heading: { levels: [1, 2, 3] }, codeBlock: false, listItem: false }),
    documentSchema.listItem,
    TextAlign.configure({ types: ['heading', 'paragraph'], alignments: ['left', 'center', 'right', 'justify'] }),
    UniqueID.configure({
      attributeName: 'blockId',
      types: ['paragraph', 'heading', 'bulletList', 'orderedList', 'horizontalRule', 'pluginBlock', ...pluginBlockNodeTypes],
      generateID: () => guid(),
    }),
    ...(documentSchema.extensions as any[]),
    ...externalEditorExtensions,
  ],
  content: { type: 'doc', content: [{ type: 'paragraph', attrs: { blockId: guid(), role: 'normal' } }] },
  editorProps: {
    attributes: {
      class: 'tiptap',
      spellcheck: 'false',
      autocomplete: 'off',
      autocorrect: 'off',
      autocapitalize: 'off',
    },
    handleKeyDown: (_view, event) => handleEditorTab(_view, event),
  },
  onUpdate: () => {
    metricsController?.invalidate()
    if (!suppressUpdates) {
      send('dirty', { pageId: currentPageId, status: status() })
    }
  },
  onSelectionUpdate: () => publishStatus(),
  onFocus: () => publishStatus(),
  onBlur: () => publishStatus(),
})

metricsController = new EditorMetricsController(
  () => collectTextMetrics(editor),
  metrics => {
    textMetrics = metrics
    publishStatus()
  },
)
metricsController.refreshNow(false)

function status(): JsonRecord {
  return collectEditorStatus(editor, currentPageId, zoomFactor, textMetrics)
}

function publishStatus(): void {
  if (statusFrame !== null) return
  statusFrame = window.requestAnimationFrame(() => {
    statusFrame = null
    send('statusChanged', status())
  })
}

function publishStatusImmediately(): void {
  if (statusFrame !== null) {
    window.cancelAnimationFrame(statusFrame)
    statusFrame = null
  }
  send('statusChanged', status())
}

function refreshTextMetrics(): void {
  metricsController?.refreshNow()
}

function setPage(payload: JsonRecord): void {
  const page = (payload.page ?? {}) as JsonRecord
  const root = document.documentElement
  root.style.setProperty('--page-width', mm(page.widthMm, 210))
  root.style.setProperty('--page-height', mm(page.heightMm, 297))
  root.style.setProperty('--page-margin-top', mm(page.marginTopMm, 20))
  root.style.setProperty('--page-margin-right', mm(page.marginRightMm, 20))
  root.style.setProperty('--page-margin-bottom', mm(page.marginBottomMm, 20))
  root.style.setProperty('--page-margin-left', mm(page.marginLeftMm, 20))
  if (typeof page.background === 'string' && page.background.toLowerCase() !== '#ffffff') {
    root.style.setProperty('--document-page-background', page.background)
  } else {
    root.style.removeProperty('--document-page-background')
  }
  if (renderMode === 'print') configurePrintPage(mm(page.widthMm, 210), mm(page.heightMm, 297))
}

function setTheme(payload: JsonRecord): void {
  applyEditorTheme(document, payload)
}

function refreshEditorAfterDocumentLoad(): void {
  window.requestAnimationFrame(() => {
    const editorDom = editor.view.dom as HTMLElement
    void editorDom.offsetHeight
    editor.view.focus()

    window.requestAnimationFrame(() => {
      void editorDom.offsetHeight
    })
  })
}

function setDocument(payload: JsonRecord): void {
  currentPageId = typeof payload.pageId === 'string' ? payload.pageId : null
  currentGeneration = Number.isSafeInteger(payload.generation) && Number(payload.generation) >= 0
    ? Number(payload.generation)
    : 0
  currentRevision = Number.isSafeInteger(payload.revision) && Number(payload.revision) >= 0
    ? Number(payload.revision)
    : 0
  transfers.registerPayloadAssets(payload)
  setPage(payload)
  suppressUpdates = true
  try {
    editor.commands.setContent((payload.document ?? { type: 'doc', content: [{ type: 'paragraph' }] }) as any, {
      emitUpdate: false,
      errorOnInvalidContent: renderMode === 'print',
    })
  } finally {
    suppressUpdates = false
  }
  if (renderMode === 'print') {
    const pageId = currentPageId
    void waitForPrintContent(editor.view.dom).then(
      () => send('printPageReady', { pageId }),
      error => reportEditorError('Prepare printable page', error),
    )
    return
  }
  refreshTextMetrics()
  refreshEditorAfterDocumentLoad()
  publishStatusImmediately()
  window.dispatchEvent(new CustomEvent('tndrft:document-loaded', { detail: { pageId: currentPageId } }))
}

function applyIncrementalUpdate(payload: JsonRecord): void {
  const pageId = requiredTransferString(payload, 'pageId')
  const revision = Number(payload.revision)
  const blockId = requiredTransferString(payload, 'blockId')
  if (pageId !== currentPageId) throw new Error('The incremental update targets another page.')
  if (!Number.isSafeInteger(revision) || revision <= currentRevision) return

  const document = editor.getJSON() as unknown as JsonRecord
  if (!Array.isArray(document.content)) throw new Error('The editor document has no block array.')
  const index = document.content.findIndex(node =>
    isRecord(node)
    && isRecord(node.attrs)
    && node.attrs.blockId === blockId)
  if (index < 0) throw new Error('The incremental update block was not found.')

  if (payload.remove === true) {
    document.content.splice(index, 1)
  } else if (!isRecord(payload.block)) {
    throw new Error('The incremental update has no valid block.')
  } else {
    document.content[index] = payload.block
  }

  suppressUpdates = true
  try {
    editor.commands.setContent(document as any, { emitUpdate: false })
  } finally {
    suppressUpdates = false
  }
  currentRevision = revision
  refreshTextMetrics()
  refreshEditorAfterDocumentLoad()
  send('incrementalUpdateApplied', { pageId, revision })
}

function receive(message: EditorEnvelope): void {
  bridge.setLastInboundMessage(message)
  try {
    if (message.version !== undefined && message.version !== protocolVersion) {
      throw new Error(`Unsupported tndrft editor protocol version: ${message.version}`)
    }
    const payload = message.payload ?? {}
    switch (message.type) {
      case 'loadDocument': setDocument(payload); break
      case 'applyIncrementalUpdate': applyIncrementalUpdate(payload); break
      case 'beginDocumentTransfer': transfers.beginDocument(payload); break
      case 'appendDocumentChunk': transfers.appendDocument(payload); break
      case 'commitDocumentTransfer': transfers.commitDocument(payload); break
      case 'beginAssetTransfer': transfers.beginAsset(payload); break
      case 'appendAssetChunk': transfers.appendAsset(payload); break
      case 'commitAssetTransfer': transfers.commitAsset(payload); break
      case 'clear':
        currentPageId = null
        transfers.clear()
        suppressUpdates = true
        try {
          editor.commands.setContent({ type: 'doc', content: [{ type: 'paragraph', attrs: { blockId: guid(), role: 'normal' } }] }, { emitUpdate: false })
        } finally {
          suppressUpdates = false
        }
        refreshTextMetrics()
        publishStatusImmediately()
        break
      case 'executeCommand':
        executeEditorCommand(
          editor,
          String(payload.command ?? ''),
          payload.argument,
          send,
          status,
          refreshTextMetrics,
          sendPluginMessage,
          publishStatusImmediately,
        )
        break
      case 'setTheme': setTheme(payload); break
      case 'setZoom':
        zoomFactor = Math.max(.25, Math.min(2, safeNumber(payload.zoomFactor, 1)))
        document.documentElement.style.setProperty('--zoom', String(zoomFactor))
        publishStatusImmediately()
        break
      case 'focus': editor.commands.focus(); break
      case 'insertContent':
        transfers.registerPayloadAssets(payload)
        if (payload.placement === 'topLevelAfterSelection') {
          insertAtTopLevelAfterSelection(payload.node)
        } else {
          editor.chain().focus().insertContent(payload.node as any).run()
        }
        break
      case 'pluginMessage':
        if (!targetsCurrentEditor(payload, { pageId: currentPageId, generation: currentGeneration })) {
          throw new Error(stalePluginMessageError)
        }
        window.dispatchEvent(new CustomEvent('tndrft:plugin-message', { detail: payload }))
        break
      case 'requestSnapshot':
        window.dispatchEvent(new CustomEvent('tndrft:snapshot-requested', { detail: { pageId: currentPageId } }))
        sendSnapshot({ pageId: currentPageId, document: editor.getJSON() as unknown as JsonRecord, status: status(), requestId: payload.requestId ?? null })
        break
    }
    acknowledge(message, true)
  } catch (error) {
    const messageText = error instanceof Error ? error.message : String(error)
    acknowledge(message, false, messageText)
    if (!isStalePluginMessageError(error)) {
      send('error', {
        kind: 'message',
        message: messageText,
        stack: error instanceof Error ? error.stack ?? '' : '',
        pageId: currentPageId,
        generation: currentGeneration,
        messageId: message.messageId ?? null,
        messageType: message.type,
      })
    }
  }
}

window.documentHost = { receive }
bridge.installGlobalErrorHandlers()
send('ready', { version: __TNDRFT_VERSION__, protocolVersion })
send('statusChanged', status())
