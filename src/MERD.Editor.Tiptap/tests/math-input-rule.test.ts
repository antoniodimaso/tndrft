import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { runInNewContext } from 'node:vm'

test('inline math consumes both dollar delimiters', () => {
  const source = readFileSync('../MERD.Plugins/MERD.Plugin.Math/bundle/editor/math.js', 'utf8')
  const context: any = { window: {} }
  runInNewContext(source, context)

  const plugin = context.window.merdEditorPlugins[0]
  const extensions = plugin.createExtensions({
    Node: { create: (configuration: unknown) => configuration },
    mergeAttributes: Object.assign,
    nodeInputRule: (configuration: unknown) => configuration,
    katex: {},
    nodeView: {},
  })
  const inline = extensions[0]
  const rule = inline.addInputRules.call({ type: { isInline: true } })[0]
  const match = 'Before $x^2 + 1$'.match(rule.find)

  assert.ok(match)
  assert.equal(match[0], '$x^2 + 1$')
  assert.equal(match.length, 1)
  assert.equal(rule.getAttributes(match).latex, 'x^2 + 1')
  assert.equal('Before $$x^2$$'.match(rule.find), null)
  assert.equal(String.raw`Before \$x$`.match(rule.find), null)
})
