import { build } from 'esbuild'
import { cp, mkdir, rm } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = dirname(fileURLToPath(import.meta.url))
const dist = resolve(root, 'dist')
await rm(dist, { recursive: true, force: true })
await mkdir(dist, { recursive: true })

await build({
  entryPoints: [resolve(root, 'src/editor.ts')],
  bundle: true,
  outfile: resolve(dist, 'editor.js'),
  format: 'iife',
  platform: 'browser',
  target: ['chrome109', 'safari16', 'firefox115'],
  minify: true,
  legalComments: 'none',
  loader: {
    '.woff': 'file',
    '.woff2': 'file',
    '.ttf': 'file'
  },
  assetNames: 'assets/[name]-[hash]'
})

await cp(resolve(root, 'src/index.html'), resolve(dist, 'index.html'))
console.log(`MERD Tiptap editor built in ${dist}`)
