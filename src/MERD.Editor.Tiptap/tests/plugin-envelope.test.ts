import assert from 'node:assert/strict'
import test from 'node:test'
import {
  createPluginEnvelope,
  isStalePluginMessageError,
  stalePluginMessageError,
  targetsCurrentEditor,
} from '../src/plugin-envelope'

test('creates a typed page-scoped dictionary activation envelope', () => {
  const envelope = createPluginEnvelope(
    'antoniodim.merd.dictionary',
    'entryActivated',
    { blockId: 'definition-id' },
    { pageId: 'page-id', generation: 7 },
    'message-id',
  )
  assert.deepEqual(envelope, {
    pluginId: 'antoniodim.merd.dictionary',
    messageType: 'entryActivated',
    contractVersion: 1,
    messageId: 'message-id',
    pageId: 'page-id',
    generation: 7,
    data: { blockId: 'definition-id' },
  })
})

test('rejects stale page and generation messages', () => {
  const envelope = createPluginEnvelope(
    'antoniodim.merd.dictionary', 'focusDefinition', {},
    { pageId: 'first', generation: 2 }, 'message-id',
  )
  assert.equal(targetsCurrentEditor(envelope, { pageId: 'second', generation: 2 }), false)
  assert.equal(targetsCurrentEditor(envelope, { pageId: 'first', generation: 3 }), false)
  assert.equal(targetsCurrentEditor(envelope, { pageId: 'first', generation: 2 }), true)
})

test('classifies stale editor messages as expected lifecycle events', () => {
  assert.equal(isStalePluginMessageError(new Error(stalePluginMessageError)), true)
  assert.equal(isStalePluginMessageError(new Error('another editor error')), false)
})

test('rejects unregistered message identifier syntax', () => {
  assert.throws(() => createPluginEnvelope(
    'antoniodim.merd.dictionary', 'entry activated', {},
    { pageId: 'page', generation: 1 }, 'message-id'), /valid/u)
})
