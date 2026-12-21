import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { Window } from 'happy-dom'

test('dictionary editor workflow keeps activation and focus paths connected', () => {
  const dictionary = readFileSync('../tndrft.Plugins/tndrft.Plugin.Dictionary/bundle/editor/dictionary.js', 'utf8')

  assert.match(dictionary, /closest\('\.dictionary-reference'\)/u)
  assert.match(dictionary, /sdk\.send\('entryActivated'/u)
  assert.match(dictionary, /focusDefinitionWhenReady/u)
  assert.match(dictionary, /messageType === 'focusDefinition'/u)
  assert.match(dictionary, /addEventListener\('click', activateReferenceFromDom/u)
  assert.doesNotMatch(dictionary, /var rebuildTimer/u)
  assert.match(dictionary, /nodesBetween\(ranges\[0\]\.from/u)
  assert.match(dictionary, /function mergeRanges\(ranges\)/u)
  assert.match(dictionary, /Math\.min\(range\.to, doc\.content\.size\)/u)
  assert.match(dictionary, /definitionsDirty/u)
  assert.match(dictionary, /sdk\.send\('entriesRequested'/u)
})

test('dictionary decorates references, activates them, and requests entries after page loads', async () => {
  const browser = new Window({ url: 'https://tndrft.local/editor' })
  const previous = new Map<string, PropertyDescriptor | undefined>()
  for (const [name, value] of Object.entries({
    window: browser,
    document: browser.document,
    navigator: browser.navigator,
    Node: browser.Node,
    HTMLElement: browser.HTMLElement,
    MutationObserver: browser.MutationObserver,
    CustomEvent: browser.CustomEvent,
    getComputedStyle: browser.getComputedStyle.bind(browser),
    requestAnimationFrame: browser.requestAnimationFrame.bind(browser),
    cancelAnimationFrame: browser.cancelAnimationFrame.bind(browser),
  })) {
    previous.set(name, Object.getOwnPropertyDescriptor(globalThis, name))
    Object.defineProperty(globalThis, name, { configurable: true, value })
  }

  try {
    const [{ Editor, Extension, Node: TiptapNode, mergeAttributes }, { default: StarterKit }, state, view] = await Promise.all([
      import('@tiptap/core'),
      import('@tiptap/starter-kit'),
      import('@tiptap/pm/state'),
      import('@tiptap/pm/view'),
    ])
    browser.eval(readFileSync('../tndrft.Plugins/tndrft.Plugin.Dictionary/bundle/editor/dictionary.js', 'utf8'))
    const registration = (browser as any).editorPlugins[0]
    const sent: Array<{ type: string, data: any }> = []
    const pageId = '0c4a7538-824e-4d3a-98e4-3e886997c4ab'
    const extensions = registration.createExtensions({
      Node: TiptapNode,
      Extension,
      Plugin: state.Plugin,
      PluginKey: state.PluginKey,
      NodeSelection: state.NodeSelection,
      Decoration: view.Decoration,
      DecorationSet: view.DecorationSet,
      mergeAttributes,
      nodeView: {
        run: (_label: string, action: () => void) => action(),
        updateAttributes: () => undefined,
        remove: () => undefined,
      },
      getDocumentContext: () => ({ pageId }),
      send: (type: string, data: any) => sent.push({ type, data }),
    })
    const host = browser.document.createElement('div')
    browser.document.body.append(host)
    const editor = new Editor({
      element: host,
      extensions: [StarterKit, ...extensions],
      content: '<p>The theorem applies.</p>',
    })

    browser.dispatchEvent(new browser.CustomEvent('tndrft:plugin-message', {
      detail: {
        pluginId: 'antoniodim.tndrft.dictionary',
        messageType: 'setEntries',
        data: { entries: [{ blockId: '5820cf96-8f43-4771-8408-07bdd67634eb', term: 'theorem' }] },
      },
    }))
    const reference = host.querySelector('.dictionary-reference') as HTMLElement | null
    assert.ok(reference)
    assert.equal(reference.textContent, 'theorem')
    reference.dispatchEvent(new browser.MouseEvent('click', { bubbles: true }))
    assert.deepEqual(JSON.parse(JSON.stringify(sent.find(message => message.type === 'entryActivated')?.data)), {
      blockId: '5820cf96-8f43-4771-8408-07bdd67634eb',
      pageId,
    })

    browser.dispatchEvent(new browser.CustomEvent('tndrft:document-loaded'))
    assert.deepEqual(
      JSON.parse(JSON.stringify(sent.find(message => message.type === 'entriesRequested')?.data)),
      { pageId },
    )
    editor.commands.setContent('<p>Another theorem remains linked.</p>')
    assert.equal(host.querySelector('.dictionary-reference')?.textContent, 'theorem')
    editor.destroy()
  } finally {
    browser.close()
    for (const [name, descriptor] of previous) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor)
      else Reflect.deleteProperty(globalThis, name)
    }
  }
})
