import { Editor, Extension, Mark, Node as TiptapNode, mergeAttributes, nodeInputRule } from '@tiptap/core'
import { StarterKit } from '@tiptap/starter-kit'
import TextAlign from '@tiptap/extension-text-align'
import { UniqueID } from '@tiptap/extension-unique-id'
import katex from 'katex'
import 'katex/dist/katex.min.css'
import './styles.css'

type JsonRecord = Record<string, unknown>
type Envelope = { type: string; payload?: JsonRecord | null; version?: number }

declare global {
  interface Window {
    invokeCSharpAction?: (message: string) => void
    merdHost: { receive: (message: Envelope) => void }
  }
}

const assetSources = new Map<string, string>()
let suppressUpdates = false
let zoomFactor = 1
let currentPageId: string | null = null

function guid(): string {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID()
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, character => {
    const random = Math.random() * 16 | 0
    const value = character === 'x' ? random : (random & 0x3) | 0x8
    return value.toString(16)
  })
}

function send(type: string, payload: JsonRecord | null = null): void {
  const envelope = JSON.stringify({ type, payload, version: 1 })
  try {
    if (typeof window.invokeCSharpAction === 'function') window.invokeCSharpAction(envelope)
    else console.debug('[MERD bridge]', envelope)
  } catch (error) {
    console.error('MERD bridge failed', error)
  }
}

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
            parseHTML: element => element.getAttribute('data-role') ?? 'normal',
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

function createMathView(props: any) {
  let currentNode = props.node
  const wrapper = document.createElement('div')
  wrapper.className = 'merd-node merd-math'
  const toolbar = document.createElement('div')
  toolbar.className = 'merd-node-toolbar'
  const alignment = document.createElement('select')
  alignment.setAttribute('aria-label', 'Formula alignment')
  alignment.title = 'Formula alignment'
  for (const value of ['left', 'center', 'right']) {
    const option = document.createElement('option')
    option.value = value
    option.textContent = value.charAt(0).toUpperCase() + value.slice(1)
    alignment.append(option)
  }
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
  toolbar.append(alignment, edit, remove)
  wrapper.append(toolbar, output)

  function editFormula() {
    const value = prompt('LaTeX formula:', String(currentNode.attrs.latex ?? ''))
    if (value !== null) updateNodeAttributes(props, { latex: value })
  }

  function render() {
    wrapper.dataset.align = alignValue(currentNode.attrs.align)
    alignment.value = alignValue(currentNode.attrs.align)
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

  alignment.addEventListener('change', () => runNodeAction(
    'Reposition formula',
    () => updateNodeAttributes(props, { align: alignment.value }),
  ))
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

const editorElement = document.querySelector<HTMLElement>('#editor')
if (!editorElement) throw new Error('MERD editor host element was not found.')

const editor = new Editor({
  element: editorElement,
  extensions: [
    StarterKit.configure({ heading: { levels: [1, 2, 3] } }),
    TextAlign.configure({ types: ['heading', 'paragraph'], alignments: ['left', 'center', 'right', 'justify'] }),
    UniqueID.configure({
      attributeName: 'blockId',
      types: ['paragraph', 'heading', 'bulletList', 'orderedList', 'horizontalRule', 'merdImage', 'mathBlock', 'drawingBlock'],
      generateID: () => guid(),
    }),
    MerdBlockAttributes,
    MerdTextStyle,
    MerdHighlight,
    Superscript,
    Subscript,
    MerdImage,
    MathBlock,
    DrawingBlock,
  ],
  content: { type: 'doc', content: [{ type: 'paragraph', attrs: { blockId: guid(), role: 'normal' } }] },
  editorProps: {
    attributes: {
      class: 'tiptap',
      spellcheck: 'true',
      autocomplete: 'on',
      autocorrect: 'on',
      autocapitalize: 'sentences',
    },
  },
  onUpdate: ({ editor: current }) => {
    if (!suppressUpdates) send('dirty', { pageId: currentPageId, status: status() })
  },
  onSelectionUpdate: () => send('statusChanged', status()),
  onFocus: () => send('statusChanged', status()),
  onBlur: () => send('statusChanged', status()),
})

function status(): JsonRecord {
  const text = editor.getText({ blockSeparator: '\n' })
  const trimmed = text.trim()
  const words = trimmed ? trimmed.split(/\s+/u).length : 0
  const paragraph = editor.getAttributes('paragraph')
  const heading = editor.getAttributes('heading')
  const textStyle = editor.getAttributes('textStyle')
  const highlight = editor.getAttributes('highlight')
  const activeNode = editor.isActive('heading') ? heading : paragraph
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
    paragraphRole: String(activeNode.role ?? (editor.isActive('heading') ? `heading${activeNode.level ?? 1}` : 'normal')),
    fontFamily: textStyle.fontFamily ?? null,
    fontSize: textStyle.fontSize ?? null,
    foreground: textStyle.color ?? null,
    highlight: highlight.color ?? null,
    alignment: String(activeNode.textAlign ?? 'left'),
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
    link: '--link',
    placeholder: '--placeholder',
    shadow: '--shadow',
  }

  for (const [key, variable] of Object.entries(variables)) {
    const value = payload[key]
    if (typeof value === 'string' && value.trim()) root.style.setProperty(variable, value.trim())
  }
}

function setDocument(payload: JsonRecord): void {
  currentPageId = typeof payload.pageId === 'string' ? payload.pageId : null
  assetSources.clear()
  const assets = (payload.assets ?? {}) as Record<string, unknown>
  for (const [key, value] of Object.entries(assets)) if (typeof value === 'string') assetSources.set(key, value)
  setPage(payload)
  suppressUpdates = true
  try {
    editor.commands.setContent((payload.document ?? { type: 'doc', content: [{ type: 'paragraph' }] }) as any, { emitUpdate: false })
  } finally {
    suppressUpdates = false
  }
  send('statusChanged', status())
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
    const role = normalized === 'quote' || normalized === 'code' || normalized === 'caption' ? normalized : 'normal'
    editor.chain().focus().setParagraph().updateAttributes('paragraph', { role }).run()
  }
}

function receive(message: Envelope): void {
  try {
    if (message.version !== undefined && message.version !== 1) {
      throw new Error(`Unsupported MERD editor protocol version: ${message.version}`)
    }
    const payload = message.payload ?? {}
    switch (message.type) {
      case 'loadDocument': setDocument(payload); break
      case 'clear':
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
        zoomFactor = Math.max(.5, Math.min(2, safeNumber(payload.zoomFactor, 1)))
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
      case 'insertDrawing': editor.chain().focus().insertContent(payload.node as any).run(); break
      case 'requestSnapshot': send('contentChanged', { pageId: currentPageId, document: editor.getJSON() as unknown as JsonRecord, status: status(), requestId: payload.requestId ?? null }); break
    }
  } catch (error) {
    send('error', { message: error instanceof Error ? error.message : String(error), stack: error instanceof Error ? error.stack ?? '' : '' })
  }
}

window.merdHost = { receive }
window.addEventListener('error', event => {
  const location = event.filename
    ? ` (${event.filename}:${event.lineno}:${event.colno})`
    : ''
  send('error', {
    message: `${event.message || 'JavaScript error'}${location}`,
    stack: event.error?.stack ?? '',
  })
})
window.addEventListener('unhandledrejection', event => reportEditorError('Unhandled promise rejection', event.reason))
send('ready', { version: '0.2.8' })
send('statusChanged', status())
