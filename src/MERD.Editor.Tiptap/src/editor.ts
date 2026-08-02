import { Editor, Extension, Mark, Node as TiptapNode, mergeAttributes, nodeInputRule } from '@tiptap/core'
import { StarterKit } from '@tiptap/starter-kit'
import TextAlign from '@tiptap/extension-text-align'
import { UniqueID } from '@tiptap/extension-unique-id'
import type { Node as ProseMirrorNode } from '@tiptap/pm/model'
import { NodeSelection, Plugin, PluginKey, TextSelection } from '@tiptap/pm/state'
import { Decoration, DecorationSet } from '@tiptap/pm/view'
import katex from 'katex'
import 'katex/dist/katex.min.css'
import './styles.css'

type JsonRecord = Record<string, unknown>
type Envelope = { type: string; payload?: JsonRecord | null; version?: number }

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
    __merdPluginBootstrapErrors?: Array<{ message?: string; filename?: string; line?: number; column?: number }>
    __merdQueuedPluginMessages?: Array<{ pluginId: string; messageType: string; data?: unknown }>
    merdPluginApi: {
      send: (pluginId: string, messageType: string, data?: unknown) => void
    }
  }
}

declare const __MERD_VERSION__: string

const protocolVersion = 3
const assetSources = new Map<string, string>()
let suppressUpdates = false
let zoomFactor = 1
let currentPageId: string | null = null
type DictionaryEntry = { blockId: string; term: string }
type DictionaryMatcher = { expression: RegExp }

let dictionaryEntries: DictionaryEntry[] = []
let dictionaryEntriesByKey = new Map<string, DictionaryEntry>()
let dictionaryMatchers: DictionaryMatcher[] = []

function guid(): string {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID()
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, character => {
    const random = Math.random() * 16 | 0
    const value = character === 'x' ? random : (random & 0x3) | 0x8
    return value.toString(16)
  })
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

window.merdPluginApi = {
  send(pluginId: string, messageType: string, data: unknown = null): void {
    if (!pluginId.trim() || !messageType.trim()) throw new Error('Plug-in messages require pluginId and messageType.')
    send('pluginMessage', { pluginId, messageType, data } as JsonRecord)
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
    message: `${context}: ${errorMessage(error)}`,
    stack: errorStack(error),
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
        types: ['paragraph', 'heading', 'bulletList', 'orderedList', 'codeBlock'],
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

function createCodeBlockView(props: any) {
  let currentNode = props.node

  const wrapper = document.createElement('div')
  wrapper.className = 'merd-code-block'

  const body = document.createElement('div')
  body.className = 'merd-code-block-body'

  const gutter = document.createElement('div')
  gutter.className = 'merd-code-block-gutter'
  gutter.setAttribute('aria-hidden', 'true')

  const pre = document.createElement('pre')
  pre.className = 'merd-code-block-editor'

  const code = document.createElement('code')
  code.className = 'merd-code-block-content'

  pre.append(code)
  body.append(gutter, pre)
  wrapper.append(body)

  const renderLineNumbers = () => {
    const lineCount = Math.max(1, String(currentNode.textContent ?? '').replace(/\r\n?/gu, '\n').split('\n').length)
    gutter.replaceChildren()
    for (let index = 1; index <= lineCount; index += 1) {
      const line = document.createElement('div')
      line.className = 'merd-code-block-line-number'
      line.textContent = String(index)
      gutter.append(line)
    }
  }

  renderLineNumbers()

  return {
    dom: wrapper,
    contentDOM: code,
    update(node: any) {
      if (node.type.name !== 'codeBlock') return false
      currentNode = node
      renderLineNumbers()
      return true
    },
    selectNode() { wrapper.classList.add('is-selected') },
    deselectNode() { wrapper.classList.remove('is-selected') },
    stopEvent: (event: Event) => gutter.contains(event.target as Node),
    ignoreMutation: (mutation: { target: Node }) => gutter.contains(mutation.target),
  }
}

const MerdCodeBlock = TiptapNode.create({
  name: 'codeBlock',
  group: 'block',
  content: 'text*',
  marks: '',
  code: true,
  defining: true,
  addAttributes() {
    return {
      language: {
        default: null,
        parseHTML: (element: HTMLElement) => element.getAttribute('data-language'),
        renderHTML: (attributes: Record<string, unknown>) => attributes.language
          ? { 'data-language': String(attributes.language) }
          : {},
      },
    }
  },
  parseHTML: () => [{ tag: 'pre' }],
  renderHTML({ HTMLAttributes }) {
    return ['pre', mergeAttributes(HTMLAttributes, { 'data-role': 'code', 'data-merd-code-block': 'true' }), ['code', 0]]
  },
  addNodeView() { return createCodeBlockView },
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

const pluginEnvelopeNodeTypes = Array.from(new Set(window.__merdPluginNodeTypes ?? []))
  .filter(type => typeof type === 'string' && type.trim().length > 0)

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
  getAssetSource: (assetId: string): string | null => assetSources.get(assetId) ?? null,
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

function createImageView(props: any) {
  let currentNode = props.node
  const figure = document.createElement('figure')
  figure.className = 'merd-node merd-image'
  const toolbar = document.createElement('div')
  toolbar.className = 'merd-node-toolbar'
  const image = document.createElement('img')
  image.draggable = false
  const missing = document.createElement('div')
  missing.className = 'missing'
  missing.textContent = 'Image asset is unavailable'
  const caption = document.createElement('figcaption')

  const widthInput = numberInput('W', 20, 190, Number(currentNode.attrs.widthMm ?? 120))
  const heightInput = numberInput('H', 10, 260, Number(currentNode.attrs.heightMm ?? 80))
  const alignment = document.createElement('select')
  alignment.setAttribute('aria-label', 'Image alignment')
  alignment.title = 'Image alignment'
  for (const value of ['left', 'center', 'right']) {
    const option = document.createElement('option')
    option.value = value
    option.textContent = value.charAt(0).toUpperCase() + value.slice(1)
    alignment.append(option)
  }
  alignment.value = alignValue(currentNode.attrs.align)
  const editCaption = document.createElement('button')
  editCaption.type = 'button'
  editCaption.textContent = 'Caption'
  editCaption.title = 'Edit image caption'
  const remove = document.createElement('button')
  remove.type = 'button'
  remove.textContent = 'Remove'
  remove.className = 'danger'
  remove.title = 'Remove image'
  toolbar.append(widthInput.label, heightInput.label, alignment, editCaption, remove)
  figure.append(toolbar, image, missing, caption)
  figure.addEventListener('pointerdown', event => {
    if (toolbar.contains(event.target as Node)) return
    runNodeAction('Select image', () => selectCurrentNode(props))
  })

  function render() {
    const attrs = currentNode.attrs
    const source = assetSources.get(String(attrs.assetId ?? ''))
    figure.dataset.align = alignValue(attrs.align)
    figure.style.width = alignValue(attrs.align) === 'stretch' ? '100%' : ''
    image.style.width = mm(attrs.widthMm, 120)
    image.style.height = mm(attrs.heightMm, 80)
    image.style.objectFit = attrs.preserveAspectRatio === false ? 'fill' : 'contain'
    image.alt = String(attrs.alt ?? '')
    image.hidden = !source
    missing.hidden = Boolean(source)
    if (source && image.src !== source) image.src = source
    const captionText = String(attrs.caption ?? '')
    caption.textContent = captionText
    caption.hidden = !captionText
    widthInput.input.value = String(safeNumber(attrs.widthMm, 120))
    heightInput.input.value = String(safeNumber(attrs.heightMm, 80))
    alignment.value = alignValue(attrs.align)
  }

  const commitSize = () => updateNodeAttributes(props, {
    widthMm: safeNumber(widthInput.input.value, 120),
    heightMm: safeNumber(heightInput.input.value, 80),
  })
  widthInput.input.addEventListener('change', () => runNodeAction('Resize image', commitSize))
  heightInput.input.addEventListener('change', () => runNodeAction('Resize image', commitSize))
  alignment.addEventListener('change', () => runNodeAction(
    'Reposition image',
    () => updateNodeAttributes(props, { align: alignment.value }),
  ))
  editCaption.addEventListener('click', () => runNodeAction('Edit image caption', () => {
    const value = prompt('Image caption:', String(currentNode.attrs.caption ?? ''))
    if (value !== null) updateNodeAttributes(props, { caption: value })
  }))
  remove.addEventListener('click', () => runNodeAction('Remove image', () => deleteCurrentNode(props)))
  render()

  return {
    dom: figure,
    update(node: any) {
      if (node.type.name !== 'merdImage') return false
      currentNode = node
      render()
      return true
    },
    selectNode() { figure.classList.add('is-selected') },
    deselectNode() { figure.classList.remove('is-selected') },
    stopEvent: (event: Event) => toolbar.contains(event.target as Node),
  }
}

const MerdImage = TiptapNode.create({
  name: 'merdImage',
  group: 'block',
  atom: true,
  draggable: true,
  selectable: true,
  addAttributes() {
    return {
      assetId: { default: null }, widthMm: { default: 120 }, heightMm: { default: 80 },
      align: { default: 'center' }, alt: { default: '' }, caption: { default: null }, preserveAspectRatio: { default: true },
    }
  },
  parseHTML: () => [{ tag: 'figure[data-merd-image]' }],
  renderHTML({ HTMLAttributes }) {
    return ['figure', mergeAttributes(HTMLAttributes, { 'data-merd-image': 'true' }), ['span', {}, 'Image']]
  },
  addNodeView() { return createImageView },
})

function createInlineMathView(props: any) {
  let currentNode = props.node
  const wrapper = document.createElement('span')
  wrapper.className = 'merd-inline-math'
  wrapper.setAttribute('contenteditable', 'false')
  wrapper.title = 'Double-click to edit inline formula'

  function editFormula() {
    const value = prompt('Inline LaTeX:', String(currentNode.attrs.latex ?? ''))
    if (value !== null && value.trim()) updateNodeAttributes(props, { latex: value.trim() })
  }

  function render() {
    const selected = wrapper.classList.contains('is-selected')
    wrapper.className = 'merd-inline-math'
    if (selected) wrapper.classList.add('is-selected')
    wrapper.title = 'Double-click to edit inline formula'
    wrapper.replaceChildren()
    try {
      katex.render(String(currentNode.attrs.latex ?? ''), wrapper, {
        displayMode: false,
        throwOnError: true,
        strict: 'warn',
      })
    } catch (error) {
      wrapper.classList.add('merd-inline-math-error')
      wrapper.textContent = String(currentNode.attrs.latex ?? '') || 'Invalid formula'
      wrapper.title = error instanceof Error ? error.message : String(error)
    }
  }

  wrapper.addEventListener('pointerdown', event => {
    event.stopPropagation()
    runNodeAction('Select inline formula', () => selectCurrentNode(props))
  })
  wrapper.addEventListener('dblclick', event => {
    event.preventDefault()
    event.stopPropagation()
    runNodeAction('Edit inline formula', editFormula)
  })
  render()

  return {
    dom: wrapper,
    update(node: any) {
      if (node.type.name !== 'inlineMath') return false
      currentNode = node
      render()
      return true
    },
    selectNode() { wrapper.classList.add('is-selected') },
    deselectNode() { wrapper.classList.remove('is-selected') },
    ignoreMutation: () => true,
  }
}

const InlineMath = TiptapNode.create({
  name: 'inlineMath',
  group: 'inline',
  inline: true,
  atom: true,
  selectable: true,
  addAttributes() {
    return {
      latex: {
        default: '',
        parseHTML: (element: HTMLElement) => element.getAttribute('data-latex') ?? '',
        renderHTML: (attributes: Record<string, unknown>) => ({ 'data-latex': String(attributes.latex ?? '') }),
      },
    }
  },
  parseHTML: () => [{ tag: 'span[data-merd-inline-math]' }],
  renderHTML({ HTMLAttributes }) {
    return ['span', mergeAttributes(HTMLAttributes, {
      'data-merd-inline-math': 'true',
      'contenteditable': 'false',
    })]
  },
  addNodeView() { return createInlineMathView },
})

function createMathView(props: any) {
  let currentNode = props.node
  const wrapper = document.createElement('div')
  wrapper.className = 'merd-node merd-math'
  const toolbar = document.createElement('div')
  toolbar.className = 'merd-node-toolbar'
  const edit = document.createElement('button')
  edit.type = 'button'
  edit.textContent = 'Edit formula'
  edit.title = 'Edit LaTeX formula'
  const remove = document.createElement('button')
  remove.type = 'button'
  remove.textContent = 'Remove'
  remove.className = 'danger'
  remove.title = 'Remove formula'
  const output = document.createElement('div')
  output.className = 'merd-math-output'
  toolbar.append(edit, remove)
  wrapper.append(toolbar, output)
  wrapper.addEventListener('pointerdown', event => {
    if (toolbar.contains(event.target as Node)) return
    runNodeAction('Select formula', () => selectCurrentNode(props))
  })

  function editFormula() {
    const value = prompt('LaTeX formula:', String(currentNode.attrs.latex ?? ''))
    if (value !== null) updateNodeAttributes(props, { latex: value })
  }

  function render() {
    output.className = 'merd-math-output'
    try {
      katex.render(String(currentNode.attrs.latex ?? ''), output, {
        displayMode: currentNode.attrs.displayMode !== false,
        throwOnError: true,
        strict: 'warn',
      })
    } catch (error) {
      output.className = 'merd-math-output merd-math-error'
      output.textContent = `Invalid LaTeX
${String(currentNode.attrs.latex ?? '')}

${error instanceof Error ? error.message : String(error)}`
    }
  }

  edit.addEventListener('click', () => runNodeAction('Edit formula', editFormula))
  remove.addEventListener('click', () => runNodeAction('Remove formula', () => deleteCurrentNode(props)))
  output.addEventListener('dblclick', () => runNodeAction('Edit formula', editFormula))
  render()
  return {
    dom: wrapper,
    update(node: any) {
      if (node.type.name !== 'mathBlock') return false
      currentNode = node
      render()
      return true
    },
    selectNode() { wrapper.classList.add('is-selected') },
    deselectNode() { wrapper.classList.remove('is-selected') },
    stopEvent: (event: Event) => toolbar.contains(event.target as Node),
  }
}

const MathBlock = TiptapNode.create({
  name: 'mathBlock',
  group: 'block',
  atom: true,
  selectable: true,
  draggable: true,
  addAttributes() {
    return { latex: { default: '' }, displayMode: { default: true }, align: { default: 'center' } }
  },
  parseHTML: () => [{ tag: 'div[data-merd-math]' }],
  renderHTML({ HTMLAttributes }) { return ['div', mergeAttributes(HTMLAttributes, { 'data-merd-math': 'true' })] },
  addNodeView() { return createMathView },
  addInputRules() {
    return [nodeInputRule({ find: /\$\$([^$]+)\$\$$/, type: this.type, getAttributes: match => ({ latex: match[1]?.trim() ?? '' }) })]
  },
})

function numberInput(name: string, min: number, max: number, value: number) {
  const label = document.createElement('label')
  label.textContent = `${name} `
  const input = document.createElement('input')
  input.type = 'number'
  input.min = String(min)
  input.max = String(max)
  input.step = '1'
  input.value = String(value)
  label.append(input)
  return { label, input }
}

type Point = { x: number; y: number }
type Stroke = { color: string; thicknessMm: number; points: Point[] }

function createDrawingView(props: any) {
  let currentNode = props.node
  let drawing = false
  let activeStroke: Stroke | null = null
  const wrapper = document.createElement('div')
  wrapper.className = 'merd-node merd-drawing'
  const toolbar = document.createElement('div')
  toolbar.className = 'merd-node-toolbar'
  const colorLabel = document.createElement('label')
  colorLabel.textContent = 'Pen '
  const color = document.createElement('input')
  color.type = 'color'
  color.value = '#111111'
  color.title = 'Pen color'
  color.setAttribute('aria-label', 'Pen color')
  colorLabel.append(color)
  const thickness = numberInput('Stroke', 0.2, 8, 0.7)
  thickness.input.step = '0.1'
  const width = numberInput('W', 40, 190, Number(currentNode.attrs.widthMm ?? 150))
  const height = numberInput('H', 25, 260, Number(currentNode.attrs.heightMm ?? 85))
  const clear = document.createElement('button')
  clear.type = 'button'
  clear.textContent = 'Clear'
  clear.title = 'Clear drawing'
  const remove = document.createElement('button')
  remove.type = 'button'
  remove.textContent = 'Remove'
  remove.className = 'danger'
  remove.title = 'Remove drawing'
  const canvas = document.createElement('canvas')
  toolbar.append(colorLabel, thickness.label, width.label, height.label, clear, remove)
  wrapper.append(toolbar, canvas)
  wrapper.addEventListener('pointerdown', event => {
    if (toolbar.contains(event.target as Node)) return
    runNodeAction('Select canvas', () => selectCurrentNode(props))
  })

  function strokes(): Stroke[] {
    const value = currentNode.attrs.strokes
    if (!Array.isArray(value)) return []

    return value.map((candidate: unknown) => {
      const stroke = candidate && typeof candidate === 'object' ? candidate as Record<string, unknown> : {}
      const points = Array.isArray(stroke.points)
        ? stroke.points.map((candidatePoint: unknown) => {
            const point = candidatePoint && typeof candidatePoint === 'object'
              ? candidatePoint as Record<string, unknown>
              : {}
            return {
              x: Math.max(0, Math.min(1, safeNumberOrZero(point.x))),
              y: Math.max(0, Math.min(1, safeNumberOrZero(point.y))),
            }
          })
        : []

      return {
        color: typeof stroke.color === 'string' ? stroke.color : '#111111',
        thicknessMm: safeNumber(stroke.thicknessMm, 0.7),
        points,
      }
    })
  }

  function resizeAndDraw() {
    const widthMm = safeNumber(currentNode.attrs.widthMm, 150)
    const heightMm = safeNumber(currentNode.attrs.heightMm, 85)
    const cssWidth = Math.max(150, Math.round(widthMm * 3.7795275591))
    const cssHeight = Math.max(95, Math.round(heightMm * 3.7795275591))
    const ratio = Math.max(1, Math.min(2, window.devicePixelRatio || 1))
    canvas.style.width = `${cssWidth}px`
    canvas.style.height = `${cssHeight}px`
    canvas.width = Math.round(cssWidth * ratio)
    canvas.height = Math.round(cssHeight * ratio)
    const context = canvas.getContext('2d')
    if (!context) return
    context.setTransform(ratio, 0, 0, ratio, 0, 0)
    context.fillStyle = String(currentNode.attrs.background ?? '#ffffff')
    context.fillRect(0, 0, cssWidth, cssHeight)
    context.lineCap = 'round'
    context.lineJoin = 'round'
    for (const stroke of strokes()) drawStroke(context, stroke, cssWidth, cssHeight)
    width.input.value = String(widthMm)
    height.input.value = String(heightMm)
  }

  function drawStroke(context: CanvasRenderingContext2D, stroke: Stroke, widthPx: number, heightPx: number) {
    if (!stroke.points.length) return
    context.beginPath()
    context.strokeStyle = stroke.color || '#111111'
    context.lineWidth = Math.max(0.5, safeNumber(stroke.thicknessMm, 0.7) * 3.7795275591)
    context.moveTo(stroke.points[0]!.x * widthPx, stroke.points[0]!.y * heightPx)
    for (const point of stroke.points.slice(1)) context.lineTo(point.x * widthPx, point.y * heightPx)
    context.stroke()
  }

  function pointFromEvent(event: PointerEvent): Point {
    const rect = canvas.getBoundingClientRect()
    return {
      x: Math.max(0, Math.min(1, (event.clientX - rect.left) / rect.width)),
      y: Math.max(0, Math.min(1, (event.clientY - rect.top) / rect.height)),
    }
  }

  canvas.addEventListener('pointerdown', event => runNodeAction('Start drawing stroke', () => {
    event.preventDefault()
    canvas.setPointerCapture(event.pointerId)
    drawing = true
    activeStroke = {
      color: color.value,
      thicknessMm: safeNumber(thickness.input.value, 0.7),
      points: [pointFromEvent(event)],
    }
  }))
  canvas.addEventListener('pointermove', event => runNodeAction('Draw stroke', () => {
    if (!drawing || !activeStroke) return
    activeStroke.points.push(pointFromEvent(event))
    const context = canvas.getContext('2d')
    if (context) {
      const rect = canvas.getBoundingClientRect()
      resizeAndDraw()
      drawStroke(context, activeStroke, rect.width, rect.height)
    }
  }))
  const finish = () => runNodeAction('Commit drawing stroke', () => {
    if (!drawing || !activeStroke) return
    drawing = false
    const next = strokes()
    next.push(activeStroke)
    activeStroke = null
    updateNodeAttributes(props, { strokes: next })
  })
  canvas.addEventListener('pointerup', finish)
  canvas.addEventListener('pointercancel', finish)
  const commitSize = () => updateNodeAttributes(props, {
    widthMm: safeNumber(width.input.value, 150),
    heightMm: safeNumber(height.input.value, 85),
  })
  width.input.addEventListener('change', () => runNodeAction('Resize drawing', commitSize))
  height.input.addEventListener('change', () => runNodeAction('Resize drawing', commitSize))
  clear.addEventListener('click', () => runNodeAction(
    'Clear drawing',
    () => updateNodeAttributes(props, { strokes: [] }),
  ))
  remove.addEventListener('click', () => runNodeAction('Remove drawing', () => deleteCurrentNode(props)))
  resizeAndDraw()

  return {
    dom: wrapper,
    update(node: any) {
      if (node.type.name !== 'drawingBlock') return false
      currentNode = node
      resizeAndDraw()
      return true
    },
    selectNode() { wrapper.classList.add('is-selected') },
    deselectNode() { wrapper.classList.remove('is-selected') },
    stopEvent: (event: Event) => wrapper.contains(event.target as Node),
  }
}

const DrawingBlock = TiptapNode.create({
  name: 'drawingBlock',
  group: 'block',
  atom: true,
  selectable: true,
  draggable: true,
  addAttributes() {
    return {
      widthMm: { default: 150 }, heightMm: { default: 85 }, align: { default: 'center' },
      background: { default: '#ffffff' }, strokes: { default: [] },
    }
  },
  parseHTML: () => [{ tag: 'div[data-merd-drawing]' }],
  renderHTML({ HTMLAttributes }) { return ['div', mergeAttributes(HTMLAttributes, { 'data-merd-drawing': 'true' })] },
  addNodeView() { return createDrawingView },
})


function createDefinitionView(props: any) {
  let currentNode = props.node
  const wrapper = document.createElement('section')
  wrapper.className = 'merd-definition'
  wrapper.dataset.merdDefinition = 'true'

  const header = document.createElement('header')
  header.className = 'merd-definition-header'
  header.contentEditable = 'false'

  const title = document.createElement('strong')
  title.className = 'merd-definition-title'

  const actions = document.createElement('span')
  actions.className = 'merd-definition-actions'

  const rename = document.createElement('button')
  rename.type = 'button'
  rename.textContent = 'Rename'
  rename.title = 'Rename dictionary entry'

  const remove = document.createElement('button')
  remove.type = 'button'
  remove.textContent = 'Remove'
  remove.className = 'danger'
  remove.title = 'Remove dictionary entry'

  const content = document.createElement('div')
  content.className = 'merd-definition-body'

  actions.append(rename, remove)
  header.append(title, actions)
  wrapper.append(header, content)

  function renameDefinition() {
    const value = prompt('Dictionary term:', String(currentNode.attrs.term ?? ''))
    const term = value?.trim().replace(/\s+/gu, ' ')
    if (!term) return
    if (term.length > 160) {
      window.alert('Dictionary terms can contain at most 160 characters.')
      return
    }

    const currentId = String(currentNode.attrs.blockId ?? '')
    const normalized = normalizeDictionaryKey(term)
    let duplicate = dictionaryEntries.some(entry =>
      entry.blockId !== currentId &&
      normalizeDictionaryKey(entry.term) === normalized)
    if (!duplicate) {
      props.editor.state.doc.descendants((node: any) => {
        if (node.type.name !== 'definitionBlock') return !duplicate
        const blockId = String(node.attrs.blockId ?? '')
        const candidate = normalizeDictionaryKey(String(node.attrs.term ?? '').trim().replace(/\s+/gu, ' '))
        if (blockId !== currentId && candidate === normalized) duplicate = true
        return !duplicate
      })
    }
    if (duplicate) {
      window.alert(`The dictionary already contains “${term}”.`)
      return
    }

    updateNodeAttributes(props, { term })
  }

  function render() {
    const term = String(currentNode.attrs.term ?? '').trim()
    title.textContent = term || 'Definition'
    wrapper.dataset.term = term || 'Definition'
  }

  rename.addEventListener('click', () => runNodeAction('Rename dictionary entry', renameDefinition))
  title.addEventListener('dblclick', () => runNodeAction('Rename dictionary entry', renameDefinition))
  remove.addEventListener('click', () => runNodeAction('Remove dictionary entry', () => deleteCurrentNode(props)))
  render()

  return {
    dom: wrapper,
    contentDOM: content,
    update(node: any) {
      if (node.type.name !== 'definitionBlock') return false
      currentNode = node
      render()
      return true
    },
    selectNode() { wrapper.classList.add('is-selected') },
    deselectNode() { wrapper.classList.remove('is-selected') },
    stopEvent: (event: Event) => header.contains(event.target as Node),
    ignoreMutation: (mutation: any) => header.contains(mutation.target),
  }
}

const DefinitionBlock = TiptapNode.create({
  name: 'definitionBlock',
  group: 'block',
  content: 'block+',
  defining: true,
  isolating: true,
  selectable: true,
  addAttributes() {
    return {
      term: {
        default: 'Definition',
        parseHTML: (element: HTMLElement) => element.getAttribute('data-term') ?? 'Definition',
        renderHTML: (attributes: Record<string, unknown>) => ({ 'data-term': String(attributes.term ?? 'Definition') }),
      },
    }
  },
  parseHTML: () => [{ tag: 'section[data-merd-definition]' }],
  renderHTML({ HTMLAttributes }: any) {
    return ['section', mergeAttributes(HTMLAttributes, { 'data-merd-definition': 'true' }), 0]
  },
  addNodeView() { return createDefinitionView },
})


const dictionaryPluginKey = new PluginKey<DecorationSet>('merdDictionaryReferences')

type TextSegment = {
  textStart: number
  textEnd: number
  documentStart: number
}

function containingDefinitionId(doc: ProseMirrorNode, position: number): string | null {
  const safePosition = Math.max(0, Math.min(position + 1, doc.content.size))
  const resolved = doc.resolve(safePosition)
  for (let depth = resolved.depth; depth > 0; depth -= 1) {
    const node = resolved.node(depth)
    if (node.type.name === 'definitionBlock') return String(node.attrs.blockId ?? '') || null
  }
  return null
}

function mapTextOffset(segments: TextSegment[], offset: number, end: boolean): number | null {
  for (let index = 0; index < segments.length; index += 1) {
    const segment = segments[index]!
    const isLast = index === segments.length - 1
    if (offset >= segment.textStart && (offset < segment.textEnd || (isLast && offset === segment.textEnd))) {
      return segment.documentStart + Math.max(0, Math.min(offset - segment.textStart, segment.textEnd - segment.textStart))
    }
    if (end && offset === segment.textStart && index > 0) {
      const previous = segments[index - 1]!
      return previous.documentStart + (previous.textEnd - previous.textStart)
    }
  }
  return null
}

function normalizeDictionaryKey(value: string): string {
  return value.trim().replace(/\s+/gu, ' ').normalize('NFKC').toUpperCase()
}

function escapeRegularExpression(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

function dictionaryTermPattern(value: string): string {
  return value.trim().split(/\s+/u).map(escapeRegularExpression).join('\\s+')
}

function compileDictionaryMatchers(entries: DictionaryEntry[]): void {
  dictionaryEntries = entries
  dictionaryEntriesByKey = new Map(entries.map(entry => [normalizeDictionaryKey(entry.term), entry]))
  dictionaryMatchers = []

  const alternatives = entries
    .filter(entry => entry.blockId && entry.term.trim())
    .sort((left, right) => right.term.length - left.term.length)
    .map(entry => dictionaryTermPattern(entry.term))

  // Split very large dictionaries so a single regular expression never becomes
  // expensive to compile or exceeds a browser engine's practical pattern size.
  const maxAlternatives = 200
  const maxPatternLength = 12_000
  let chunk: string[] = []
  let chunkLength = 0

  const flush = (): void => {
    if (chunk.length === 0) return
    dictionaryMatchers.push({ expression: new RegExp(`(?<![\\p{L}\\p{N}_])(?:${chunk.join('|')})(?![\\p{L}\\p{N}_])`, 'giu') })
    chunk = []
    chunkLength = 0
  }

  for (const alternative of alternatives) {
    const addedLength = alternative.length + (chunk.length === 0 ? 0 : 1)
    if (chunk.length >= maxAlternatives || (chunk.length > 0 && chunkLength + addedLength > maxPatternLength)) {
      flush()
    }
    chunk.push(alternative)
    chunkLength += addedLength
  }
  flush()
}

function buildDictionaryDecorations(doc: ProseMirrorNode): DecorationSet {
  if (dictionaryMatchers.length === 0) return DecorationSet.empty

  const decorations: Decoration[] = []

  doc.descendants((node, position) => {
    if (!node.isTextblock) return true

    const containingDefinition = containingDefinitionId(doc, position)
    let text = ''
    const segments: TextSegment[] = []
    node.descendants((child, relativePosition) => {
      if (child.isText && child.text) {
        const start = text.length
        text += child.text
        segments.push({
          textStart: start,
          textEnd: text.length,
          documentStart: position + 1 + relativePosition,
        })
      } else if (child.type.name === 'hardBreak') {
        text += '\n'
      }
      return true
    })

    if (!text || segments.length === 0) return false

    const candidates: Array<{ start: number; end: number; entry: DictionaryEntry }> = []
    for (const matcher of dictionaryMatchers) {
      matcher.expression.lastIndex = 0
      let match: RegExpExecArray | null
      while ((match = matcher.expression.exec(text)) !== null) {
        const start = match.index
        const end = start + match[0].length
        const entry = dictionaryEntriesByKey.get(normalizeDictionaryKey(match[0]))
        if (entry && entry.blockId !== containingDefinition) candidates.push({ start, end, entry })
      }
    }

    candidates.sort((left, right) => left.start - right.start || (right.end - right.start) - (left.end - left.start))
    let occupiedUntil = -1
    for (const candidate of candidates) {
      if (candidate.start < occupiedUntil) continue

      const from = mapTextOffset(segments, candidate.start, false)
      const to = mapTextOffset(segments, candidate.end, true)
      if (from === null || to === null || to <= from) continue

      occupiedUntil = candidate.end
      decorations.push(Decoration.inline(from, to, {
        class: 'dictionary-reference',
        'data-dictionary-entry-id': candidate.entry.blockId,
        title: `Open dictionary entry: ${candidate.entry.term}`,
      }))
    }

    return false
  })

  return DecorationSet.create(doc, decorations)
}

type DictionaryDecorationMeta = {
  entries?: DictionaryEntry[]
  decorations?: DecorationSet
}

const DictionaryReferences = Extension.create({
  name: 'dictionaryReferences',
  addProseMirrorPlugins() {
    return [new Plugin<DecorationSet>({
      key: dictionaryPluginKey,
      state: {
        init: (_, state) => buildDictionaryDecorations(state.doc),
        apply: (transaction, current) => {
          const meta = transaction.getMeta(dictionaryPluginKey) as DictionaryDecorationMeta | undefined
          if (meta?.entries) {
            compileDictionaryMatchers(meta.entries)
            return buildDictionaryDecorations(transaction.doc)
          }
          if (meta?.decorations) return meta.decorations

          // Keep the existing decorations aligned while the user is typing. A
          // single full rebuild is scheduled after the burst of edits instead
          // of rescanning the whole page on every keystroke.
          return transaction.docChanged
            ? current.map(transaction.mapping, transaction.doc)
            : current
        },
      },
      props: {
        decorations: state => dictionaryPluginKey.getState(state),
        handleClick: (_, __, event) => {
          const target = event.target
          if (!(target instanceof Element)) return false
          const reference = target.closest<HTMLElement>('.dictionary-reference')
          const blockId = reference?.dataset.dictionaryEntryId
          if (!blockId) return false
          send('dictionaryEntryActivated', { blockId })
          return true
        },
      },
      view: editorView => {
        let rebuildTimer: number | undefined
        return {
          update(view, previousState) {
            if (view.state.doc.eq(previousState.doc)) return
            if (rebuildTimer !== undefined) window.clearTimeout(rebuildTimer)

            rebuildTimer = window.setTimeout(() => {
              rebuildTimer = undefined
              const documentAtStart = view.state.doc
              const decorations = buildDictionaryDecorations(documentAtStart)
              if (view.state.doc !== documentAtStart) return
              view.dispatch(view.state.tr.setMeta(dictionaryPluginKey, { decorations } satisfies DictionaryDecorationMeta))
            }, 90)
          },
          destroy() {
            if (rebuildTimer !== undefined) window.clearTimeout(rebuildTimer)
          },
        }
      },
    })]
  },
})

function setDictionary(payload: JsonRecord): void {
  const rawEntries = Array.isArray(payload.entries) ? payload.entries : []
  const entries: DictionaryEntry[] = []
  const keys = new Set<string>()
  for (const item of rawEntries) {
    if (!item || typeof item !== 'object') continue
    const candidate = item as JsonRecord
    const blockId = typeof candidate.blockId === 'string' ? candidate.blockId : ''
    const term = typeof candidate.term === 'string' ? candidate.term.trim().replace(/\s+/gu, ' ') : ''
    const key = normalizeDictionaryKey(term)
    if (!blockId || !term || keys.has(key)) continue
    keys.add(key)
    entries.push({ blockId, term })
  }

  editor.view.dispatch(editor.state.tr.setMeta(dictionaryPluginKey, { entries } satisfies DictionaryDecorationMeta))
}

function focusDefinition(blockId: string): void {
  if (!blockId) return
  let position: number | null = null
  editor.state.doc.descendants((node, currentPosition) => {
    if (node.type.name === 'definitionBlock' && String(node.attrs.blockId ?? '') === blockId) {
      position = currentPosition
      return false
    }
    return position === null
  })

  if (position !== null) {
    editor.chain().focus().setNodeSelection(position).scrollIntoView().run()
  }
}

function insertDefinitionAtTopLevel(nodeJson: unknown): void {
  if (!nodeJson || typeof nodeJson !== 'object') return

  const definition = editor.schema.nodeFromJSON(nodeJson as JsonRecord)
  if (definition.type.name !== 'definitionBlock') {
    throw new Error('The requested dictionary entry is not a valid definition block.')
  }

  const { state, view } = editor
  const anchor = state.selection.$from
  const insertionPosition = anchor.depth >= 1 ? anchor.after(1) : anchor.pos
  const transaction = state.tr.insert(insertionPosition, definition)
  const cursorPosition = Math.min(insertionPosition + 1, transaction.doc.content.size)
  transaction.setSelection(TextSelection.near(transaction.doc.resolve(cursorPosition), 1))
  view.dispatch(transaction.scrollIntoView())
  view.focus()
}

const editorElement = document.querySelector<HTMLElement>('#editor')
if (!editorElement) throw new Error('MERD editor host element was not found.')

const editor = new Editor({
  element: editorElement,
  extensions: [
    StarterKit.configure({ heading: { levels: [1, 2, 3] }, codeBlock: false }),
    TextAlign.configure({ types: ['heading', 'paragraph'], alignments: ['left', 'center', 'right', 'justify'] }),
    UniqueID.configure({
      attributeName: 'blockId',
      types: ['paragraph', 'heading', 'bulletList', 'orderedList', 'codeBlock', 'horizontalRule', 'merdImage', 'mathBlock', 'drawingBlock', 'definitionBlock', 'pluginBlock'],
      generateID: () => guid(),
    }),
    MerdBlockAttributes,
    MerdTextStyle,
    MerdHighlight,
    Superscript,
    Subscript,
    MerdCodeBlock,
    MerdImage,
    InlineMath,
    MathBlock,
    DrawingBlock,
    DefinitionBlock,
    PluginBlockNode,
    PluginInlineNode,
    DictionaryReferences,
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
  },
  onUpdate: ({ editor: current }: any) => {
    if (!suppressUpdates) {
      send('dirty', { pageId: currentPageId, status: status() })
      scheduleDictionarySync()
    }
  },
  onSelectionUpdate: () => send('statusChanged', status()),
  onFocus: () => send('statusChanged', status()),
  onBlur: () => send('statusChanged', status()),
})


let dictionarySyncTimer: number | undefined
let lastDictionarySignature: string | null = null

function collectDefinitions(): JsonRecord[] {
  const definitions: JsonRecord[] = []
  editor.state.doc.descendants((node: any) => {
    if (node.type.name !== 'definitionBlock') return true

    const term = String(node.attrs.term ?? '').trim()
    const blockId = String(node.attrs.blockId ?? '').trim()
    if (term && blockId) {
      definitions.push({
        blockId,
        term,
        content: node.textBetween(0, node.content.size, '\n', '\n').trim(),
      })
    }
    return false
  })
  return definitions
}

function sendDictionarySnapshot(force = false): void {
  if (!currentPageId) return
  const definitions = collectDefinitions()
  const signature = JSON.stringify(definitions)
  if (!force && signature === lastDictionarySignature) return

  lastDictionarySignature = signature
  send('dictionaryChanged', {
    pageId: currentPageId,
    definitions,
  })
}

function scheduleDictionarySync(): void {
  if (dictionarySyncTimer !== undefined) window.clearTimeout(dictionarySyncTimer)
  dictionarySyncTimer = window.setTimeout(() => {
    dictionarySyncTimer = undefined
    sendDictionarySnapshot()
  }, 180)
}

function status(): JsonRecord {
  const text = editor.getText({ blockSeparator: '\n' })
  const trimmed = text.trim()
  const words = trimmed ? trimmed.split(/\s+/u).length : 0
  const paragraph = editor.getAttributes('paragraph')
  const heading = editor.getAttributes('heading')
  const codeBlock = editor.getAttributes('codeBlock')
  const textStyle = editor.getAttributes('textStyle')
  const highlight = editor.getAttributes('highlight')
  const isCodeBlock = editor.isActive('codeBlock')
  const isHeading = editor.isActive('heading')
  const activeNode = isCodeBlock ? codeBlock : (isHeading ? heading : paragraph)
  return {
    pageId: currentPageId,
    wordCount: words,
    characterCount: text.length,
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
    definitionBorder: '--definition-border',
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
    if (typeof value === 'string') assetSources.set(key, value)
  }
}

function setDocument(payload: JsonRecord): void {
  if (dictionarySyncTimer !== undefined) {
    window.clearTimeout(dictionarySyncTimer)
    dictionarySyncTimer = undefined
  }
  lastDictionarySignature = null
  currentPageId = typeof payload.pageId === 'string' ? payload.pageId : null
  assetSources.clear()
  registerPayloadAssets(payload)
  setPage(payload)
  suppressUpdates = true
  try {
    editor.commands.setContent((payload.document ?? { type: 'doc', content: [{ type: 'paragraph' }] }) as any, { emitUpdate: false })
  } finally {
    suppressUpdates = false
  }
  refreshEditorAfterDocumentLoad()
  send('statusChanged', status())
  sendDictionarySnapshot(true)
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
    case 'insertCodeBlock': chain.setNode('codeBlock', { role: 'code', blockId: guid() }).run(); break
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
  if (normalized === 'code') {
    editor.chain().focus().setNode('codeBlock', { role: 'code', blockId: guid() }).run()
    return
  }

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
  try {
    if (message.version !== undefined && message.version !== protocolVersion) {
      throw new Error(`Unsupported MERD editor protocol version: ${message.version}`)
    }
    const payload = message.payload ?? {}
    switch (message.type) {
      case 'loadDocument': setDocument(payload); break
      case 'clear':
        lastDictionarySignature = null
        if (dictionarySyncTimer !== undefined) {
          window.clearTimeout(dictionarySyncTimer)
          dictionarySyncTimer = undefined
        }
        currentPageId = null
        suppressUpdates = true
        try {
          editor.commands.setContent({ type: 'doc', content: [{ type: 'paragraph', attrs: { blockId: guid(), role: 'normal' } }] }, { emitUpdate: false })
        } finally {
          suppressUpdates = false
        }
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
      case 'insertImage': {
        const assetId = String(payload.assetId ?? '')
        const source = payload.source
        if (assetId && typeof source === 'string') assetSources.set(assetId, source)
        editor.chain().focus().insertContent(payload.node as any).run()
        break
      }
      case 'insertMath': editor.chain().focus().insertContent(payload.node as any).run(); break
      case 'insertInlineMath': {
        const latex = typeof payload.latex === 'string' ? payload.latex.trim() : ''
        if (latex) editor.chain().focus().insertContent({ type: 'inlineMath', attrs: { latex } }).run()
        break
      }
      case 'insertDrawing': editor.chain().focus().insertContent(payload.node as any).run(); break
      case 'insertDefinition': insertDefinitionAtTopLevel(payload.node); break
      case 'insertPluginBlock':
        registerPayloadAssets(payload)
        editor.chain().focus().insertContent(payload.node as any).run()
        break
      case 'insertPluginInline':
        registerPayloadAssets(payload)
        editor.chain().focus().insertContent(payload.node as any).run()
        break
      case 'setDictionary': setDictionary(payload); break
      case 'focusDefinition': focusDefinition(String(payload.blockId ?? '')); break
      case 'pluginMessage':
        window.dispatchEvent(new CustomEvent('merd:plugin-message', { detail: payload }))
        break
      case 'requestSnapshot':
        sendDictionarySnapshot(true)
        send('contentChanged', { pageId: currentPageId, document: editor.getJSON() as unknown as JsonRecord, status: status(), requestId: payload.requestId ?? null })
        break
    }
  } catch (error) {
    send('error', { message: error instanceof Error ? error.message : String(error), stack: error instanceof Error ? error.stack ?? '' : '' })
  }
}

window.merdHost = { receive }
for (const bootstrapError of window.__merdPluginBootstrapErrors ?? []) {
  const file = bootstrapError.filename ?? ''
  const pluginFile = file.split('/plugins/').pop() ?? file
  send('error', {
    message: `Editor plug-in failed to initialize: ${bootstrapError.message ?? 'Unknown error'}`,
    stack: `${pluginFile}:${bootstrapError.line ?? 0}:${bootstrapError.column ?? 0}`,
    pluginId: pluginFile.replace(/\.(?:js|css)$/u, ''),
  })
}
window.__merdPluginBootstrapErrors = []
window.addEventListener('error', event => {
  const location = event.filename
    ? ` (${event.filename}:${event.lineno}:${event.colno})`
    : ''
  const pluginFile = event.filename?.includes('/plugins/')
    ? event.filename.split('/plugins/').pop() ?? ''
    : ''
  send('error', {
    message: `${event.message || 'JavaScript error'}${location}`,
    stack: event.error?.stack ?? '',
    pluginId: pluginFile ? pluginFile.replace(/\.(?:js|css)$/u, '') : null,
  })
})
window.addEventListener('unhandledrejection', event => reportEditorError('Unhandled promise rejection', event.reason))
send('ready', { version: __MERD_VERSION__, protocolVersion })
send('statusChanged', status())
