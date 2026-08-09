import assert from 'node:assert/strict'
import test from 'node:test'
import { BinaryTransferBuffer, TextTransferBuffer } from '../src/transfer-buffer'

test('reassembles a bounded transfer and removes it after commit', () => {
  const transfers = new TextTransferBuffer<{ prefix: string }>(2, 8)
  transfers.begin('a', { prefix: 'data:' }, 1)
  transfers.append('a', 'abc')
  transfers.append('a', 'de')
  assert.deepEqual(transfers.commit('a'), { metadata: { prefix: 'data:' }, text: 'abcde' })
  assert.throws(() => transfers.commit('a'), /unknown/u)
})

test('rejects overflow without retaining the partial transfer', () => {
  const transfers = new TextTransferBuffer<null>(1, 4)
  transfers.begin('a', null)
  transfers.append('a', '1234')
  assert.throws(() => transfers.append('a', '5'), /too large/u)
  assert.throws(() => transfers.commit('a'), /unknown/u)
})

test('applies concurrent-transfer backpressure', () => {
  const transfers = new TextTransferBuffer<null>(1, 4)
  transfers.begin('a', null)
  assert.throws(() => transfers.begin('b', null), /Too many/u)
  assert.throws(() => transfers.begin('a', null), /already exists/u)
})

test('enforces the aggregate text-transfer budget', () => {
  const transfers = new TextTransferBuffer<null>(2, 5)
  transfers.begin('a', null)
  transfers.append('a', '123')
  transfers.begin('b', null)
  transfers.append('b', '45')
  assert.throws(() => transfers.append('a', '6'), /too large/u)
  assert.equal(transfers.commit('b').text, '45')
})

test('decodes binary chunks without retaining a combined base64 value', () => {
  const transfers = new BinaryTransferBuffer<{ mediaType: string }>(1, 5)
  transfers.begin('a', { mediaType: 'application/octet-stream' })
  transfers.appendBase64('a', 'AQID')
  transfers.appendBase64('a', 'BAU=')
  const completed = transfers.commit('a')
  assert.deepEqual(Array.from(completed.chunks[0] ?? []), [1, 2, 3])
  assert.deepEqual(Array.from(completed.chunks[1] ?? []), [4, 5])
})

test('rejects aggregate binary overflow and releases the failed transfer', () => {
  const transfers = new BinaryTransferBuffer<null>(2, 4)
  transfers.begin('a', null)
  transfers.appendBase64('a', 'AQID')
  transfers.begin('b', null)
  assert.throws(() => transfers.appendBase64('b', 'BAU='), /too large/u)
  assert.deepEqual(Array.from(transfers.commit('a').chunks[0] ?? []), [1, 2, 3])
})
