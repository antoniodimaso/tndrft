import assert from 'node:assert/strict'
import test from 'node:test'
import { EditorTransferRuntime } from '../src/editor-transfer'

test('document transfer runtime owns assembly and commits one parsed payload', () => {
  const committed: unknown[] = []
  const runtime = new EditorTransferRuntime(payload => committed.push(payload))
  runtime.beginDocument({ transferId: 'document-1' })
  runtime.appendDocument({ transferId: 'document-1', chunk: '{"pageId":' })
  runtime.appendDocument({ transferId: 'document-1', chunk: '"page-1"}' })
  runtime.commitDocument({ transferId: 'document-1' })

  assert.deepEqual(committed, [{ pageId: 'page-1' }])
  assert.throws(
    () => runtime.commitDocument({ transferId: 'document-1' }),
    /Transfer is unknown/u,
  )
})

test('switching pages keeps shared images and releases images the next page does not use', () => {
  const runtime = new EditorTransferRuntime(() => {})
  runtime.registerPayloadAssets({
    assets: { shared: 'data:image/png;base64,AA==', previous: 'data:image/png;base64,AA==' },
  })
  const sharedSource = runtime.getAssetSource('shared')

  runtime.beginDocument({ transferId: 'second', retainedAssetIds: ['shared'] })
  assert.ok(sharedSource?.startsWith('blob:'))
  assert.equal(runtime.getAssetSource('shared'), sharedSource)
  assert.equal(runtime.getAssetSource('previous'), null)

  runtime.beginDocument({ transferId: 'third', retainedAssetIds: [] })
  assert.equal(runtime.getAssetSource('shared'), null)
})
