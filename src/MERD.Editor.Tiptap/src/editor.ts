import { Editor, Extension, Mark, Node as TiptapNode, mergeAttributes, nodeInputRule } from '@tiptap/core'
import { ListItem } from '@tiptap/extension-list'
import { StarterKit } from '@tiptap/starter-kit'
import TextAlign from '@tiptap/extension-text-align'
import { UniqueID } from '@tiptap/extension-unique-id'
import { NodeSelection, Plugin, PluginKey, TextSelection } from '@tiptap/pm/state'
import { Decoration, DecorationSet } from '@tiptap/pm/view'
import katex from 'katex'
import 'katex/dist/katex.min.css'
import './styles.css'
import { collectEditorStatus, collectTextMetrics, type EditorTextMetrics } from './editor-status'
import { BinaryTransferBuffer, TextTransferBuffer } from './transfer-buffer'
import { createPluginEnvelope, targetsCurrentEditor } from './plugin-envelope'

type JsonRecord = Record<string, unknown>
type Envelope = { type: string; payload?: JsonRecord | null; version?: number; messageId?: string | null }

declare global {
  interface Window {
    invokeCSharpAction?: (message: string) => void
    merdHost: { receive: (message: Envelope) => void }
    merdEditorPlugins?: Array<{
      pluginId: string
      extensions?: unknown[]
      createExtensions?: (api: Record<string, unknown>) => unknown[]
    }>
    __merdPluginNodeTypes?: string[]
    __merdPluginBlockNodeTypes?: string[]
    __merdPluginInlineNodeTypes?: string[]
    __merdPluginBootstrapErrors?: Array<{ message?: string; filename?: string; line?: number; column?: number }>
    __merdQueuedPluginMessages?: Array<{ pluginId: string; messageType: string; data?: unknown }>
    merdPluginApi: {
      send: (pluginId: string, messageType: string, data?: unknown) => void
    }
  }
}

declare const __MERD_VERSION__: string
declare const __MERD_PROTOCOL_VERSION__: number

const protocolVersion = __MERD_PROTOCOL_VERSION__
const assetSources = new Map<string, string>()
const maxTransferCharacters = 16 * 1024 * 1024
const maxAssetBytes = 64 * 1024 * 1024
const pendingAssetTransfers = new BinaryTransferBuffer<{ assetId: string; mediaType: string }>(4, maxAssetBytes)
const pendingDocumentTransfers = new TextTransferBuffer<null>(1, maxTransferCharacters)
const bridgeChunkCharacters = 256 * 1024
let suppressUpdates = false
let zoomFactor = 1
let currentPageId: string | null = null
let currentGeneration = 0
let currentRevision = 0
let lastInboundMessage: Envelope | null = null
const pluginBlockNodeTypes = Array.from(new Set(window.__merdPluginBlockNodeTypes ?? []))
  .filter(type => typeof type === 'string' && type.trim().length > 0)
const pluginEnvelopeNodeTypes = Array.from(new Set(window.__merdPluginNodeTypes ?? []))
  .filter(type => typeof type === 'string' && type.trim().length > 0)

function guid(): string {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID()
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, character => {
    const random = Math.random() * 16 | 0
    const value = character === 'x' ? random : (random & 0x3) | 0x8
    return value.toString(16)
  })
}

function isRecord(value: unknown): value is JsonRecord {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function send(type: string, payload: JsonRecord | null = null): void {
  const envelope = JSON.stringify({ type, payload, version: protocolVersion })
  try {
    if (typeof window.invokeCSharpAction === 'function') window.invokeCSharpAction(envelope)
    else console.debug('[MERD bridge]', envelope)
  } catch (error) {
    console.error('MERD bridge failed', error)
  }
}

function acknowledge(message: Envelope, accepted: boolean, error?: string): void {
  if (typeof message.messageId !== 'string' || message.messageId.length === 0) return
  send('acknowledged', {
    messageId: message.messageId,
    accepted,
    ...(error ? { error } : {}),
  })
}

function sendSnapshot(payload: JsonRecord): void {
  const transferId = guid().replaceAll('-', '')
  const serialized = JSON.stringify(payload)
  send('beginSnapshotTransfer', { transferId })
  for (let offset = 0; offset < serialized.length; offset += bridgeChunkCharacters) {
    send('appendSnapshotChunk', {
      transferId,
      chunk: serialized.slice(offset, offset + bridgeChunkCharacters),
    })
  }
  send('commitSnapshotTransfer', { transferId })
}

window.merdPluginApi = {
  send(pluginId: string, messageType: string, data: unknown = null): void {
    send('pluginMessage', createPluginEnvelope(
      pluginId,
      messageType,
      data,
      { pageId: currentPageId, generation: currentGeneration },
      guid().replaceAll('-', ''),
    ) as JsonRecord)
  },
}
for (const queued of window.__merdQueuedPluginMessages ?? []) {
  window.merdPluginApi.send(queued.pluginId, queued.messageType, queued.data)
}
window.__merdQueuedPluginMessages = []

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

function errorStack(error: unknown): string {
  return error instanceof Error ? error.stack ?? '' : ''
}

function reportEditorError(context: string, error: unknown): void {
  send('error', {
    kind: 'runtime',
    message: `${context}: ${errorMessage(error)}`,
    stack: errorStack(error),
    pageId: currentPageId,
    generation: currentGeneration,
    lastMessageType: lastInboundMessage?.type ?? null,
    lastMessageId: lastInboundMessage?.messageId ?? null,
  })
}

function runNodeAction(context: string, action: () => void): void {
  try {
    action()
  } catch (error) {
    reportEditorError(context, error)
  }
}

function nodePosition(props: any): number {
  const position = typeof props.getPos === 'function' ? props.getPos() : props.getPos
  if (typeof position !== 'number' || !Number.isInteger(position) || position < 0) {
    throw new Error('The editor could not resolve the current node position.')
  }
  return position
}

function selectCurrentNode(props: any): void {
  const position = nodePosition(props)
  const { state, dispatch } = props.editor.view
  const node = state.doc.nodeAt(position)
  if (!node) throw new Error('The node no longer exists in the current document.')

  if (!(state.selection instanceof NodeSelection) || state.selection.from !== position) {
    dispatch(state.tr.setSelection(NodeSelection.create(state.doc, position)))
  }
  props.editor.view.focus()
}

function updateNodeAttributes(props: any, attributes: JsonRecord): void {
  const position = nodePosition(props)
  const { state, dispatch } = props.editor.view
  const node = state.doc.nodeAt(position)
  if (!node) throw new Error('The node no longer exists in the current document.')

  dispatch(state.tr.setNodeMarkup(
    position,
    node.type,
    { ...node.attrs, ...attributes },
    node.marks,
  ))
}

function deleteCurrentNode(props: any): void {
  const position = nodePosition(props)
  const { state, dispatch } = props.editor.view
  const node = state.doc.nodeAt(position)
  if (!node) throw new Error('The node no longer exists in the current document.')

  dispatch(state.tr.delete(position, position + node.nodeSize))
  props.editor.commands.focus()
}

function safeNumber(value: unknown, fallback: number): number {
  const parsed = typeof value === 'number' ? value : Number(value)
  return Number.isFinite(parsed) && parsed > 0 ? parsed : fallback
}

function safeNumberOrZero(value: unknown, fallback = 0): number {
  const parsed = typeof value === 'number' ? value : Number(value)
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : fallback
}

function mm(value: unknown, fallback: number): string {
  return `${safeNumber(value, fallback)}mm`
}

function alignValue(value: unknown): 'left' | 'center' | 'right' | 'stretch' {
  return value === 'left' || value === 'right' || value === 'stretch' ? value : 'center'
}

const MerdBlockAttributes = Extension.create({
  name: 'merdBlockAttributes',
  addGlobalAttributes() {
    return [
      {
        types: ['paragraph', 'heading', 'bulletList', 'orderedList', ...pluginBlockNodeTypes],
        attributes: {
          role: {
            default: 'normal',
            parseHTML: (element: HTMLElement) => element.getAttribute('data-role') ?? 'normal',
            renderHTML: attributes => ({ 'data-role': attributes.role ?? 'normal' }),
          },
          spaceBeforePt: {
            default: 0,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.marginTop) || 0,
            renderHTML: attributes => ({ style: `margin-top:${safeNumberOrZero(attributes.spaceBeforePt)}pt` }),
          },
          spaceAfterPt: {
            default: 6,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.marginBottom) || 6,
            renderHTML: attributes => ({ style: `margin-bottom:${safeNumberOrZero(attributes.spaceAfterPt, 6)}pt` }),
          },
          lineSpacing: {
            default: 1.15,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.lineHeight) || 1.15,
            renderHTML: attributes => ({ style: `line-height:${safeNumber(attributes.lineSpacing, 1.15)}` }),
          },
          firstLineIndentMm: {
            default: 0,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.textIndent) || 0,
            renderHTML: attributes => ({ style: `text-indent:${safeNumberOrZero(attributes.firstLineIndentMm)}mm` }),
          },
          leftIndentMm: {
            default: 0,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.marginLeft) || 0,
            renderHTML: attributes => ({ style: `margin-left:${safeNumberOrZero(attributes.leftIndentMm)}mm` }),
          },
          rightIndentMm: {
            default: 0,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.marginRight) || 0,
            renderHTML: attributes => ({ style: `margin-right:${safeNumberOrZero(attributes.rightIndentMm)}mm` }),
          },
        },
      },
      {
        types: ['horizontalRule'],
        attributes: {
          thicknessPt: {
            default: 1,
            parseHTML: element => Number.parseFloat((element as HTMLElement).style.borderTopWidth) || 1,
            renderHTML: attributes => ({ style: `border-top-width:${safeNumber(attributes.thicknessPt, 1)}pt` }),
          },
          color: {
            default: '#808080',
            parseHTML: element => (element as HTMLElement).style.borderTopColor || '#808080',
            renderHTML: attributes => ({ style: `border-top-color:${String(attributes.color ?? '#808080')}` }),
          },
        },
      },
    ]
  },
})

const MerdTextStyle = Mark.create({
  name: 'textStyle',
  priority: 101,
  addAttributes() {
    return {
      fontFamily: { default: null },
      fontSize: { default: null },
      color: { default: null },
    }
  },
  parseHTML() {
    return [{
      tag: 'span[style]',
      getAttrs: element => {
        const style = (element as HTMLElement).style
        return {
          fontFamily: style.fontFamily?.replace(/^['"]|['"]$/g, '') || null,
          fontSize: style.fontSize ? Number.parseFloat(style.fontSize) : null,
          color: style.color || null,
        }
      },
    }]
  },
  renderHTML({ HTMLAttributes }) {
    const declarations: string[] = []
    if (HTMLAttributes.fontFamily) declarations.push(`font-family:${HTMLAttributes.fontFamily}`)
    if (HTMLAttributes.fontSize) declarations.push(`font-size:${HTMLAttributes.fontSize}pt`)
    if (HTMLAttributes.color) declarations.push(`color:${HTMLAttributes.color}`)
    return ['span', { style: declarations.join(';') }, 0]
  },
})

const MerdHighlight = Mark.create({
  name: 'highlight',
  addAttributes() { return { color: { default: '#fff59d' } } },
  parseHTML() {
    return [{ tag: 'mark', getAttrs: element => ({ color: (element as HTMLElement).style.backgroundColor || '#fff59d' }) }]
  },
  renderHTML({ HTMLAttributes }) {
    return ['mark', { style: `background-color:${HTMLAttributes.color ?? '#fff59d'}` }, 0]
  },
})

const Superscript = Mark.create({
  name: 'superscript',
  excludes: 'subscript',
  parseHTML: () => [{ tag: 'sup' }],
  renderHTML: () => ['sup', 0],
})

const Subscript = Mark.create({
  name: 'subscript',
  excludes: 'superscript',
  parseHTML: () => [{ tag: 'sub' }],
  renderHTML: () => ['sub', 0],
})

function parseJsonAttribute(value: unknown): JsonRecord {
  if (value && typeof value === 'object' && !Array.isArray(value)) return value as JsonRecord
  if (typeof value !== 'string' || !value.trim()) return {}
  try {
    const parsed = JSON.parse(value)
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed) ? parsed as JsonRecord : {}
  } catch {
    return {}
  }
}

function pluginFallback(attrs: JsonRecord): JsonRecord {
  return parseJsonAttribute(attrs.fallback)
}

function createPluginBlockView(props: any) {
  let currentNode = props.node
  const wrapper = document.createElement('section')
  wrapper.className = 'merd-plugin-placeholder merd-plugin-block'
  const title = document.createElement('strong')
  const detail = document.createElement('span')
  wrapper.append(title, detail)

  const render = () => {
    const fallback = pluginFallback(currentNode.attrs as JsonRecord)
    const pluginId = String(currentNode.attrs.pluginId ?? '')
    const typeId = String(currentNode.attrs.typeId ?? '')
    const available = currentNode.attrs.available === true
    title.textContent = String(fallback.label ?? (available ? 'Plug-in content' : 'Plug-in required'))
    detail.textContent = available
      ? `${pluginId}:${typeId}`
      : `This content requires ${pluginId || 'an unavailable plug-in'}. Its data is preserved.`
    wrapper.dataset.pluginId = pluginId
    wrapper.dataset.typeId = typeId
  }

  render()
  return {
    dom: wrapper,
    update(node: any) {
      if (node.type.name !== 'pluginBlock') return false
      currentNode = node
      render()
      return true
    },
    selectNode() { wrapper.classList.add('is-selected') },
    deselectNode() { wrapper.classList.remove('is-selected') },
  }
}

const PluginBlockNode = TiptapNode.create({
  name: 'pluginBlock',
  group: 'block',
  atom: true,
  selectable: true,
  draggable: true,
  addAttributes() {
    return {
      blockId: { default: null },
      pluginId: { default: '' },
      typeId: { default: '' },
      schemaVersion: { default: 1 },
      data: { default: {}, rendered: false },
      assetIds: { default: [], rendered: false },
      fallback: { default: null, rendered: false },
      extensionData: { default: null, rendered: false },
      available: { default: false },
    }
  },
  parseHTML: () => [{ tag: 'section[data-merd-plugin-block]' }],
  renderHTML({ HTMLAttributes }) {
    return ['section', mergeAttributes(HTMLAttributes, { 'data-merd-plugin-block': 'true' })]
  },
  addNodeView() { return createPluginBlockView },
})

function createPluginInlineView(props: any) {
  let currentNode = props.node
  const element = document.createElement('span')
  element.className = 'merd-plugin-inline'

  const render = () => {
    const fallback = pluginFallback(currentNode.attrs as JsonRecord)
    const pluginId = String(currentNode.attrs.pluginId ?? '')
    const typeId = String(currentNode.attrs.typeId ?? '')
    element.textContent = String(fallback.plainText ?? fallback.label ?? `[${pluginId}:${typeId}]`)
    element.title = currentNode.attrs.available === true
      ? `${pluginId}:${typeId}`
      : `Requires plug-in ${pluginId}`
  }

  render()
  return {
    dom: element,
    update(node: any) {
      if (node.type.name !== 'pluginInline') return false
      currentNode = node
      render()
      return true
    },
    selectNode() { element.classList.add('is-selected') },
    deselectNode() { element.classList.remove('is-selected') },
  }
}

const PluginInlineNode = TiptapNode.create({
  name: 'pluginInline',
  group: 'inline',
  inline: true,
  atom: true,
  selectable: true,
  addAttributes() {
    return {
      pluginId: { default: '' },
      typeId: { default: '' },
      schemaVersion: { default: 1 },
      data: { default: {}, rendered: false },
      assetIds: { default: [], rendered: false },
      fallback: { default: null, rendered: false },
      extensionData: { default: null, rendered: false },
      available: { default: false },
    }
  },
  parseHTML: () => [{ tag: 'span[data-merd-plugin-inline]' }],
  renderHTML({ HTMLAttributes }) {
    return ['span', mergeAttributes(HTMLAttributes, { 'data-merd-plugin-inline': 'true' })]
  },
  addNodeView() { return createPluginInlineView },
})

const PluginEnvelopeAttributes = Extension.create({
  name: 'pluginEnvelopeAttributes',
  addGlobalAttributes() {
    if (pluginEnvelopeNodeTypes.length === 0) return []
    return [{
      types: pluginEnvelopeNodeTypes,
      attributes: {
        merdPluginState: {
          default: null,
          rendered: false,
        },
      },
    }]
  },
})

// MERD list items are represented as one styled paragraph with inline runs.
// StarterKit's default `paragraph block*` schema also permits block plug-ins
// inside a list item, which cannot round-trip through the platform-neutral
// ListItemContent model.
const MerdListItem = ListItem.extend({
  content: 'paragraph',
})

const editorPluginSdkBase: Record<string, unknown> = Object.freeze({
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
  nodeView: Object.freeze({
    run: runNodeAction,
    select: selectCurrentNode,
    updateAttributes: updateNodeAttributes,
    remove: deleteCurrentNode,
  }),
  getAssetSource: (assetId: string): string | null => assetSources.get(assetId) ?? null,
  getDocumentContext: (): Readonly<{ pageId: string | null }> => Object.freeze({ pageId: currentPageId }),
})

const externalEditorExtensions: any[] = []
for (const plugin of window.merdEditorPlugins ?? []) {
  try {
    const direct = Array.isArray(plugin.extensions) ? plugin.extensions : []
    const pluginSdk = Object.freeze({
      ...editorPluginSdkBase,
      pluginId: plugin.pluginId,
      send: (messageType: string, data: unknown = null): void =>
        window.merdPluginApi.send(plugin.pluginId, messageType, data),
    })
    const created = typeof plugin.createExtensions === 'function'
      ? plugin.createExtensions(pluginSdk)
      : []
    if (!Array.isArray(created)) throw new Error('createExtensions must return an array.')
    externalEditorExtensions.push(...direct.filter(Boolean), ...created.filter(Boolean))
  } catch (error) {
    send('error', {
      message: `Editor plug-in '${plugin.pluginId}' could not register its extensions: ${errorMessage(error)}`,
      stack: errorStack(error),
      pluginId: plugin.pluginId,
    })
  }
}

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
if (!editorElement) throw new Error('MERD editor host element was not found.')

let textMetrics: EditorTextMetrics = { wordCount: 0, characterCount: 0 }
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

  // Remove at most one indentation level from the line containing the cursor.
  // This deliberately works inside code blocks as well as ordinary text blocks.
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
  extensions: [
    StarterKit.configure({ heading: { levels: [1, 2, 3] }, codeBlock: false, listItem: false }),
    MerdListItem,
    TextAlign.configure({ types: ['heading', 'paragraph'], alignments: ['left', 'center', 'right', 'justify'] }),
    UniqueID.configure({
      attributeName: 'blockId',
      types: ['paragraph', 'heading', 'bulletList', 'orderedList', 'horizontalRule', 'pluginBlock', ...pluginBlockNodeTypes],
      generateID: () => guid(),
    }),
    MerdBlockAttributes,
    MerdTextStyle,
    MerdHighlight,
    Superscript,
    Subscript,
    PluginBlockNode,
    PluginInlineNode,
    PluginEnvelopeAttributes,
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
    refreshTextMetrics()
    if (!suppressUpdates) {
      send('dirty', { pageId: currentPageId, status: status() })
    }
  },
  onSelectionUpdate: () => send('statusChanged', status()),
  onFocus: () => send('statusChanged', status()),
  onBlur: () => send('statusChanged', status()),
})


function status(): JsonRecord {
  return collectEditorStatus(editor, currentPageId, zoomFactor, textMetrics)
}

function refreshTextMetrics(): void {
  textMetrics = collectTextMetrics(editor)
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
}

function setTheme(payload: JsonRecord): void {
  const root = document.documentElement
  const variables: Record<string, string> = {
    workspace: '--workspace',
    page: '--page-background',
    ink: '--ink',
    muted: '--muted',
    subtle: '--subtle',
    surface: '--surface',
    input: '--input',
    border: '--border',
    strongBorder: '--strong-border',
    selection: '--selection',
    selectionText: '--selection-text',
    accent: '--accent',
    accentSubtle: '--accent-subtle',
    danger: '--danger',
    dangerSubtle: '--danger-subtle',
    link: '--link',
    placeholder: '--placeholder',
    shadow: '--shadow',
  }

  for (const [key, variable] of Object.entries(variables)) {
    const value = payload[key]
    if (typeof value === 'string' && value.trim()) root.style.setProperty(variable, value.trim())
  }
}

function refreshEditorAfterDocumentLoad(): void {
  window.requestAnimationFrame(() => {
    // Native WebView can defer painting nested editable node views after a
    // document swap. Force a browser layout pass, then focus the existing
    // ProseMirror view on the next frame so definition bodies are painted
    // immediately instead of waiting for a user click.
    const editorDom = editor.view.dom as HTMLElement
    void editorDom.offsetHeight
    editor.view.focus()

    window.requestAnimationFrame(() => {
      void editorDom.offsetHeight
    })
  })
}

function registerPayloadAssets(payload: JsonRecord): void {
  const assets = (payload.assets ?? {}) as Record<string, unknown>
  for (const [key, value] of Object.entries(assets)) {
    if (typeof value === 'string') installAssetSource(key, value)
  }
}

function clearAssetSources(): void {
  for (const source of assetSources.values()) {
    if (source.startsWith('blob:')) URL.revokeObjectURL(source)
  }
  assetSources.clear()
}

function installAssetSource(assetId: string, source: string): void {
  const match = /^data:([^;,]+);base64,(.*)$/su.exec(source)
  if (!match) {
    replaceAssetSource(assetId, source)
    return
  }
  installEncodedAssetSource(assetId, match[1] ?? 'application/octet-stream', match[2] ?? '')
}

function transferredAssetMediaType(prefix: string): string {
  const match = /^data:([^;,]+);base64,$/u.exec(prefix)
  if (!match) {
    throw new Error('Editor received an invalid asset transfer prefix.')
  }
  return match[1] ?? 'application/octet-stream'
}

function installEncodedAssetSource(assetId: string, mediaType: string, encoded: string): void {
  const binary = atob(encoded)
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index)
  replaceAssetSource(assetId, URL.createObjectURL(new Blob([bytes], { type: mediaType })))
}

function replaceAssetSource(assetId: string, source: string): void {
  const previous = assetSources.get(assetId)
  if (previous?.startsWith('blob:')) URL.revokeObjectURL(previous)
  assetSources.set(assetId, source)
}

function requiredTransferString(payload: JsonRecord, name: string): string {
  const value = payload[name]
  if (typeof value !== 'string' || !value.trim()) throw new Error(`Editor transfer is missing ${name}.`)
  return value
}

function beginDocumentTransfer(payload: JsonRecord): void {
  const transferId = requiredTransferString(payload, 'transferId')
  pendingDocumentTransfers.clear()
  pendingDocumentTransfers.begin(transferId, null)
  pendingAssetTransfers.clear()
  clearAssetSources()
}

function appendDocumentChunk(payload: JsonRecord): void {
  const transferId = requiredTransferString(payload, 'transferId')
  const chunk = typeof payload.chunk === 'string' ? payload.chunk : null
  if (chunk === null) {
    throw new Error('Editor received an invalid document transfer chunk.')
  }
  pendingDocumentTransfers.append(transferId, chunk)
}

function commitDocumentTransfer(payload: JsonRecord): void {
  const transferId = requiredTransferString(payload, 'transferId')
  const transfer = pendingDocumentTransfers.commit(transferId)
  const parsed = JSON.parse(transfer.text) as unknown
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    throw new Error('Editor received an invalid document payload.')
  }
  setDocument(parsed as JsonRecord)
}

function beginAssetTransfer(payload: JsonRecord): void {
  const transferId = requiredTransferString(payload, 'transferId')
  const assetId = requiredTransferString(payload, 'assetId')
  const prefix = typeof payload.prefix === 'string' ? payload.prefix : ''
  pendingAssetTransfers.begin(transferId, { assetId, mediaType: transferredAssetMediaType(prefix) })
}

function appendAssetChunk(payload: JsonRecord): void {
  const transferId = requiredTransferString(payload, 'transferId')
  const chunk = typeof payload.chunk === 'string' ? payload.chunk : null
  if (chunk === null) throw new Error('Editor received an invalid asset transfer chunk.')
  pendingAssetTransfers.appendBase64(transferId, chunk)
}

function commitAssetTransfer(payload: JsonRecord): void {
  const transferId = requiredTransferString(payload, 'transferId')
  const transfer = pendingAssetTransfers.commit(transferId)
  replaceAssetSource(
    transfer.metadata.assetId,
    URL.createObjectURL(new Blob([...transfer.chunks], { type: transfer.metadata.mediaType })),
  )
}

function setDocument(payload: JsonRecord): void {
  currentPageId = typeof payload.pageId === 'string' ? payload.pageId : null
  currentGeneration = Number.isSafeInteger(payload.generation) && Number(payload.generation) >= 0
    ? Number(payload.generation)
    : 0
  currentRevision = Number.isSafeInteger(payload.revision) && Number(payload.revision) >= 0
    ? Number(payload.revision)
    : 0
  registerPayloadAssets(payload)
  setPage(payload)
  suppressUpdates = true
  try {
    editor.commands.setContent((payload.document ?? { type: 'doc', content: [{ type: 'paragraph' }] }) as any, { emitUpdate: false })
  } finally {
    suppressUpdates = false
  }
  refreshTextMetrics()
  refreshEditorAfterDocumentLoad()
  send('statusChanged', status())
  window.dispatchEvent(new CustomEvent('merd:document-loaded', { detail: { pageId: currentPageId } }))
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

function execute(command: string, argument: unknown): void {
  let chain = editor.chain().focus()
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
        .then(text => editor.chain().focus().insertContent(text).run())
        .catch(error => send('error', { message: `Paste failed: ${error instanceof Error ? error.message : String(error)}` }))
      break
    case 'setParagraphRole': setParagraphRole(String(argument ?? 'Normal')); break
  }
  send('statusChanged', status())
}

function setParagraphRole(displayRole: string): void {
  const normalized = displayRole.toLowerCase().replaceAll(' ', '')
  if (normalized === 'title' || normalized.startsWith('heading')) {
    const level = normalized === 'heading2' ? 2 : normalized === 'heading3' ? 3 : 1
    const role = normalized === 'title' ? 'title' : `heading${level}`
    editor.chain().focus().setHeading({ level: level as 1 | 2 | 3 }).updateAttributes('heading', { role }).run()
  } else {
    const role = normalized === 'quote' || normalized === 'caption' ? normalized : 'normal'
    editor.chain().focus().setParagraph().updateAttributes('paragraph', { role }).run()
  }
}

function receive(message: Envelope): void {
  lastInboundMessage = message
  try {
    if (message.version !== undefined && message.version !== protocolVersion) {
      throw new Error(`Unsupported MERD editor protocol version: ${message.version}`)
    }
    const payload = message.payload ?? {}
    switch (message.type) {
      case 'loadDocument': setDocument(payload); break
      case 'applyIncrementalUpdate': applyIncrementalUpdate(payload); break
      case 'beginDocumentTransfer': beginDocumentTransfer(payload); break
      case 'appendDocumentChunk': appendDocumentChunk(payload); break
      case 'commitDocumentTransfer': commitDocumentTransfer(payload); break
      case 'beginAssetTransfer': beginAssetTransfer(payload); break
      case 'appendAssetChunk': appendAssetChunk(payload); break
      case 'commitAssetTransfer': commitAssetTransfer(payload); break
      case 'clear':
        currentPageId = null
        pendingDocumentTransfers.clear()
        pendingAssetTransfers.clear()
        clearAssetSources()
        suppressUpdates = true
        try {
          editor.commands.setContent({ type: 'doc', content: [{ type: 'paragraph', attrs: { blockId: guid(), role: 'normal' } }] }, { emitUpdate: false })
        } finally {
          suppressUpdates = false
        }
        refreshTextMetrics()
        send('statusChanged', status())
        break
      case 'executeCommand': execute(String(payload.command ?? ''), payload.argument); break
      case 'setTheme': setTheme(payload); break
      case 'setZoom':
        zoomFactor = Math.max(.25, Math.min(2, safeNumber(payload.zoomFactor, 1)))
        document.documentElement.style.setProperty('--zoom', String(zoomFactor))
        send('statusChanged', status())
        break
      case 'focus': editor.commands.focus(); break
      case 'insertContent':
        registerPayloadAssets(payload)
        if (payload.placement === 'topLevelAfterSelection') {
          insertAtTopLevelAfterSelection(payload.node)
        } else {
          editor.chain().focus().insertContent(payload.node as any).run()
        }
        break
      case 'pluginMessage':
        if (!targetsCurrentEditor(payload, { pageId: currentPageId, generation: currentGeneration })) {
          throw new Error('The plug-in message targets a stale editor page or generation.')
        }
        window.dispatchEvent(new CustomEvent('merd:plugin-message', { detail: payload }))
        break
      case 'requestSnapshot':
        window.dispatchEvent(new CustomEvent('merd:snapshot-requested', { detail: { pageId: currentPageId } }))
        sendSnapshot({ pageId: currentPageId, document: editor.getJSON() as unknown as JsonRecord, status: status(), requestId: payload.requestId ?? null })
        break
    }
    acknowledge(message, true)
  } catch (error) {
    acknowledge(message, false, error instanceof Error ? error.message : String(error))
    send('error', {
      kind: 'message',
      message: error instanceof Error ? error.message : String(error),
      stack: error instanceof Error ? error.stack ?? '' : '',
      pageId: currentPageId,
      generation: currentGeneration,
      messageId: message.messageId ?? null,
      messageType: message.type,
    })
  }
}

window.merdHost = { receive }
for (const bootstrapError of window.__merdPluginBootstrapErrors ?? []) {
  const file = bootstrapError.filename ?? ''
  const pluginFile = file.split('/plugins/').pop() ?? file
  send('error', {
    kind: 'plugin-bootstrap',
    message: `Editor plug-in failed to initialize: ${bootstrapError.message ?? 'Unknown error'}`,
    stack: `${pluginFile}:${bootstrapError.line ?? 0}:${bootstrapError.column ?? 0}`,
    pluginId: pluginFile.replace(/\.(?:js|css)$/u, ''),
  })
}
window.__merdPluginBootstrapErrors = []
window.addEventListener('error', event => {
  if (event.target !== window) return
  const location = event.filename
    ? ` (${event.filename}:${event.lineno}:${event.colno})`
    : ''
  const pluginFile = event.filename?.includes('/plugins/')
    ? event.filename.split('/plugins/').pop() ?? ''
    : ''
  send('error', {
    kind: 'runtime',
    message: `${event.message || 'JavaScript error'}${location}`,
    stack: event.error?.stack ?? '',
    pluginId: pluginFile ? pluginFile.replace(/\.(?:js|css)$/u, '') : null,
    source: event.filename || null,
    line: event.lineno || null,
    column: event.colno || null,
    pageId: currentPageId,
    generation: currentGeneration,
    lastMessageType: lastInboundMessage?.type ?? null,
    lastMessageId: lastInboundMessage?.messageId ?? null,
  })
})
window.addEventListener('unhandledrejection', event => reportEditorError('Unhandled promise rejection', event.reason))
send('ready', { version: __MERD_VERSION__, protocolVersion })
send('statusChanged', status())
