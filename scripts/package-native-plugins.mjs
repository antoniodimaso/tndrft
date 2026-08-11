import { copyFile, cp, mkdir, readFile, readdir, rm, stat } from 'node:fs/promises'
import { dirname, join, resolve, sep } from 'node:path'

const configuration = process.argv[2]
const outputRoot = process.argv[3]
if (!configuration || !outputRoot) {
  throw new Error('Usage: node scripts/package-native-plugins.mjs <Configuration> <OutputDirectory>')
}

const repositoryRoot = resolve(import.meta.dirname, '..')
const sourceRoot = join(repositoryRoot, 'src', 'MERD.Plugins')
const resolvedOutput = resolve(repositoryRoot, outputRoot)
const pluginsOutput = resolve(resolvedOutput, 'plugins')
const sharedAssemblies = new Set([
  'MERD.dll',
  'MERD.Application.dll',
  'MERD.Domain.dll',
  'MERD.Editor.Contracts.dll',
  'MERD.Extensibility.dll',
  'MERD.Infrastructure.dll',
  'MERD.Plugin.Contracts.dll',
  'MERD.Presentation.dll',
  'MERD.UI.Contracts.dll'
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
  } catch {
    continue
  }

  const manifest = JSON.parse(await readFile(manifestPath, 'utf8'))
  const pluginId = String(manifest.id ?? '')
  const assemblyName = String(manifest.entryPoint?.assembly ?? '')
  if (!/^[A-Za-z0-9][A-Za-z0-9._:-]*$/.test(pluginId) || !assemblyName.endsWith('.dll')) {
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
      } catch {
        // Third-party dependencies usually do not ship symbols.
      }
    }
  }

  const optionalExtensions = configuration === 'Release' ? ['.deps.json'] : ['.deps.json', '.pdb']
  for (const extension of optionalExtensions) {
    const optionalPath = join(buildRoot, assemblyName.replace(/\.dll$/i, extension))
    try {
      if ((await stat(optionalPath)).isFile()) await copyFile(optionalPath, join(destination, optionalPath.split(/[\\/]/).pop()))
    } catch {
      // Optional diagnostics/dependency metadata may not be emitted in every configuration.
    }
  }

  const bundlePath = join(packageRoot, 'bundle')
  try {
    if ((await stat(bundlePath)).isDirectory()) await cp(bundlePath, destination, { recursive: true })
  } catch {
    // Most native plug-ins embed their resources in the assembly.
  }

  const iconDirectory = join(packageRoot, 'Assets')
  try {
    if ((await stat(iconDirectory)).isDirectory()) {
      await cp(iconDirectory, join(destination, 'Assets'), { recursive: true })
    }
  } catch {
    // Plug-ins without package-owned icons do not need an Assets directory.
  }

  for (const resourceDirectory of ['LatoFont']) {
    const resourcePath = join(buildRoot, resourceDirectory)
    try {
      if ((await stat(resourcePath)).isDirectory()) {
        await cp(resourcePath, join(destination, resourceDirectory), { recursive: true })
      }
    } catch {
      // Optional runtime resources are package-specific.
    }
  }
}
