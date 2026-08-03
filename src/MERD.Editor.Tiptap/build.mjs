import { build } from 'esbuild'
import { cp, mkdir, readFile, rm, writeFile } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = dirname(fileURLToPath(import.meta.url))
const dist = resolve(root, 'dist')
const packageJson = JSON.parse(await readFile(resolve(root, 'package.json'), 'utf8'))
const applicationVersion = String(packageJson.version)
const editorProtocolSource = await readFile(resolve(root, '..', 'MERD.Editor.Contracts', 'EditorProtocol.cs'), 'utf8')
const protocolVersionMatch = editorProtocolSource.match(/CurrentVersion\s*=\s*(\d+)\s*;/u)
if (!protocolVersionMatch) throw new Error('Could not read the editor protocol version from MERD.Editor.Contracts.')
const editorProtocolVersion = Number(protocolVersionMatch[1])
const workerEntry = resolve(root, 'node_modules/pdfjs-dist/legacy/build/pdf.worker.mjs')
const workerPolyfills = `
if (typeof Promise.withResolvers !== 'function') {
  Promise.withResolvers = function () {
    let resolve, reject;
    const promise = new Promise((res, rej) => { resolve = res; reject = rej; });
    return { promise, resolve, reject };
  };
}
if (typeof Promise.try !== 'function') {
  Promise.try = callback => new Promise(resolve => resolve(callback()));
}
if (typeof URL.canParse !== 'function') {
  URL.canParse = (value, base) => { try { new URL(value, base); return true; } catch { return false; } };
}
if (typeof URL.parse !== 'function') {
  URL.parse = (value, base) => { try { return new URL(value, base); } catch { return null; } };
}
`

await rm(dist, { recursive: true, force: true })
await mkdir(dist, { recursive: true })

const assetLoaders = {
  '.woff': 'file',
  '.woff2': 'file',
  '.ttf': 'file',
  '.svg': 'file',
  '.gif': 'file',
  '.png': 'file',
}

const common = {
  bundle: true,
  platform: 'browser',
  target: ['chrome109', 'safari16', 'firefox115'],
  minify: true,
  legalComments: 'none',
  define: {
    __MERD_VERSION__: JSON.stringify(applicationVersion),
    __MERD_PROTOCOL_VERSION__: JSON.stringify(editorProtocolVersion),
  },
  loader: assetLoaders,
  assetNames: 'assets/[name]-[hash]',
}

await build({
  ...common,
  entryPoints: [resolve(root, 'src/editor.ts')],
  outfile: resolve(dist, 'editor.js'),
  format: 'iife',
})

// NativeWebView can run on a browser engine older than the desktop browser
// installed on the machine. Build Lectern conservatively and leave it
// unminified: this avoids fragile private-field rewriting and produces useful
// line numbers if the embedded engine reports a JavaScript error.
await build({
  ...common,
  target: ['chrome70'],
  minify: false,
  entryPoints: [resolve(root, 'src/lectern.ts')],
  outfile: resolve(dist, 'lectern.js'),
  format: 'iife',
})

// Transpile the PDF.js worker separately. It is embedded in the HTML as Base64
// data (not executable inline JavaScript), then turned into a Blob URL by
// lectern.js. Keeping a file copy provides a diagnostic fallback.
const workerOutput = resolve(dist, 'pdf.worker.mjs')
await build({
  bundle: true,
  platform: 'browser',
  target: ['chrome70'],
  minify: false,
  legalComments: 'none',
  banner: { js: workerPolyfills },
  entryPoints: [workerEntry],
  outfile: workerOutput,
  format: 'esm',
})

await cp(resolve(root, 'src/index.html'), resolve(dist, 'index.html'))
await cp(resolve(root, 'src/lectern-bootstrap.js'), resolve(dist, 'lectern-bootstrap.js'))

const lecternTemplate = await readFile(resolve(root, 'src/lectern.html'), 'utf8')
const workerBase64 = (await readFile(workerOutput)).toString('base64')
const workerPlaceholder = '/*__PDF_WORKER_BASE64__*/'
if (!lecternTemplate.includes(workerPlaceholder)) {
  throw new Error('The embedded PDF worker placeholder is missing from lectern.html.')
}
await writeFile(
  resolve(dist, 'lectern.html'),
  lecternTemplate.replace(workerPlaceholder, workerBase64),
  'utf8',
)

await cp(resolve(root, 'node_modules/pdfjs-dist/cmaps'), resolve(dist, 'cmaps'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/iccs'), resolve(dist, 'iccs'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/standard_fonts'), resolve(dist, 'standard_fonts'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/wasm'), resolve(dist, 'wasm'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/legacy/web/images'), resolve(dist, 'images'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/LICENSE'), resolve(dist, 'PDFJS-LICENSE'))
console.log(`MERD web editors built in ${dist}`)
