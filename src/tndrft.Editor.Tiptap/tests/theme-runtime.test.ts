import assert from 'node:assert/strict'
import test from 'node:test'
import { Window } from 'happy-dom'
import { applyEditorTheme } from '../src/theme-runtime'

test('theme runtime scopes plugin colors to the declared plugin surface', () => {
  const browser = new Window()
  try {
    applyEditorTheme(browser.document, {
      workspace: '#010203',
      plugins: {
        'fixture.plugin': {
          'fixture.plugin.editor': {
            background: '#112233',
            text: '#AABBCC',
          },
        },
      },
    })
    assert.equal(browser.document.documentElement.style.getPropertyValue('--workspace'), '#010203')
    assert.match(
      browser.document.querySelector('style[data-plugin-theme]')?.textContent ?? '',
      /\[data-plugin-id="fixture\.plugin"\]\[data-plugin-surface="fixture\.plugin\.editor"\].*--plugin-background:#112233/u,
    )
  } finally {
    browser.close()
  }
})

test('theme runtime rejects malformed plugin colors before changing scoped rules', () => {
  const browser = new Window()
  try {
    assert.throws(() => applyEditorTheme(browser.document, {
      workspace: '#010203',
      plugins: { 'fixture.plugin': { 'fixture.plugin.editor': { background: 'red' } } },
    }), /invalid/u)
    assert.equal(browser.document.documentElement.style.getPropertyValue('--workspace'), '')
    assert.equal(browser.document.querySelector('style[data-plugin-theme]'), null)
  } finally {
    browser.close()
  }
})

test('theme runtime rejects malformed core colors atomically', () => {
  const browser = new Window()
  try {
    assert.throws(() => applyEditorTheme(browser.document, {
      workspace: '#010203',
      ink: 'black',
    }), /invalid/u)
    assert.equal(browser.document.documentElement.style.getPropertyValue('--workspace'), '')
  } finally {
    browser.close()
  }
})
