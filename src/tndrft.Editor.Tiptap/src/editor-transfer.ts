import { BinaryTransferBuffer, TextTransferBuffer } from './transfer-buffer'
import type { JsonRecord } from './editor-contracts'

const maxTransferCharacters = 16 * 1024 * 1024
const maxAssetBytes = 64 * 1024 * 1024

export class EditorTransferRuntime {
  private readonly assetSources = new Map<string, string>()
  private readonly pendingAssets = new BinaryTransferBuffer<{
    assetId: string
    mediaType: string
  }>(4, maxAssetBytes)
  private readonly pendingDocuments = new TextTransferBuffer<null>(1, maxTransferCharacters)

  public constructor(private readonly loadDocument: (payload: JsonRecord) => void) {}

  public getAssetSource(assetId: string): string | null {
    return this.assetSources.get(assetId) ?? null
  }

  public registerPayloadAssets(payload: JsonRecord): void {
    const assets = (payload.assets ?? {}) as Record<string, unknown>
    for (const [key, value] of Object.entries(assets)) {
      if (typeof value === 'string') this.installAssetSource(key, value)
    }
  }

  public clear(): void {
    this.pendingDocuments.clear()
    this.pendingAssets.clear()
    for (const source of this.assetSources.values()) {
      if (source.startsWith('blob:')) URL.revokeObjectURL(source)
    }
    this.assetSources.clear()
  }

  public beginDocument(payload: JsonRecord): void {
    const transferId = requiredTransferString(payload, 'transferId')
    const retained = payload.retainedAssetIds ?? []
    if (!Array.isArray(retained) || retained.some(id => typeof id !== 'string')) {
      throw new Error('Editor received invalid retained asset identifiers.')
    }
    this.pendingDocuments.clear()
    this.pendingAssets.clear()
    const retainedIds = new Set(retained)
    for (const [assetId, source] of this.assetSources) {
      if (retainedIds.has(assetId)) continue
      if (source.startsWith('blob:')) URL.revokeObjectURL(source)
      this.assetSources.delete(assetId)
    }
    this.pendingDocuments.begin(transferId, null)
  }

  public appendDocument(payload: JsonRecord): void {
    const transferId = requiredTransferString(payload, 'transferId')
    const chunk = typeof payload.chunk === 'string' ? payload.chunk : null
    if (chunk === null) throw new Error('Editor received an invalid document transfer chunk.')
    this.pendingDocuments.append(transferId, chunk)
  }

  public commitDocument(payload: JsonRecord): void {
    const transferId = requiredTransferString(payload, 'transferId')
    const transfer = this.pendingDocuments.commit(transferId)
    const parsed = JSON.parse(transfer.text) as unknown
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      throw new Error('Editor received an invalid document payload.')
    }
    this.loadDocument(parsed as JsonRecord)
  }

  public beginAsset(payload: JsonRecord): void {
    const transferId = requiredTransferString(payload, 'transferId')
    const assetId = requiredTransferString(payload, 'assetId')
    const prefix = typeof payload.prefix === 'string' ? payload.prefix : ''
    this.pendingAssets.begin(transferId, {
      assetId,
      mediaType: transferredAssetMediaType(prefix),
    })
  }

  public appendAsset(payload: JsonRecord): void {
    const transferId = requiredTransferString(payload, 'transferId')
    const chunk = typeof payload.chunk === 'string' ? payload.chunk : null
    if (chunk === null) throw new Error('Editor received an invalid asset transfer chunk.')
    this.pendingAssets.appendBase64(transferId, chunk)
  }

  public commitAsset(payload: JsonRecord): void {
    const transferId = requiredTransferString(payload, 'transferId')
    const transfer = this.pendingAssets.commit(transferId)
    this.replaceAssetSource(
      transfer.metadata.assetId,
      URL.createObjectURL(new Blob([...transfer.chunks], { type: transfer.metadata.mediaType })),
    )
  }

  private installAssetSource(assetId: string, source: string): void {
    const match = /^data:([^;,]+);base64,(.*)$/su.exec(source)
    if (!match) {
      this.replaceAssetSource(assetId, source)
      return
    }
    const mediaType = match[1] ?? 'application/octet-stream'
    const encoded = match[2] ?? ''
    const binary = atob(encoded)
    const bytes = new Uint8Array(binary.length)
    for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index)
    this.replaceAssetSource(assetId, URL.createObjectURL(new Blob([bytes], { type: mediaType })))
  }

  private replaceAssetSource(assetId: string, source: string): void {
    const previous = this.assetSources.get(assetId)
    if (previous?.startsWith('blob:')) URL.revokeObjectURL(previous)
    this.assetSources.set(assetId, source)
  }
}

export function requiredTransferString(payload: JsonRecord, name: string): string {
  const value = payload[name]
  if (typeof value !== 'string' || !value.trim()) {
    throw new Error(`Editor transfer is missing ${name}.`)
  }
  return value
}

function transferredAssetMediaType(prefix: string): string {
  const match = /^data:([^;,]+);base64,$/u.exec(prefix)
  if (!match) throw new Error('Editor received an invalid asset transfer prefix.')
  return match[1] ?? 'application/octet-stream'
}
