import assert from 'node:assert/strict'
import test from 'node:test'
import { createEditorBridge } from '../src/editor-bridge'

test('bridge preserves protocol, context, acknowledgements and snapshot framing', () => {
  const messages: Array<{ type: string, payload: Record<string, unknown>, version: number }> = []
  const previousWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')
  const host = {
    invokeCSharpAction(value: string) { messages.push(JSON.parse(value)) },
    __editorQueuedPluginMessages: [{ pluginId: 'test.plugin', messageType: 'queued', data: { ok: true } }],
    editorPluginApi: undefined,
  }
  Object.defineProperty(globalThis, 'window', { configurable: true, value: host })
  try {
    const bridge = createEditorBridge(5, () => ({ pageId: 'page-1', generation: 9 }))
    bridge.send('ready', { initialized: true })
    bridge.acknowledge({ type: 'loadDocument', version: 5, messageId: 'request-1' }, true)
    bridge.acknowledge({ type: 'focus', version: 5 }, true)
    bridge.installPluginApi()
    host.editorPluginApi!.send('test.plugin', 'direct', { value: 42 })
    bridge.sendSnapshot({ pageId: 'page-1', document: { type: 'doc' } })

    assert.equal(messages[0]?.version, 5)
    assert.deepEqual(messages[1]?.payload, { messageId: 'request-1', accepted: true })
    const pluginMessages = messages.filter(message => message.type === 'pluginMessage')
    assert.equal(pluginMessages.length, 2)
    assert.equal(pluginMessages[0]?.payload.pageId, 'page-1')
    assert.equal(pluginMessages[0]?.payload.generation, 9)
    assert.deepEqual(
      messages.slice(-3).map(message => message.type),
      ['beginSnapshotTransfer', 'appendSnapshotChunk', 'commitSnapshotTransfer'],
    )
  } finally {
    if (previousWindow) Object.defineProperty(globalThis, 'window', previousWindow)
    else Reflect.deleteProperty(globalThis, 'window')
  }
})
