export type CompletedTextTransfer<T> = Readonly<{ metadata: T; text: string }>

export class TextTransferBuffer<T> {
  private readonly transfers = new Map<string, { metadata: T; chunks: string[]; length: number }>()
  private totalCharacters = 0

  constructor(
    private readonly maximumTransfers: number,
    private readonly maximumCharacters: number,
  ) {
    if (maximumTransfers < 1 || maximumCharacters < 1) throw new RangeError('Transfer limits must be positive.')
  }

  begin(transferId: string, metadata: T, initialCharacters = 0): void {
    if (!transferId.trim()) throw new Error('Transfer identifier is required.')
    if (initialCharacters < 0 || initialCharacters > this.maximumCharacters) throw new Error('Transfer is too large.')
    if (this.transfers.has(transferId)) throw new Error('Transfer already exists.')
    if (this.transfers.size >= this.maximumTransfers) throw new Error('Too many concurrent transfers.')
    if (initialCharacters > this.maximumCharacters - this.totalCharacters) throw new Error('Transfer is too large.')
    this.transfers.set(transferId, { metadata, chunks: [], length: initialCharacters })
    this.totalCharacters += initialCharacters
  }

  append(transferId: string, chunk: string): void {
    const transfer = this.transfers.get(transferId)
    if (!transfer) throw new Error('Transfer is unknown.')
    if (chunk.length > this.maximumCharacters - transfer.length
      || chunk.length > this.maximumCharacters - this.totalCharacters) {
      this.transfers.delete(transferId)
      this.totalCharacters -= transfer.length
      throw new Error('Transfer is too large.')
    }
    transfer.length += chunk.length
    this.totalCharacters += chunk.length
    transfer.chunks.push(chunk)
  }

  commit(transferId: string): CompletedTextTransfer<T> {
    const transfer = this.transfers.get(transferId)
    if (!transfer) throw new Error('Transfer is unknown.')
    this.transfers.delete(transferId)
    this.totalCharacters -= transfer.length
    return { metadata: transfer.metadata, text: transfer.chunks.join('') }
  }

  clear(): void {
    this.transfers.clear()
    this.totalCharacters = 0
  }
}

export type CompletedBinaryTransfer<T> = Readonly<{ metadata: T; chunks: readonly Uint8Array<ArrayBuffer>[] }>

export class BinaryTransferBuffer<T> {
  private readonly transfers = new Map<string, {
    metadata: T
    chunks: Uint8Array<ArrayBuffer>[]
    length: number
  }>()
  private totalBytes = 0

  constructor(
    private readonly maximumTransfers: number,
    private readonly maximumBytes: number,
  ) {
    if (maximumTransfers < 1 || maximumBytes < 1) throw new RangeError('Transfer limits must be positive.')
  }

  begin(transferId: string, metadata: T): void {
    if (!transferId.trim()) throw new Error('Transfer identifier is required.')
    if (this.transfers.has(transferId)) throw new Error('Transfer already exists.')
    if (this.transfers.size >= this.maximumTransfers) throw new Error('Too many concurrent transfers.')
    this.transfers.set(transferId, { metadata, chunks: [], length: 0 })
  }

  appendBase64(transferId: string, encoded: string): void {
    const transfer = this.transfers.get(transferId)
    if (!transfer) throw new Error('Transfer is unknown.')

    let binary: string
    try {
      binary = atob(encoded)
    } catch {
      this.remove(transferId, transfer)
      throw new Error('Transfer contains invalid base64 data.')
    }
    if (binary.length > this.maximumBytes - transfer.length
      || binary.length > this.maximumBytes - this.totalBytes) {
      this.remove(transferId, transfer)
      throw new Error('Transfer is too large.')
    }

    const bytes: Uint8Array<ArrayBuffer> = new Uint8Array(binary.length)
    for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index)
    transfer.chunks.push(bytes)
    transfer.length += bytes.length
    this.totalBytes += bytes.length
  }

  commit(transferId: string): CompletedBinaryTransfer<T> {
    const transfer = this.transfers.get(transferId)
    if (!transfer) throw new Error('Transfer is unknown.')
    this.remove(transferId, transfer)
    return { metadata: transfer.metadata, chunks: transfer.chunks }
  }

  clear(): void {
    this.transfers.clear()
    this.totalBytes = 0
  }

  private remove(transferId: string, transfer: { length: number }): void {
    this.transfers.delete(transferId)
    this.totalBytes -= transfer.length
  }
}
