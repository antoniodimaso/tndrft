import assert from 'node:assert/strict'
import test from 'node:test'
import {
  combineOperationAndCleanupFailure,
  LoadGeneration,
  runDocumentCleanup,
} from '../src/document-cleanup.ts'

test('document cleanup executes every release operation', async () => {
  const completed: number[] = []
  await runDocumentCleanup([
    () => { completed.push(1) },
    async () => { completed.push(2) },
  ])
  assert.deepEqual(completed, [1, 2])
})

test('document cleanup aggregates failures after running remaining operations', async () => {
  const completed: number[] = []
  const first = new Error('first')
  const second = new Error('second')
  await assert.rejects(
    runDocumentCleanup([
      () => { throw first },
      () => { completed.push(2) },
      async () => { throw second },
    ]),
    (error: unknown) => error instanceof AggregateError
      && error.errors.length === 2
      && error.errors[0] === first
      && error.errors[1] === second,
  )
  assert.deepEqual(completed, [2])
})

test('operation and cleanup failures retain both causes', () => {
  const operation = new Error('open')
  const cleanup = new Error('destroy')
  const combined = combineOperationAndCleanupFailure(operation, cleanup)
  assert.deepEqual(combined.errors, [operation, cleanup])
})

test('an obsolete generation cannot mutate current state', () => {
  const generations = new LoadGeneration()
  const obsolete = generations.advance()
  const current = generations.advance()
  let state = 'current'

  assert.equal(generations.runIfCurrent(obsolete, () => { state = 'obsolete' }), false)
  assert.equal(state, 'current')
  assert.equal(generations.runIfCurrent(current, () => { state = 'updated' }), true)
  assert.equal(state, 'updated')
})
