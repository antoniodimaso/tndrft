import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'

test('dictionary editor workflow keeps activation and focus paths connected', () => {
  const dictionary = readFileSync('../MERD.Plugins/MERD.Plugin.Dictionary/bundle/editor/dictionary.js', 'utf8')

  assert.match(dictionary, /closest\('\.dictionary-reference'\)/u)
  assert.match(dictionary, /sdk\.send\('entryActivated'/u)
  assert.match(dictionary, /focusDefinitionWhenReady/u)
  assert.match(dictionary, /messageType === 'focusDefinition'/u)
  assert.match(dictionary, /addEventListener\('click', activateReferenceFromDom/u)
  assert.doesNotMatch(dictionary, /var rebuildTimer/u)
  assert.match(dictionary, /nodesBetween\(range.from, range.to/u)
  assert.match(dictionary, /Math\.min\(range\.to, doc\.content\.size\)/u)
  assert.match(dictionary, /definitionsDirty/u)
})
