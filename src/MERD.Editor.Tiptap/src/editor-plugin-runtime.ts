import { errorMessage, errorStack } from './editor-bridge'
import type { JsonRecord } from './editor-contracts'

export function loadEditorPluginExtensions(
  sdkBase: Readonly<Record<string, unknown>>,
  send: (type: string, payload?: JsonRecord | null) => void,
): any[] {
  const extensions: any[] = []
  for (const plugin of window.merdEditorPlugins ?? []) {
    try {
      const direct = Array.isArray(plugin.extensions) ? plugin.extensions : []
      const pluginSdk = Object.freeze({
        ...sdkBase,
        pluginId: plugin.pluginId,
        send: (messageType: string, data: unknown = null): void =>
          window.merdPluginApi.send(plugin.pluginId, messageType, data),
      })
      const created = typeof plugin.createExtensions === 'function'
        ? plugin.createExtensions(pluginSdk)
        : []
      if (!Array.isArray(created)) throw new Error('createExtensions must return an array.')
      extensions.push(...direct.filter(Boolean), ...created.filter(Boolean))
    } catch (error) {
      send('error', {
        message: `Editor plug-in '${plugin.pluginId}' could not register its extensions: ${errorMessage(error)}`,
        stack: errorStack(error),
        pluginId: plugin.pluginId,
      })
    }
  }
  return extensions
}
