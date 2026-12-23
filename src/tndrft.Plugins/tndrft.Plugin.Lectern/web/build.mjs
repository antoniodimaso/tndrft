import { build } from 'esbuild'
import { cp, mkdir, readFile, rm } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { writeWebNotices } from '../../../../scripts/write-web-notices.mjs'

const root = dirname(fileURLToPath(import.meta.url))
const bundle = resolve(root, '..', 'bundle')
const packageJson = JSON.parse(await readFile(resolve(root, 'package.json'), 'utf8'))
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

await rm(bundle, { recursive: true, force: true })
await mkdir(bundle, { recursive: true })

const assetLoaders = {
  '.woff': 'file',
  '.woff2': 'file',
  '.ttf': 'file',
  '.svg': 'file',
  '.gif': 'file',
  '.png': 'file',
}

const viewerBuild = await build({
  absWorkingDir: root,
  metafile: true,
  bundle: true,
  platform: 'browser',
  target: ['chrome70'],
  minify: false,
  legalComments: 'eof',
  loader: assetLoaders,
  assetNames: 'assets/[name]-[hash]',
  entryPoints: [resolve(root, 'src/lectern.ts')],
  outfile: resolve(bundle, 'lectern.js'),
  format: 'iife',
})

const workerBuild = await build({
  absWorkingDir: root,
  metafile: true,
  bundle: true,
  platform: 'browser',
  target: ['chrome70'],
  minify: false,
  legalComments: 'eof',
  banner: { js: workerPolyfills },
  entryPoints: [workerEntry],
  outfile: resolve(bundle, 'pdf.worker.mjs'),
  format: 'esm',
})

await cp(resolve(root, 'src/lectern.html'), resolve(bundle, 'lectern.html'))
await cp(resolve(root, 'src/lectern-bootstrap.js'), resolve(bundle, 'lectern-bootstrap.js'))
await cp(resolve(root, 'node_modules/pdfjs-dist/cmaps'), resolve(bundle, 'cmaps'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/iccs'), resolve(bundle, 'iccs'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/standard_fonts'), resolve(bundle, 'standard_fonts'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/wasm'), resolve(bundle, 'wasm'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/legacy/web/images'), resolve(bundle, 'images'), { recursive: true })
await cp(resolve(root, 'node_modules/pdfjs-dist/LICENSE'), resolve(bundle, 'PDFJS-LICENSE'))
await cp(resolve(root, 'licenses'), resolve(bundle, 'licenses'), { recursive: true })
await writeWebNotices(root, bundle, [viewerBuild, workerBuild])

console.log(`Lectern web bundle built in ${bundle} using ${packageJson.name}`)
