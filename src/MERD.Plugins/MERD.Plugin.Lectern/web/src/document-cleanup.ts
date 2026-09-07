export type CleanupOperation = () => void | Promise<void>

export class LoadGeneration {
  private current = 0

  advance(): number {
    this.current += 1
    return this.current
  }

  isCurrent(generation: number): boolean {
    return generation === this.current
  }

  runIfCurrent(generation: number, operation: () => void): boolean {
    if (!this.isCurrent(generation)) return false
    operation()
    return true
  }
}

export async function runDocumentCleanup(operations: readonly CleanupOperation[]): Promise<void> {
  const failures: unknown[] = []
  for (const operation of operations) {
    try {
      await operation()
    } catch (error) {
      failures.push(error)
    }
  }
  if (failures.length !== 0) {
    throw new AggregateError(failures, 'Lectern could not completely release the previous PDF document.')
  }
}

export function combineOperationAndCleanupFailure(operation: unknown, cleanup: unknown): AggregateError {
  return new AggregateError(
    [operation, cleanup],
    'Lectern failed to open the PDF and could not completely release its intermediate state.',
  )
}
