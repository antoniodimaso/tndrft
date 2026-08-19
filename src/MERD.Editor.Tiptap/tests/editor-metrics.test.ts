import assert from 'node:assert/strict'
import test from 'node:test'
import { EditorMetricsController, type MetricsScheduler } from '../src/editor-metrics'

test('coalesces invalidations and never scans synchronously on update', () => {
  const actions = new Map<number, () => void>()
  let nextHandle = 0
  const scheduler: MetricsScheduler = {
    schedule(action) {
      const handle = ++nextHandle
      actions.set(handle, () => {
        actions.delete(handle)
        action()
      })
      return handle
    },
    cancel(handle) { actions.delete(handle) },
  }
  let scans = 0
  const published: number[] = []
  const metrics = new EditorMetricsController(
    () => ({ wordCount: ++scans, characterCount: scans * 10 }),
    value => published.push(value.wordCount),
    scheduler,
  )

  metrics.invalidate()
  metrics.invalidate()
  metrics.invalidate()
  assert.equal(scans, 0)
  assert.equal(actions.size, 1)

  const pending = [...actions.values()][0]
  assert.ok(pending)
  pending()
  assert.equal(scans, 1)
  assert.deepEqual(published, [1])

  metrics.invalidate()
  metrics.refreshNow()
  assert.equal(actions.size, 0)
  assert.equal(scans, 2)
  assert.deepEqual(published, [1, 2])
})
