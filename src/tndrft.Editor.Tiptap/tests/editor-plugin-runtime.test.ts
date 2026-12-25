import assert from 'node:assert/strict'
import test from 'node:test'
import { loadEditorPluginExtensions } from '../src/editor-plugin-runtime'

test('plugin runtime isolates a failing extension factory', () => {
  const previousWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')
  const forwarded: unknown[] = []
  Object.defineProperty(globalThis, 'window', {
    configurable: true,
    value: {
      editorPluginApi: { send: (...values: unknown[]) => forwarded.push(values) },
      editorPlugins: [
        {
          pluginId: 'test.good',
          extensions: ['direct', null],
          createExtensions: (sdk: any) => {
            assert.equal(sdk.renderMode, 'print')
            sdk.send('activated', { ready: true })
            return ['created']
          },
        },
        { pluginId: 'test.bad', createExtensions: () => 'invalid' },
      ],
    },
  })
  try {
    const errors: unknown[] = []
    const extensions = loadEditorPluginExtensions(
      { renderMode: 'print' },
      (type, payload) => { if (type === 'error') errors.push(payload) },
    )
    assert.deepEqual(extensions, ['direct', 'created'])
    assert.deepEqual(forwarded, [['test.good', 'activated', { ready: true }]])
    assert.match(String((errors[0] as any)?.message), /test.bad/u)
  } finally {
    if (previousWindow) Object.defineProperty(globalThis, 'window', previousWindow)
    else Reflect.deleteProperty(globalThis, 'window')
  }
})
