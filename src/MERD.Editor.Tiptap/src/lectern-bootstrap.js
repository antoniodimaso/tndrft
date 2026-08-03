(() => {
  if (typeof Promise.withResolvers !== 'function') {
    Promise.withResolvers = () => {
      let resolve
      let reject
      const promise = new Promise((res, rej) => { resolve = res; reject = rej })
      return { promise, resolve, reject }
    }
  }
  if (typeof Promise.try !== 'function') {
    Promise.try = callback => new Promise(resolve => resolve(callback()))
  }
  if (typeof URL.canParse !== 'function') {
    URL.canParse = (value, base) => {
      try { new URL(value, base); return true } catch { return false }
    }
  }
  if (typeof URL.parse !== 'function') {
    URL.parse = (value, base) => {
      try { return new URL(value, base) } catch { return null }
    }
  }

  const describe = value => {
    if (value instanceof Error) return value.stack || value.message
    if (value && typeof value === 'object' && 'message' in value) return String(value.message)
    return String(value || 'Unknown Lectern error')
  }

  const send = (type, message) => {
    try {
      if (typeof window.invokeCSharpAction === 'function') {
        window.invokeCSharpAction(JSON.stringify({ type, message }))
      }
    } catch {
      // The native bridge may not be installed yet. The visible error remains.
    }
  }

  const showFatal = value => {
    const message = describe(value)
    window.__lecternFatalMessage = message
    const empty = document.getElementById('emptyState')
    const loading = document.getElementById('loadingState')
    const error = document.getElementById('errorState')
    if (empty) empty.classList.add('hidden')
    if (loading) loading.classList.add('hidden')
    if (error) error.classList.remove('hidden')
    const detail = document.getElementById('errorDetail')
    if (detail) detail.textContent = message
    send('boot-error', message)
  }

  window.__lecternShowFatalError = showFatal
  window.addEventListener('error', event => showFatal(event.error || event.message))
  window.addEventListener('unhandledrejection', event => showFatal(event.reason))
})()
