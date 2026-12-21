import { Extension, Mark, Node as TiptapNode, mergeAttributes } from '@tiptap/core'
import { ListItem } from '@tiptap/extension-list'
import { NodeSelection } from '@tiptap/pm/state'
import type { JsonRecord } from './editor-contracts'

export function createDocumentSchemaExtensions(
  pluginBlockNodeTypes: string[],
  pluginEnvelopeNodeTypes: string[],
  reportEditorError: (context: string, error: unknown) => void,
) {function runNodeAction(context: string, action: () => void): void {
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

const DocumentBlockAttributes = Extension.create({
  name: 'documentBlockAttributes',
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

const DocumentTextStyle = Mark.create({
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

const DocumentHighlight = Mark.create({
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

const PluginMark = Mark.create({
  name: 'pluginMark',
  inclusive: false,
  excludes: '',
  addAttributes() {
    return {
      annotationId: { default: null },
      pluginId: { default: '' },
      typeId: { default: '' },
      schemaVersion: { default: 1 },
      data: { default: {}, rendered: false },
    }
  },
  parseHTML: () => [{ tag: 'span[data-tndrft-plugin-mark]' }],
  renderHTML({ HTMLAttributes }) {
    return ['span', mergeAttributes(HTMLAttributes, {
      'data-tndrft-plugin-mark': 'true',
      'data-plugin-id': String(HTMLAttributes.pluginId ?? ''),
      'data-plugin-type': String(HTMLAttributes.typeId ?? ''),
      'data-annotation-id': String(HTMLAttributes.annotationId ?? ''),
      class: 'tndrft-plugin-mark',
    }), 0]
  },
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
  wrapper.className = 'tndrft-plugin-placeholder tndrft-plugin-block'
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
  parseHTML: () => [{ tag: 'section[data-tndrft-plugin-block]' }],
  renderHTML({ HTMLAttributes }) {
    return ['section', mergeAttributes(HTMLAttributes, { 'data-tndrft-plugin-block': 'true' })]
  },
  addNodeView() { return createPluginBlockView },
})

function createPluginInlineView(props: any) {
  let currentNode = props.node
  const element = document.createElement('span')
  element.className = 'tndrft-plugin-inline'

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
  parseHTML: () => [{ tag: 'span[data-tndrft-plugin-inline]' }],
  renderHTML({ HTMLAttributes }) {
    return ['span', mergeAttributes(HTMLAttributes, { 'data-tndrft-plugin-inline': 'true' })]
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
        pluginState: {
          default: null,
          rendered: false,
        },
      },
    }]
  },
})

const DocumentListItem = ListItem.extend({
  content: 'paragraph',
})
  return {
    listItem: DocumentListItem,
    extensions: [
      DocumentBlockAttributes,
      DocumentTextStyle,
      DocumentHighlight,
      Superscript,
      Subscript,
      PluginMark,
      PluginBlockNode,
      PluginInlineNode,
      PluginEnvelopeAttributes,
    ],
    nodeView: Object.freeze({
      run: runNodeAction,
      select: selectCurrentNode,
      updateAttributes: updateNodeAttributes,
      remove: deleteCurrentNode,
    }),
    safeNumber,
    mm,
  }
}
