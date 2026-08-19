export type JsonRecord = Record<string, unknown>

export type EditorEnvelope = {
  type: string
  payload?: JsonRecord | null
  version?: number
  messageId?: string | null
}

export type EditorContext = {
  pageId: string | null
  generation: number
}

declare global {
  interface Window {
    invokeCSharpAction?: (message: string) => void
    merdHost: { receive: (message: EditorEnvelope) => void }
    merdEditorPlugins?: Array<{
      pluginId: string
      extensions?: unknown[]
      createExtensions?: (api: Record<string, unknown>) => unknown[]
    }>
    __merdPluginNodeTypes?: string[]
    __merdPluginBlockNodeTypes?: string[]
    __merdPluginInlineNodeTypes?: string[]
    __merdPluginBootstrapErrors?: Array<{
      message?: string
      filename?: string
      line?: number
      column?: number
    }>
    __merdQueuedPluginMessages?: Array<{
      pluginId: string
      messageType: string
      data?: unknown
    }>
    merdPluginApi: {
      send: (pluginId: string, messageType: string, data?: unknown) => void
    }
  }
}
