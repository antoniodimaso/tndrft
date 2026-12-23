import { copyFile, mkdir, readdir, readFile } from 'node:fs/promises'
import { dirname, join, resolve } from 'node:path'

const [outputArgument, assetsPath, desktopDepsPath] = process.argv.slice(2)
if (!outputArgument || !assetsPath || !desktopDepsPath) {
  throw new Error('Usage: package-distribution-notices.mjs <publish directory> <desktop project.assets.json> <desktop deps.json>')
}

const repositoryRoot = resolve(import.meta.dirname, '..')
const output = resolve(outputArgument)
const sourceNotices = join(repositoryRoot, 'licenses')
const noticeOutput = join(output, 'licenses')
const readJson = async path => JSON.parse(await readFile(path, 'utf8'))
const { packageFolders } = await readJson(assetsPath)
const catalog = await readJson(join(sourceNotices, 'nuget-notices.json'))

async function copyNotice(source, destination) {
  if (!(await readFile(source, 'utf8')).trim()) throw new Error(`The notice ${source} is empty.`)
  await mkdir(dirname(destination), { recursive: true })
  await copyFile(source, destination)
}

// Plug-in dependencies are read from the manifests that the packager actually shipped.
const manifests = [desktopDepsPath]
const pluginRoot = join(output, 'plugins')
for (const plugin of await readdir(pluginRoot, { withFileTypes: true })) {
  if (!plugin.isDirectory()) continue
  const directory = join(pluginRoot, plugin.name)
  for (const file of await readdir(directory)) {
    if (file.endsWith('.deps.json')) manifests.push(join(directory, file))
  }
}

const packages = new Map()
for (const manifest of manifests) {
  const { runtimeTarget, targets, libraries } = await readJson(manifest)
  for (const [id, assets] of Object.entries(targets[runtimeTarget.name])) {
    const library = libraries[id]
    if (!['package', 'runtimepack'].includes(library.type)) continue
    if (!['runtime', 'native', 'runtimeTargets', 'resources'].some(key => assets[key])) continue
    const packageId = id.replace(/^runtimepack\./, '')
    packages.set(packageId, library.path ?? packageId.toLowerCase())
  }
}

async function inspectPackage(packagePath) {
  for (const folder of Object.keys(packageFolders)) {
    const directory = join(folder, packagePath)
    try {
      return { directory, entries: await readdir(directory, { recursive: true, withFileTypes: true }) }
    } catch (error) {
      if (error.code !== 'ENOENT') throw error
    }
  }
  throw new Error(`The resolved NuGet package ${packagePath} is absent from the restore directories.`)
}

for (const [id, packagePath] of [...packages].sort()) {
  const packageOutput = join(noticeOutput, 'nuget', id)
  const { directory, entries } = await inspectPackage(packagePath)
  const texts = entries.filter(entry => entry.isFile()).map(entry => {
    return join(entry.parentPath, entry.name).slice(directory.length + 1)
  }).filter(file => {
    return /^(?:licen[cs]e|copying|notice|third[-_ ]?party[-_ ]?notices?)(?:\.|$)/i.test(file)
      || /^(?:ExternalDependencyLicenses[/\\]|LatoFont[/\\]OFL\.txt$)/i.test(file)
  })

  const curated = catalog.find(entry => entry.packages.includes(id))?.files ?? []
  if (texts.length === 0 && curated.length === 0) {
    throw new Error(`The distributed NuGet package ${id} has no license or reviewed attribution.`)
  }
  for (const file of texts) await copyNotice(join(directory, file), join(packageOutput, file))
  for (const file of curated) await copyNotice(join(sourceNotices, file), join(packageOutput, file))
}

await copyNotice(join(repositoryRoot, 'LICENSE'), join(output, 'LICENSE'))
await copyNotice(join(repositoryRoot, 'docs', 'THIRD_PARTY_ASSETS.md'), join(output, 'THIRD-PARTY-NOTICES.md'))
await copyNotice(join(sourceNotices, 'Fluent-Icons.txt'), join(noticeOutput, 'Fluent-Icons.txt'))
console.log(`Packaged notices for ${packages.size} distributed NuGet packages.`)
