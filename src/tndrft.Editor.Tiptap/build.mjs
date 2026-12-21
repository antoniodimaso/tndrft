import { build } from 'esbuild'
import { cp, mkdir, readFile, rm, writeFile } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = dirname(fileURLToPath(import.meta.url))
const dist = resolve(root, 'dist')
const packageJson = JSON.parse(await readFile(resolve(root, 'package.json'), 'utf8'))
const applicationVersion = String(packageJson.version)
const editorProtocolSource = await readFile(resolve(root, '..', 'tndrft.Editor.Contracts', 'EditorProtocol.cs'), 'utf8')
const protocolVersionMatch = editorProtocolSource.match(/CurrentVersion\s*=\s*(\d+)\s*;/u)
if (!protocolVersionMatch) throw new Error('Could not read the editor protocol version from tndrft.Editor.Contracts.')
const editorProtocolVersion = Number(protocolVersionMatch[1])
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
    __TNDRFT_VERSION__: JSON.stringify(applicationVersion),
    __TNDRFT_PROTOCOL_VERSION__: JSON.stringify(editorProtocolVersion),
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





await cp(resolve(root, 'src/index.html'), resolve(dist, 'index.html'))
console.log(`tndrft editor bundle built in ${dist}`)
