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
