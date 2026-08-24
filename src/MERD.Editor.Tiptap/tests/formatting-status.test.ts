import assert from 'node:assert/strict'
import test from 'node:test'
import { Window } from 'happy-dom'
import type { Editor as TiptapEditor } from '@tiptap/core'
import { collectEditorStatus, collectTextMetrics } from '../src/editor-status'
import { executeEditorCommand } from '../src/editor-commands'

test('formatting status follows the caret and reports heterogeneous selections as mixed', async () => {
  await withEditor(async editor => {
    editor.commands.setContent({
      type: 'doc',
      content: [
        {
          type: 'paragraph', attrs: { role: 'normal', textAlign: 'left' },
          content: [{ type: 'text', text: 'plain' }],
        },
        {
          type: 'paragraph', attrs: { role: 'normal', textAlign: 'center' },
          content: [{
            type: 'text', text: 'styled',
            marks: [
              { type: 'bold' },
              { type: 'italic' },
              { type: 'textStyle', attrs: { fontFamily: 'Cambria', fontSize: 16, color: '#123456' } },
            ],
          }],
        },
      ],
    })
    const plain = textPosition(editor, 'plain')
    const styled = textPosition(editor, 'styled')

    editor.commands.setTextSelection(plain + 1)
    let status = currentStatus(editor)
    assert.equal(status.fontFamily, 'Segoe UI')
    assert.equal(status.fontSize, 11)
    assert.equal(status.bold, false)
    assert.equal(status.alignment, 'left')

    editor.commands.setTextSelection(styled + 1)
    status = currentStatus(editor)
    assert.equal(status.fontFamily, 'Cambria')
    assert.equal(status.fontSize, 16)
    assert.equal(status.bold, true)
    assert.equal(status.italic, true)
    assert.equal(status.foreground, '#123456')
    assert.equal(status.alignment, 'center')

    editor.commands.setTextSelection({ from: plain, to: styled + 'styled'.length })
    status = currentStatus(editor)
    assert.equal(status.fontFamily, null)
    assert.equal(status.fontSize, null)
    assert.equal(status.bold, null)
    assert.equal(status.alignment, null)
    assert.ok((status.mixedFormatting as string[]).includes('fontSize'))
    assert.ok((status.mixedFormatting as string[]).includes('bold'))
  })
})

test('formatting status reports paragraph presets, lists, and uniform mark toggles', async () => {
  await withEditor(async editor => {
    editor.commands.setContent({
      type: 'doc',
      content: [{
        type: 'paragraph', attrs: { role: 'caption', textAlign: 'center' },
        content: [{ type: 'text', text: 'caption' }],
      }],
    })
    editor.commands.setTextSelection(textPosition(editor, 'caption') + 1)
    let status = currentStatus(editor)
    assert.equal(status.paragraphRole, 'caption')
    assert.equal(status.fontSize, 9)
    assert.equal(status.alignment, 'center')

    editor.commands.setContent({
      type: 'doc',
      content: [{
        type: 'bulletList',
        content: [{
          type: 'listItem',
          content: [{
            type: 'paragraph', attrs: { role: 'normal', textAlign: 'left' },
            content: [{ type: 'text', text: 'listed' }],
          }],
        }],
      }],
    })
    editor.commands.setTextSelection(textPosition(editor, 'listed') + 1)
    status = currentStatus(editor)
    assert.equal(status.bulletList, true)
    assert.equal(status.orderedList, false)

    editor.commands.setContent({
      type: 'doc',
      content: [{
        type: 'paragraph', attrs: { role: 'normal', textAlign: 'left' },
        content: [
          { type: 'text', text: 'bold', marks: [{ type: 'bold' }] },
          { type: 'text', text: ' plain' },
        ],
      }],
    })
    const from = textPosition(editor, 'bold')
    const to = textPosition(editor, ' plain') + ' plain'.length
    editor.commands.setTextSelection({ from, to })
    executeEditorCommand(editor, 'toggleBold', null, () => {}, () => currentStatus(editor), () => {})
    assert.equal(currentStatus(editor).bold, true)
    executeEditorCommand(editor, 'toggleBold', null, () => {}, () => currentStatus(editor), () => {})
    assert.equal(currentStatus(editor).bold, false)
  })
})

function currentStatus(editor: TiptapEditor): Record<string, any> {
  const metrics = collectTextMetrics(editor)
  return collectEditorStatus(editor, 'page', 1, metrics)
}

function textPosition(editor: TiptapEditor, text: string): number {
  let found: number | null = null
  editor.state.doc.descendants((node, position) => {
    if (node.isText && node.text === text) {
      found = position
      return false
    }
    return found === null
  })
  assert.notEqual(found, null, `Could not find text '${text}'.`)
  return found as number
}

async function withEditor(action: (editor: TiptapEditor) => Promise<void>): Promise<void> {
  const browser = new Window({ url: 'https://merd.local/editor' })
  const previous = new Map<string, PropertyDescriptor | undefined>()
  for (const [name, value] of Object.entries({
    window: browser,
    document: browser.document,
    navigator: browser.navigator,
    Node: browser.Node,
    HTMLElement: browser.HTMLElement,
    MutationObserver: browser.MutationObserver,
    getComputedStyle: browser.getComputedStyle.bind(browser),
    requestAnimationFrame: browser.requestAnimationFrame.bind(browser),
    cancelAnimationFrame: browser.cancelAnimationFrame.bind(browser),
  })) {
    previous.set(name, Object.getOwnPropertyDescriptor(globalThis, name))
    Object.defineProperty(globalThis, name, { configurable: true, value })
  }

  let editor: TiptapEditor | null = null
  try {
    const [{ Editor }, { default: StarterKit }, { default: TextAlign }, { createMerdSchemaExtensions }] = await Promise.all([
      import('@tiptap/core'),
      import('@tiptap/starter-kit'),
      import('@tiptap/extension-text-align'),
      import('../src/editor-schema'),
    ])
    const schema = createMerdSchemaExtensions([], [], () => {})
    const style = browser.document.createElement('style')
    style.textContent = `
      body { font-family: "Segoe UI", Arial, sans-serif; color: #202020; }
      .tiptap { font-size: 11pt; }
      .tiptap h1 { font-size: 24pt; }
      .tiptap h1[data-role="title"] { font-size: 30pt; }
      .tiptap h2 { font-size: 18pt; }
      .tiptap h3 { font-size: 14pt; }
      .tiptap p[data-role="caption"] { font-size: 9pt; }
    `
    browser.document.head.append(style)
    const host = browser.document.createElement('div')
    browser.document.body.append(host)
    editor = new Editor({
      element: host,
      extensions: [
        StarterKit.configure({ heading: { levels: [1, 2, 3] }, codeBlock: false, listItem: false }),
        schema.listItem,
        TextAlign.configure({ types: ['heading', 'paragraph'], alignments: ['left', 'center', 'right', 'justify'] }),
        ...schema.extensions,
      ],
      content: '<p></p>',
      editorProps: { attributes: { class: 'tiptap' } },
    })
    await action(editor)
  } finally {
    editor?.destroy()
    browser.close()
    for (const [name, descriptor] of previous) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor)
      else Reflect.deleteProperty(globalThis, name)
    }
  }
}
