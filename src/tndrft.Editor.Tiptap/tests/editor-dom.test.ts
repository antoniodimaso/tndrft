import assert from 'node:assert/strict'
import test from 'node:test'
import { Window } from 'happy-dom'

test('Tiptap edits a real headless DOM and reports document metrics', async () => {
  const browser = new Window({ url: 'https://tndrft.local/editor' })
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

  try {
    const [{ Editor }, { default: StarterKit }, { collectTextMetrics }] = await Promise.all([
      import('@tiptap/core'),
      import('@tiptap/starter-kit'),
      import('../src/editor-status'),
    ])
    const host = browser.document.createElement('div')
    browser.document.body.append(host)
    const editor = new Editor({
      element: host,
      extensions: [StarterKit],
      content: '<p>uno due</p>',
    })

    editor.chain().focus().selectAll().toggleBold().run()
    editor.commands.insertContentAt(editor.state.doc.content.size, '<p>tre</p>')

    assert.equal(host.querySelectorAll('strong').length, 1)
    assert.deepEqual(collectTextMetrics(editor), { wordCount: 3, characterCount: 11 })
    editor.destroy()
  } finally {
    browser.close()
    for (const [name, descriptor] of previous) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor)
      else Reflect.deleteProperty(globalThis, name)
    }
  }
})
