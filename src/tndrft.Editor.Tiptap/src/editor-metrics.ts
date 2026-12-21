import type { EditorTextMetrics } from './editor-status'

export interface MetricsScheduler {
  schedule(action: () => void): number
  cancel(handle: number): void
}

const browserScheduler: MetricsScheduler = {
  schedule: action => window.setTimeout(action, 80),
  cancel: handle => window.clearTimeout(handle),
}

export class EditorMetricsController {
  private pendingHandle: number | null = null
  private metrics: EditorTextMetrics = { wordCount: 0, characterCount: 0 }

  public constructor(
    private readonly compute: () => EditorTextMetrics,
    private readonly changed: (metrics: EditorTextMetrics) => void,
    private readonly scheduler: MetricsScheduler = browserScheduler,
  ) {}

  public get current(): EditorTextMetrics {
    return this.metrics
  }

  public invalidate(): void {
    this.cancelPending()
    this.pendingHandle = this.scheduler.schedule(() => {
      this.pendingHandle = null
      this.rebuild(true)
    })
  }

  public refreshNow(publish = true): void {
    this.cancelPending()
    this.rebuild(publish)
  }

  private rebuild(publish: boolean): void {
    this.metrics = this.compute()
    if (publish) this.changed(this.metrics)
  }

  private cancelPending(): void {
    if (this.pendingHandle === null) return
    this.scheduler.cancel(this.pendingHandle)
    this.pendingHandle = null
  }
}
