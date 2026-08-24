import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import test from 'node:test'

test('Hyperlinks editor extension emits opaque activation data for a plugin mark', () => {
  const previousWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')
  const registered: any[] = []
  const messages: unknown[] = []
  const extensionInstances: any[] = []
  const listeners = new Map<string, (event: any) => void>()
  const element = {}
  const mark = {
    type: { name: 'pluginMark' },
    attrs: {
      pluginId: 'antoniodim.merd.hyperlinks',
      typeId: 'hyperlink',
      annotationId: 'anchor-1',
      data: { kind: 'link', target: 'url', url: 'https://example.test' },
    },
  }
  const view = {
    dom: {
      addEventListener: (type: string, listener: (event: any) => void) => listeners.set(type, listener),
      removeEventListener: (type: string) => { listeners.delete(type) },
      contains: (candidate: unknown) => candidate === element,
    },
    posAtDOM: () => 1,
    state: {
      doc: {
        content: { size: 10 },
        resolve: () => ({ marks: () => [mark], nodeAfter: null }),
      },
    },
  }
  class FakePluginKey {
    constructor(public readonly name: string) {}
    getState(state: any) { return state[this.name] }
  }
  class FakePlugin {
    constructor(public readonly spec: any) {}
  }
  const decorationCalls: any[] = []
  const Decoration = {
    inline: (from: number, to: number, attrs: unknown) => {
      const value = { from, to, attrs }
      decorationCalls.push(value)
      return value
    },
  }
  const DecorationSet = {
    create: (_doc: unknown, values: unknown[]) => ({ values }),
  }
  const fakeWindow = { merdEditorPlugins: registered }
  Object.defineProperty(globalThis, 'window', { configurable: true, value: fakeWindow })
  try {
    const source = readFileSync(join(
      process.cwd(), '..', 'MERD.Plugins', 'MERD.Plugin.Hyperlinks',
      'bundle', 'editor', 'hyperlinks.js',
    ), 'utf8')
    new Function('window', source)(fakeWindow)
    const plugin = registered[0]
    const extension = plugin.createExtensions({
      Extension: { create: (config: any) => {
        const value = { config }
        extensionInstances.push(value)
        return value
      } },
      Plugin: FakePlugin,
      PluginKey: FakePluginKey,
      Decoration,
      DecorationSet,
      getDocumentContext: () => ({ pageId: 'page-1' }),
      send: (messageType: string, data: unknown) => messages.push([messageType, data]),
    })[0]
    const proseMirrorPlugin = extension.config.addProseMirrorPlugins()[0]
    const linkDoc = {
      descendants: (visit: (node: unknown, position: number) => void) => visit({
        isText: true,
        nodeSize: 4,
        marks: [mark],
      }, 2),
    }
    const decorations = proseMirrorPlugin.spec.state.init(null, { doc: linkDoc })
    assert.equal(decorations.values[0].attrs.class, 'merd-hyperlink-link')
    const lifecycle = proseMirrorPlugin.spec.view(view)
    const event = {
      button: 0,
      target: { closest: () => element },
      preventDefault: () => {},
      stopPropagation: () => {},
      stopImmediatePropagation: () => {},
    }
    listeners.get('click')?.(event)

    assert.equal(extensionInstances.length, 1)
    assert.deepEqual(messages, [[
      'hyperlinkActivated',
      {
        annotationId: 'anchor-1',
        data: { kind: 'link', target: 'url', url: 'https://example.test' },
        pageId: 'page-1',
      },
    ]])

    mark.attrs.data = { kind: 'anchor', anchorId: 'anchor-1', name: 'Main theorem' }
    const bookmarkDecorations = proseMirrorPlugin.spec.state.init(null, { doc: linkDoc })
    assert.equal(bookmarkDecorations.values[0].attrs.class, 'merd-hyperlink-bookmark')
    listeners.get('click')?.(event)
    assert.equal(messages.length, 1)
    assert.equal(decorationCalls.length, 2)

    const css = readFileSync(join(
      process.cwd(), '..', 'MERD.Plugins', 'MERD.Plugin.Hyperlinks',
      'bundle', 'editor', 'hyperlinks.css',
    ), 'utf8')
    assert.match(css, /\.merd-hyperlink-link/u)
    assert.match(css, /\.merd-hyperlink-bookmark/u)
    lifecycle.destroy()
    assert.equal(listeners.has('click'), false)
  } finally {
    if (previousWindow) Object.defineProperty(globalThis, 'window', previousWindow)
    else Reflect.deleteProperty(globalThis, 'window')
  }
})
