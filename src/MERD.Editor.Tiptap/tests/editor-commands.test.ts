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
