import type { JsonRecord } from './editor-contracts'

const coreVariables: Record<string, string> = {
  workspace: '--workspace',
  page: '--page-background',
  ink: '--ink',
  muted: '--muted',
  subtle: '--subtle',
  surface: '--surface',
  input: '--input',
  border: '--border',
  strongBorder: '--strong-border',
  selection: '--selection',
  selectionText: '--selection-text',
  accent: '--accent',
  accentSubtle: '--accent-subtle',
  danger: '--danger',
  dangerSubtle: '--danger-subtle',
  link: '--link',
  placeholder: '--placeholder',
  shadow: '--shadow',
}

const identifier = /^[A-Za-z0-9][A-Za-z0-9._-]*$/u
const slotIdentifier = /^[a-z][a-z0-9-]*$/u
const color = /^#[0-9a-f]{6}(?:[0-9a-f]{2})?$/iu

export function applyEditorTheme(document: Document, payload: JsonRecord): void {
  const coreUpdates: Array<[string, string]> = []
  for (const [key, variable] of Object.entries(coreVariables)) {
    const value = payload[key]
    if (value === undefined) continue
    if (typeof value !== 'string' || !color.test(value)) {
      throw new Error(`Editor theme color '${key}' is invalid.`)
    }
    coreUpdates.push([variable, value])
  }

  const plugins = payload.plugins
  if (plugins !== undefined && (!plugins || typeof plugins !== 'object' || Array.isArray(plugins))) {
    throw new Error('Plug-in theme palettes must be an object.')
  }

  const rules: string[] = []
  for (const [pluginId, rawSurfaces] of Object.entries((plugins ?? {}) as JsonRecord)) {
    if (!identifier.test(pluginId) || !rawSurfaces || typeof rawSurfaces !== 'object' || Array.isArray(rawSurfaces)) {
      throw new Error(`Plug-in theme '${pluginId}' is invalid.`)
    }
    for (const [surfaceId, rawColors] of Object.entries(rawSurfaces as JsonRecord)) {
      if (!identifier.test(surfaceId) || !rawColors || typeof rawColors !== 'object' || Array.isArray(rawColors)) {
        throw new Error(`Plug-in theme surface '${pluginId}/${surfaceId}' is invalid.`)
      }
      const properties: string[] = []
      for (const [slotId, rawColor] of Object.entries(rawColors as JsonRecord)) {
        if (!slotIdentifier.test(slotId) || typeof rawColor !== 'string' || !color.test(rawColor)) {
          throw new Error(`Plug-in theme color '${pluginId}/${surfaceId}/${slotId}' is invalid.`)
        }
        properties.push(`--plugin-${slotId}:${rawColor}`)
      }
      rules.push(`[data-plugin-id="${pluginId}"][data-plugin-surface="${surfaceId}"]{${properties.join(';')}}`)
    }
  }

  const root = document.documentElement
  for (const [variable, value] of coreUpdates) root.style.setProperty(variable, value)

  if (plugins === undefined) return
  let style = document.querySelector<HTMLStyleElement>('style[data-plugin-theme]')
  if (!style) {
    style = document.createElement('style')
    style.dataset.pluginTheme = 'true'
    document.head.appendChild(style)
  }
  style.textContent = rules.join('\n')
}
