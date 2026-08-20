export type PluginEnvelopeContext = Readonly<{ pageId: string | null; generation: number }>

export const stalePluginMessageError = 'The plug-in message targets a stale editor page or generation.'

export function isStalePluginMessageError(value: unknown): boolean {
  return value instanceof Error
    ? value.message === stalePluginMessageError
    : String(value) === stalePluginMessageError
}

const identifier = /^[A-Za-z][A-Za-z0-9._-]{0,127}$/u

export function createPluginEnvelope(
  pluginId: string,
  messageType: string,
  data: unknown,
  context: PluginEnvelopeContext,
  messageId: string,
): Record<string, unknown> {
  if (!identifier.test(pluginId) || !identifier.test(messageType)) {
    throw new Error('Plug-in messages require valid pluginId and messageType identifiers.')
  }
  if (!messageId.trim() || !context.pageId || context.generation < 0) {
    throw new Error('Plug-in messages require message, page and generation identities.')
  }
  return {
    pluginId,
    messageType,
    contractVersion: 1,
    messageId,
    pageId: context.pageId,
    generation: context.generation,
    data,
  }
}

export function targetsCurrentEditor(
  envelope: Record<string, unknown>,
  context: PluginEnvelopeContext,
): boolean {
  return envelope.contractVersion === 1
    && typeof envelope.messageId === 'string'
    && envelope.messageId.length > 0
    && envelope.pageId === context.pageId
    && envelope.generation === context.generation
}
