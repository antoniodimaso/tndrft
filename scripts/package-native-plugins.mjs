import { copyFile, cp, mkdir, readFile, readdir, rm, stat } from 'node:fs/promises'
import { dirname, join, resolve, sep } from 'node:path'

const configuration = process.argv[2]
const outputRoot = process.argv[3]
if (!configuration || !outputRoot) {
  throw new Error('Usage: node scripts/package-native-plugins.mjs <Configuration> <OutputDirectory>')
}

const repositoryRoot = resolve(import.meta.dirname, '..')
const sourceRoot = join(repositoryRoot, 'src', 'tndrft.Plugins')
const resolvedOutput = resolve(repositoryRoot, outputRoot)
const pluginsOutput = resolve(resolvedOutput, 'plugins')
const sharedAssemblies = new Set([
  'tndrft.dll',
  'tndrft.Application.dll',
  'tndrft.Domain.dll',
  'tndrft.Editor.Contracts.dll',
  'tndrft.Extensibility.dll',
  'tndrft.Infrastructure.dll',
  'tndrft.Presentation.dll',
  'tndrft.UI.Contracts.dll',
  'tndrft.Kernel.dll',
  'tndrft.Plugin.SDK.dll',
  'tndrft.Plugin.UI.Contracts.dll',
  'tndrft.ImportExport.Contracts.dll',
  'tndrft.Extensibility.Contracts.dll'
])

function isSharedAssembly(name) {
  return sharedAssemblies.has(name)
    || name === 'Avalonia.dll'
    || name.startsWith('Avalonia.')
    || name.startsWith('CommunityToolkit.')
    || name.startsWith('MicroCom.')
}
if (!pluginsOutput.startsWith(resolvedOutput + sep)) {
  throw new Error(`Unsafe plug-in output path: ${pluginsOutput}`)
}

await rm(pluginsOutput, { recursive: true, force: true })
await mkdir(pluginsOutput, { recursive: true })

for (const directory of (await readdir(sourceRoot, { withFileTypes: true })).filter(entry => entry.isDirectory())) {
  const packageRoot = join(sourceRoot, directory.name)
  const manifestPath = join(packageRoot, 'plugin.json')
  try {
    if (!(await stat(manifestPath)).isFile()) continue
  } catch (error) {
    if (error?.code !== 'ENOENT') throw error
    continue
  }

  const manifest = JSON.parse(await readFile(manifestPath, 'utf8'))
  const pluginId = String(manifest.id ?? '')
  const assemblyName = String(manifest.entryPoint?.assembly ?? '')
  if (!/^[A-Za-z0-9][A-Za-z0-9._-]*$/.test(pluginId) || !assemblyName.endsWith('.dll')) {
    throw new Error(`Invalid native plug-in manifest: ${manifestPath}`)
  }

  const buildRoot = join(packageRoot, 'bin', configuration, 'net10.0')
  const assemblyPath = join(buildRoot, assemblyName)
  if (!(await stat(assemblyPath)).isFile()) {
    throw new Error(`Native plug-in assembly is missing: ${assemblyPath}`)
  }

  const destination = join(pluginsOutput, pluginId)
  await mkdir(destination, { recursive: true })
  await copyFile(manifestPath, join(destination, 'plugin.json'))
  await copyFile(assemblyPath, join(destination, assemblyName))

  for (const dependency of await readdir(buildRoot, { withFileTypes: true })) {
    if (!dependency.isFile() || !dependency.name.toLowerCase().endsWith('.dll')) continue
    if (isSharedAssembly(dependency.name) || dependency.name === assemblyName) continue
    await copyFile(join(buildRoot, dependency.name), join(destination, dependency.name))
    if (configuration !== 'Release') {
      const symbols = join(buildRoot, dependency.name.replace(/\.dll$/i, '.pdb'))
      try {
        if ((await stat(symbols)).isFile()) await copyFile(symbols, join(destination, dependency.name.replace(/\.dll$/i, '.pdb')))
      } catch (error) {
        if (error?.code !== 'ENOENT') throw error
      }
    }
  }

  const optionalExtensions = configuration === 'Release' ? ['.deps.json'] : ['.deps.json', '.pdb']
  for (const extension of optionalExtensions) {
    const optionalPath = join(buildRoot, assemblyName.replace(/\.dll$/i, extension))
    try {
      if ((await stat(optionalPath)).isFile()) await copyFile(optionalPath, join(destination, optionalPath.split(/[\\/]/).pop()))
    } catch (error) {
      if (error?.code !== 'ENOENT') throw error
    }
  }

  const bundlePath = join(packageRoot, 'bundle')
  try {
    if ((await stat(bundlePath)).isDirectory()) {
      await cp(bundlePath, join(destination, 'bundle'), { recursive: true })

      // Editor extensions are declared relative to the plug-in package root.
      // Keep the complete bundle for package-owned resources (for example the
      // Lectern web viewer), while exposing its editor assets at the path the
      // manifest and loader contract resolve.
      const editorPath = join(bundlePath, 'editor')
      if ((await stat(editorPath)).isDirectory()) {
        await cp(editorPath, join(destination, 'editor'), { recursive: true })
      }
    }
  } catch (error) {
    if (error?.code !== 'ENOENT') throw error
  }

  const iconDirectory = join(packageRoot, 'Assets')
  try {
    if ((await stat(iconDirectory)).isDirectory()) {
      await cp(iconDirectory, join(destination, 'Assets'), { recursive: true })
    }
  } catch (error) {
    if (error?.code !== 'ENOENT') throw error
  }

  for (const resourceDirectory of ['LatoFont']) {
    const resourcePath = join(buildRoot, resourceDirectory)
    try {
      if ((await stat(resourcePath)).isDirectory()) {
        await cp(resourcePath, join(destination, resourceDirectory), { recursive: true })
      }
    } catch (error) {
      if (error?.code !== 'ENOENT') throw error
    }
  }
}
