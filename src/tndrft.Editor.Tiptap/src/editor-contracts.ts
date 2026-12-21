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
    documentHost: { receive: (message: EditorEnvelope) => void }
    editorPlugins?: Array<{
      pluginId: string
      extensions?: unknown[]
      createExtensions?: (api: Record<string, unknown>) => unknown[]
    }>
    __editorPluginNodeTypes?: string[]
    __editorPluginBlockNodeTypes?: string[]
    __editorPluginInlineNodeTypes?: string[]
    __editorPluginBootstrapErrors?: Array<{
      message?: string
      filename?: string
      line?: number
      column?: number
    }>
    __editorQueuedPluginMessages?: Array<{
      pluginId: string
      messageType: string
      data?: unknown
    }>
    editorPluginApi: {
      send: (pluginId: string, messageType: string, data?: unknown) => void
    }
  }
}
