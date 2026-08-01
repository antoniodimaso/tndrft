import {
  AnnotationMode,
  GlobalWorkerOptions,
  getDocument,
} from 'pdfjs-dist/legacy/build/pdf.mjs'
import type {
  OnProgressParameters,
  PDFDocumentLoadingTask,
  PDFDocumentProxy,
} from 'pdfjs-dist/types/src/display/api'
import {
  EventBus,
  LinkTarget,
  PDFLinkService,
  PDFViewer,
} from 'pdfjs-dist/legacy/web/pdf_viewer.mjs'
import 'pdfjs-dist/legacy/web/pdf_viewer.css'
import './lectern.css'

// PDFViewer.setDocument accepts null at runtime to detach the current document,
// but pdfjs-dist 6.2.108 declares only the non-null overload. Keep the API
// correction local so document teardown remains complete and type-safe elsewhere.
declare module 'pdfjs-dist/legacy/web/pdf_viewer.mjs' {
  interface PDFViewer {
    setDocument(pdfDocument: PDFDocumentProxy | null): void
  }
}

type LecternOpenOptions = {
  loadId: string
  fileName: string
  pageNumber: number
  pageOffsetRatio: number
  zoomPercent: number
}

type LecternTheme = Record<string, string>

type HostMessage = {
  type: string
  loadId?: string
  phase?: string
  pageNumber?: number
  pageOffsetRatio?: number
  zoomPercent?: number
  pageCount?: number
  fileName?: string
  message?: string
}

declare global {
  interface Window {
    invokeCSharpAction?: (body: string) => void
    __lecternShowFatalError?: (error: unknown) => void
    lecternHost: {
      beginLoad: (options: LecternOpenOptions) => void
      appendChunk: (base64: string) => void
      commitLoad: () => Promise<void>
      clear: () => Promise<void>
      setZoom: (zoomPercent: number) => void
      requestState: () => void
      setTheme: (theme: LecternTheme) => void
      announceReady: () => void
    }
  }
}

const container = document.querySelector<HTMLDivElement>('#viewerContainer')!
const viewerElement = document.querySelector<HTMLDivElement>('#viewer')!
const emptyState = document.querySelector<HTMLDivElement>('#emptyState')!
const loadingState = document.querySelector<HTMLDivElement>('#loadingState')!
const loadingDetail = document.querySelector<HTMLSpanElement>('#loadingDetail')!
const errorState = document.querySelector<HTMLDivElement>('#errorState')!
const errorDetail = document.querySelector<HTMLSpanElement>('#errorDetail')!

function assetUrl(relativePath: string): string {
  return new URL(relativePath, document.baseURI).toString()
}

let workerObjectUrl: string | null = null
try {
  const encodedWorker = document.querySelector<HTMLScriptElement>('#pdfWorkerSource')?.textContent?.trim()
  if (!encodedWorker) throw new Error('The embedded PDF.js worker is missing.')
  const workerBytes = decodeBase64(encodedWorker)
  // TypeScript 5.9 models Uint8Array as potentially backed by SharedArrayBuffer,
  // while BlobPart accepts only ArrayBuffer-backed views. Copy the decoded
  // worker into an owned ArrayBuffer before creating the Blob.
  const workerBuffer = new ArrayBuffer(workerBytes.byteLength)
  new Uint8Array(workerBuffer).set(workerBytes)
  workerObjectUrl = URL.createObjectURL(new Blob([workerBuffer], { type: 'text/javascript' }))
  GlobalWorkerOptions.workerSrc = workerObjectUrl
} catch (error) {
  // A separately transpiled worker remains available for diagnostics and for
  // hosts where Blob URLs are disabled by policy.
  GlobalWorkerOptions.workerSrc = assetUrl('pdf.worker.mjs')
}

const eventBus = new EventBus()
const linkService = new PDFLinkService({
  eventBus,
  externalLinkTarget: LinkTarget.BLANK,
  externalLinkRel: 'noopener noreferrer',
})
const pdfViewer = new PDFViewer({
  container,
  viewer: viewerElement,
  eventBus,
  linkService,
  textLayerMode: 1,
  annotationMode: AnnotationMode.ENABLE_FORMS,
  imageResourcesPath: assetUrl('images/'),
})
linkService.setViewer(pdfViewer)

let loadingTask: PDFDocumentLoadingTask | null = null
let documentProxy: PDFDocumentProxy | null = null
let pendingChunks: Uint8Array[] = []
let pendingLength = 0
let pendingOptions: LecternOpenOptions = {
  loadId: '',
  fileName: '',
  pageNumber: 1,
  pageOffsetRatio: 0,
  zoomPercent: 100,
}
let currentLoadId = ''
let currentFileName = ''
let restoring = false
let stateTimer: number | undefined
let loadGeneration = 0
let pendingGeneration = 0

function errorMessage(error: unknown): string {
  if (error instanceof Error) return error.message
  if (error && typeof error === 'object' && 'message' in error) return String(error.message)
  return String(error)
}

function post(message: HostMessage): boolean {
  if (typeof window.invokeCSharpAction !== 'function') return false
  try {
    window.invokeCSharpAction(JSON.stringify(message))
    return true
  } catch {
    return false
  }
}

function announceReady(): boolean {
  return post({ type: 'ready', phase: 'viewer-initialized' })
}

function showOnly(target: HTMLElement | null): void {
  for (const element of [emptyState, loadingState, errorState]) {
    element.classList.toggle('hidden', element !== target)
  }
}

function showError(error: unknown, loadId = currentLoadId): void {
  const message = errorMessage(error)
  showOnly(errorState)
  errorDetail.textContent = message
  post({ type: 'error', loadId, message })
}

function clamp(value: number, minimum: number, maximum: number): number {
  return Math.min(maximum, Math.max(minimum, value))
}

function decodeBase64(value: string): Uint8Array {
  const binary = atob(value)
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index += 1) {
    bytes[index] = binary.charCodeAt(index)
  }
  return bytes
}

function mergeChunks(): Uint8Array {
  const result = new Uint8Array(pendingLength)
  let offset = 0
  for (const chunk of pendingChunks) {
    result.set(chunk, offset)
    offset += chunk.byteLength
  }
  pendingChunks = []
  pendingLength = 0
  return result
}

function currentState(): HostMessage {
  const pageCount = documentProxy?.numPages ?? 0
  const pageNumber = clamp(pdfViewer.currentPageNumber || 1, 1, Math.max(pageCount, 1))
  const pageView = pageCount > 0 ? pdfViewer.getPageView(pageNumber - 1) : null
  const pageTop = pageView?.div.offsetTop ?? 0
  const pageHeight = Math.max(pageView?.div.clientHeight ?? 1, 1)
  const pageOffsetRatio = clamp((container.scrollTop - pageTop) / pageHeight, 0, 1)
  const zoomPercent = clamp(Math.round((pdfViewer.currentScale || 1) * 100), 25, 200)
  return {
    type: 'state',
    loadId: currentLoadId,
    pageNumber,
    pageOffsetRatio,
    zoomPercent,
    pageCount,
    fileName: currentFileName,
  }
}

function publishState(immediate = false): void {
  if (restoring || !documentProxy) return
  if (stateTimer !== undefined) {
    window.clearTimeout(stateTimer)
    stateTimer = undefined
  }
  if (immediate) {
    post(currentState())
    return
  }
  stateTimer = window.setTimeout(() => {
    stateTimer = undefined
    post(currentState())
  }, 350)
}

async function destroyDocument(): Promise<void> {
  if (stateTimer !== undefined) {
    window.clearTimeout(stateTimer)
    stateTimer = undefined
  }

  const task = loadingTask ?? documentProxy?.loadingTask ?? null
  loadingTask = null
  documentProxy = null
  currentFileName = ''
  currentLoadId = ''
  pendingChunks = []
  pendingLength = 0

  try {
    pdfViewer.setDocument(null)
  } catch {
    pdfViewer.cleanup()
    viewerElement.replaceChildren()
  }
  linkService.setDocument(null)

  if (task) {
    try {
      await task.destroy()
    } catch {
      // A failed or superseded load may already have stopped its worker.
    }
  }
}

function waitForEvent(name: string, timeoutMilliseconds: number): Promise<void> {
  return new Promise((resolve, reject) => {
    const timeout = window.setTimeout(() => {
      eventBus.off(name, onEvent)
      reject(new Error(`PDF.js did not emit '${name}' within ${Math.round(timeoutMilliseconds / 1000)} seconds.`))
    }, timeoutMilliseconds)
    const onEvent = (): void => {
      window.clearTimeout(timeout)
      eventBus.off(name, onEvent)
      resolve()
    }
    eventBus.on(name, onEvent)
  })
}

async function restorePosition(options: LecternOpenOptions): Promise<void> {
  restoring = true
  try {
    const zoom = clamp(options.zoomPercent, 25, 200) / 100
    pdfViewer.currentScale = zoom
    const pageNumber = clamp(Math.trunc(options.pageNumber), 1, documentProxy?.numPages ?? 1)
    pdfViewer.currentPageNumber = pageNumber

    await new Promise<void>(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve())))
    const pageView = pdfViewer.getPageView(pageNumber - 1)
    if (pageView?.div) {
      const offsetRatio = clamp(options.pageOffsetRatio, 0, 1)
      container.scrollTop = pageView.div.offsetTop + pageView.div.clientHeight * offsetRatio
    }
  } finally {
    restoring = false
    publishState(true)
  }
}

async function openPendingDocument(generation: number): Promise<void> {
  const options = { ...pendingOptions }
  const bytes = mergeChunks()
  if (bytes.byteLength === 0) {
    throw new Error('The selected PDF is empty.')
  }

  await destroyDocument()
  currentLoadId = options.loadId
  currentFileName = options.fileName
  showOnly(loadingState)
  loadingDetail.textContent = options.fileName
  post({ type: 'loading', loadId: currentLoadId, fileName: currentFileName })

  loadingTask = getDocument({
    data: bytes,
    cMapUrl: assetUrl('cmaps/'),
    iccUrl: assetUrl('iccs/'),
    cMapPacked: true,
    standardFontDataUrl: assetUrl('standard_fonts/'),
    wasmUrl: assetUrl('wasm/'),
    useWorkerFetch: false,
    useWasm: false,
    enableXfa: true,
    enableHWA: false,
    isOffscreenCanvasSupported: false,
    isImageDecoderSupported: false,
    ownerDocument: document,
  })
  const task = loadingTask
  task.onProgress = (progress: OnProgressParameters) => {
    if (progress.total > 0) {
      const percent = Math.max(0, Math.min(100, Math.round(progress.loaded / progress.total * 100)))
      loadingDetail.textContent = `${options.fileName} — ${percent}%`
    }
  }

  documentProxy = await task.promise
  if (generation !== loadGeneration) {
    await task.destroy()
    return
  }
  if (loadingTask !== task) {
    await task.destroy()
    throw new Error('The PDF load was superseded by a newer request.')
  }
  loadingTask = null

  linkService.setDocument(documentProxy, null)
  const pagesInitialized = waitForEvent('pagesinit', 20_000)
  pdfViewer.setDocument(documentProxy)
  await pagesInitialized
  if (generation !== loadGeneration) return

  showOnly(null)
  await restorePosition(options)
  const state = currentState()
  post({
    ...state,
    type: 'loaded',
    loadId: currentLoadId,
    fileName: currentFileName,
    pageCount: documentProxy.numPages,
  })
}

eventBus.on('pagechanging', () => publishState())
eventBus.on('scalechanging', () => publishState())
container.addEventListener('scroll', () => publishState(), { passive: true })
container.addEventListener('pointerup', () => publishState(true))
window.addEventListener('blur', () => publishState(true))
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'hidden') publishState(true)
})
window.addEventListener('pagehide', () => {
  if (workerObjectUrl) {
    URL.revokeObjectURL(workerObjectUrl)
    workerObjectUrl = null
  }
})

container.addEventListener('wheel', event => {
  if (!event.ctrlKey || !documentProxy) return
  event.preventDefault()
  const levels = [25, 50, 75, 85, 100, 125, 150, 175, 200]
  const current = Math.round((pdfViewer.currentScale || 1) * 100)
  const currentIndex = levels.reduce((bestIndex, value, index) =>
    Math.abs(value - current) < Math.abs(levels[bestIndex]! - current) ? index : bestIndex, 0)
  const nextIndex = clamp(currentIndex + (event.deltaY < 0 ? 1 : -1), 0, levels.length - 1)
  pdfViewer.currentScale = levels[nextIndex]! / 100
  publishState(true)
}, { passive: false })

new ResizeObserver(() => {
  if (documentProxy) pdfViewer.update()
}).observe(container)

window.lecternHost = {
  beginLoad(options): void {
    loadGeneration += 1
    pendingGeneration = loadGeneration
    pendingChunks = []
    pendingLength = 0
    pendingOptions = {
      loadId: options.loadId || crypto.randomUUID?.() || String(Date.now()),
      fileName: options.fileName || 'PDF document',
      pageNumber: Number.isFinite(options.pageNumber) ? options.pageNumber : 1,
      pageOffsetRatio: Number.isFinite(options.pageOffsetRatio) ? options.pageOffsetRatio : 0,
      zoomPercent: Number.isFinite(options.zoomPercent) ? options.zoomPercent : 100,
    }
    showOnly(loadingState)
    loadingDetail.textContent = pendingOptions.fileName
  },

  appendChunk(base64): void {
    if (!base64) throw new Error('Lectern received an empty PDF data block.')
    const chunk = decodeBase64(base64)
    pendingChunks.push(chunk)
    pendingLength += chunk.byteLength
  },

  async commitLoad(): Promise<void> {
    const loadId = pendingOptions.loadId
    const generation = pendingGeneration
    try {
      await openPendingDocument(generation)
    } catch (error) {
      if (generation !== loadGeneration) return
      await destroyDocument()
      currentLoadId = loadId
      showError(error, loadId)
    }
  },

  async clear(): Promise<void> {
    loadGeneration += 1
    pendingGeneration = loadGeneration
    await destroyDocument()
    showOnly(emptyState)
  },

  setZoom(zoomPercent): void {
    if (!documentProxy || !Number.isFinite(zoomPercent)) return
    pdfViewer.currentScale = clamp(zoomPercent, 25, 200) / 100
    publishState(true)
  },

  requestState(): void {
    publishState(true)
  },

  setTheme(theme): void {
    const root = document.documentElement
    const mappings: Record<string, string> = {
      workspace: '--lectern-workspace',
      page: '--lectern-page',
      ink: '--lectern-ink',
      muted: '--lectern-muted',
      surface: '--lectern-surface',
      border: '--lectern-border',
      selection: '--lectern-selection',
      selectionText: '--lectern-selection-text',
      shadow: '--lectern-shadow',
    }
    for (const [key, cssVariable] of Object.entries(mappings)) {
      const value = theme[key]
      if (value) root.style.setProperty(cssVariable, value)
    }
  },

  announceReady(): void {
    announceReady()
  },
}

// The native bridge can be installed shortly after this inline module executes.
// Keep announcing until Avalonia confirms receipt by starting normal traffic.
if (!announceReady()) {
  const readyTimer = window.setInterval(() => {
    if (announceReady()) window.clearInterval(readyTimer)
  }, 100)
  window.setTimeout(() => window.clearInterval(readyTimer), 30_000)
}
