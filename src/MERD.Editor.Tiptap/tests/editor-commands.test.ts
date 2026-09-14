import assert from 'node:assert/strict'
import test from 'node:test'
import { executeEditorCommand } from '../src/editor-commands'

function commandHarness() {
  const calls: Array<[string, ...unknown[]]> = []
  const chain = new Proxy({}, {
    get: (_target, property) => (...arguments_: unknown[]) => {
      calls.push([String(property), ...arguments_])
      return chain
    },
  })
  return { calls, editor: { chain: () => chain } as any }
}

test('command dispatcher maps every synchronous command to a chain operation', () => {
  const previousDocument = Object.getOwnPropertyDescriptor(globalThis, 'document')
  const nativeCommands: string[] = []
  Object.defineProperty(globalThis, 'document', {
    configurable: true,
    value: { execCommand: (value: string) => nativeCommands.push(value) },
  })
  try {
    const commands: Array<[string, unknown]> = [
      ['undo', null], ['redo', null], ['toggleBold', null], ['toggleItalic', null],
      ['toggleUnderline', null], ['toggleStrike', null], ['toggleSuperscript', null],
      ['toggleSubscript', null], ['alignLeft', null], ['alignCenter', null],
      ['alignRight', null], ['alignJustify', null], ['toggleBulletList', null],
      ['toggleOrderedList', null], ['setFontFamily', null], ['setFontSize', 'invalid'],
      ['setFontSize', 14], ['setColor', null], ['setHighlight', null],
      ['unsetHighlight', null], ['clearFormatting', null], ['selectAll', null],
      ['cut', null], ['copy', null], ['setParagraphRole', 'Title'],
      ['setParagraphRole', 'Heading 2'], ['setParagraphRole', 'Heading 3'],
      ['setParagraphRole', 'Quote'], ['setParagraphRole', 'Caption'],
      ['setParagraphRole', 'Body'], ['unknown', null],
    ]
    let statuses = 0
    for (const [command, argument] of commands) {
      const harness = commandHarness()
      executeEditorCommand(
        harness.editor, command, argument,
        type => { if (type === 'statusChanged') statuses++ },
        () => ({ ready: true }),
        () => {},
      )
      assert.equal(harness.calls[0]?.[0], 'focus')
    }
    assert.deepEqual(nativeCommands, ['cut', 'copy'])
    assert.equal(statuses, commands.length)
  } finally {
    if (previousDocument) Object.defineProperty(globalThis, 'document', previousDocument)
    else Reflect.deleteProperty(globalThis, 'document')
  }
})

test('paste refreshes metrics on success and reports clipboard failure', async () => {
  const previousNavigator = Object.getOwnPropertyDescriptor(globalThis, 'navigator')
  try {
    const harness = commandHarness()
    let refreshed = 0
    const errors: unknown[] = []
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      value: { clipboard: { readText: async () => 'pasted text' } },
    })
    executeEditorCommand(harness.editor, 'paste', null,
      (type, payload) => { if (type === 'error') errors.push(payload) },
      () => ({}), () => { refreshed++ })
    await new Promise(resolve => setTimeout(resolve, 0))
    assert.equal(refreshed, 1)
    assert.ok(harness.calls.some(call => call[0] === 'insertContent'))

    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      value: { clipboard: { readText: async () => { throw new Error('denied') } } },
    })
    executeEditorCommand(harness.editor, 'paste', null,
      (type, payload) => { if (type === 'error') errors.push(payload) },
      () => ({}), () => { refreshed++ })
    await new Promise(resolve => setTimeout(resolve, 0))
    assert.match(String((errors[0] as any)?.message), /denied/u)
  } finally {
    if (previousNavigator) Object.defineProperty(globalThis, 'navigator', previousNavigator)
    else Reflect.deleteProperty(globalThis, 'navigator')
  }
})

test('generic inline mark apply command preserves the selected text', () => {
  const calls: Array<[string, ...unknown[]]> = []
  const chain = new Proxy({}, {
    get: (_target, property) => (...arguments_: unknown[]) => {
      calls.push([String(property), ...arguments_])
      return chain
    },
  })
  const editor = {
    chain: () => chain,
    schema: { marks: { pluginMark: { create: (attrs: unknown) => attrs } } },
    state: {
      doc: {
        content: { size: 0 },
        nodesBetween: () => {},
      },
      selection: { from: 1, to: 1, empty: true },
      tr: { docChanged: false },
    },
    view: { dispatch: () => {}, focus: () => {} },
  } as any

  executeEditorCommand(editor, 'applyPluginInlineMark', {
    annotationId: 'anchor-1', pluginId: 'test.annotations', typeId: 'annotation',
    schemaVersion: 1, data: { target: 'url' },
  }, () => {}, () => ({}), () => {})
  assert.deepEqual(calls.slice(0, 3), [
    ['focus'],
    ['setMark', 'pluginMark', {
      annotationId: 'anchor-1', pluginId: 'test.annotations', typeId: 'annotation',
      schemaVersion: 1, data: { target: 'url' },
    }],
    ['run'],
  ])
})

test('generic inline mark update and remove commands affect every matching occurrence', () => {
  const operations: string[] = []
  const mark = { type: { name: 'pluginMark' }, attrs: { annotationId: 'anchor-1' } }
  const node = { isText: true, nodeSize: 5, marks: [mark] }
  const transaction: any = {
    docChanged: false,
    removeMark: () => { operations.push('remove'); transaction.docChanged = true; return transaction },
    addMark: () => { operations.push('add'); transaction.docChanged = true; return transaction },
  }
  const editor = {
    chain: () => ({ focus: () => ({}) }),
    schema: { marks: { pluginMark: { create: (attrs: unknown) => attrs } } },
    state: {
      doc: {
        content: { size: 10 },
        nodesBetween: (_from: number, _to: number, callback: (value: typeof node, position: number) => void) => callback(node, 2),
      },
      tr: transaction,
    },
    view: { dispatch: () => operations.push('dispatch') },
  } as any

  executeEditorCommand(editor, 'updatePluginInlineMark', {
    annotationId: 'anchor-1', pluginId: 'test.annotations', typeId: 'annotation',
    schemaVersion: 1, data: { target: 'page' },
  }, () => {}, () => ({}), () => {})
  assert.deepEqual(operations, ['remove', 'add', 'dispatch'])

  operations.length = 0
  transaction.docChanged = false
  executeEditorCommand(editor, 'removePluginInlineMark', { annotationId: 'anchor-1' },
    () => {}, () => ({}), () => {})
  assert.deepEqual(operations, ['remove', 'dispatch'])
})

test('selection command replies through the generic plug-in message envelope', () => {
  const messages: unknown[] = []
  const editor = {
    chain: () => ({ focus: () => ({}) }),
    state: {
      selection: { from: 1, to: 6, empty: false },
      doc: { textBetween: () => 'selected text' },
    },
  } as any

  executeEditorCommand(editor, 'getSelection', {
    pluginId: 'test.annotations', requestId: 'request-1',
  }, () => {}, () => ({}), () => {},
  (pluginId, messageType, data) => messages.push([pluginId, messageType, data]))

  assert.deepEqual(messages, [[
    'test.annotations',
    'selection',
    { requestId: 'request-1', text: 'selected text', isCollapsed: false },
  ]])
})
