import { createPluginEnvelope } from './plugin-envelope'
import type { EditorContext, EditorEnvelope, JsonRecord } from './editor-contracts'

const bridgeChunkCharacters = 256 * 1024

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

export function errorStack(error: unknown): string {
  return error instanceof Error ? error.stack ?? '' : ''
}

function guid(): string {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID()
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, character => {
    const random = Math.random() * 16 | 0
    const value = character === 'x' ? random : (random & 0x3) | 0x8
    return value.toString(16)
  })
}

export type EditorBridge = ReturnType<typeof createEditorBridge>

export function createEditorBridge(
  protocolVersion: number,
  context: () => EditorContext,
) {
  let lastInboundMessage: EditorEnvelope | null = null

  function send(type: string, payload: JsonRecord | null = null): void {
    const envelope = JSON.stringify({ type, payload, version: protocolVersion })
    try {
      if (typeof window.invokeCSharpAction === 'function') window.invokeCSharpAction(envelope)
      else console.debug('[tndrft bridge]', envelope)
    } catch (error) {
      console.error('tndrft bridge failed', error)
    }
  }

  function acknowledge(message: EditorEnvelope, accepted: boolean, error?: string): void {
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

  function reportEditorError(errorContext: string, error: unknown): void {
    const current = context()
    send('error', {
      kind: 'runtime',
      message: `${errorContext}: ${errorMessage(error)}`,
      stack: errorStack(error),
      pageId: current.pageId,
      generation: current.generation,
      lastMessageType: lastInboundMessage?.type ?? null,
      lastMessageId: lastInboundMessage?.messageId ?? null,
    })
  }

  function installPluginApi(): void {
    window.editorPluginApi = {
      send: sendPluginMessage,
    }
    for (const queued of window.__editorQueuedPluginMessages ?? []) {
      window.editorPluginApi.send(queued.pluginId, queued.messageType, queued.data)
    }
    window.__editorQueuedPluginMessages = []
  }

  function sendPluginMessage(pluginId: string, messageType: string, data: unknown = null): void {
    send('pluginMessage', createPluginEnvelope(
      pluginId,
      messageType,
      data,
      context(),
      guid().replaceAll('-', ''),
    ) as JsonRecord)
  }

  function installGlobalErrorHandlers(): void {
    for (const bootstrapError of window.__editorPluginBootstrapErrors ?? []) {
      const file = bootstrapError.filename ?? ''
      const pluginFile = file.split('/plugins/').pop() ?? file
      send('error', {
        kind: 'plugin-bootstrap',
        message: `Editor plug-in failed to initialize: ${bootstrapError.message ?? 'Unknown error'}`,
        stack: `${pluginFile}:${bootstrapError.line ?? 0}:${bootstrapError.column ?? 0}`,
        pluginId: pluginFile.replace(/\.(?:js|css)$/u, ''),
      })
    }
    window.__editorPluginBootstrapErrors = []
    window.addEventListener('error', event => {
      if (event.target !== window) return
      const current = context()
      const location = event.filename ? ` (${event.filename}:${event.lineno}:${event.colno})` : ''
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
        pageId: current.pageId,
        generation: current.generation,
        lastMessageType: lastInboundMessage?.type ?? null,
        lastMessageId: lastInboundMessage?.messageId ?? null,
      })
    })
    window.addEventListener('unhandledrejection', event =>
      reportEditorError('Unhandled promise rejection', event.reason))
  }

  return {
    send,
    acknowledge,
    sendSnapshot,
    sendPluginMessage,
    reportEditorError,
    setLastInboundMessage: (message: EditorEnvelope) => { lastInboundMessage = message },
    installPluginApi,
    installGlobalErrorHandlers,
  }
}

export { guid }
