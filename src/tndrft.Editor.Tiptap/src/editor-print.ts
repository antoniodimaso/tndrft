let pageStyle: HTMLStyleElement | undefined

export function configurePrintPage(width: string, height: string): void {
  if (!pageStyle) {
    pageStyle = document.createElement('style')
    document.head.append(pageStyle)
  }
  pageStyle.textContent = `@page {
    size: ${width} ${height};
    margin: 0;
    background: var(--document-page-background, var(--page-background));
  }`
}

export async function waitForPrintContent(content: HTMLElement): Promise<void> {
  // Lay out the content before waiting for fonts so the browser discovers all faces in use.
  void content.offsetHeight
  await Promise.all([
    document.fonts.ready,
    ...Array.from(content.querySelectorAll<HTMLImageElement>('img:not([data-editor-interactive] *)'), async image => {
      if (!image.getAttribute('src')) throw new Error('An image has no printable source.')
      await image.decode()
    }),
  ])
  if (content.querySelector('[data-editor-print-error], .tndrft-plugin-placeholder, .tndrft-plugin-inline')) {
    throw new Error('The page contains content that the editor could not render for printing.')
  }
  if (content.scrollWidth > content.clientWidth + 2) {
    throw new Error('The page contains content wider than its printable area.')
  }
}
