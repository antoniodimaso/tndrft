import { readdir, readFile, writeFile } from 'node:fs/promises'
import { join, resolve } from 'node:path'

export async function writeWebNotices(projectRoot, outputRoot, builds) {
  const packageRoots = new Set()
  for (const { metafile } of builds) {
    for (const { inputs } of Object.values(metafile.outputs)) {
      for (const input of Object.keys(inputs)) {
        const parts = input.split('/')
        const modules = parts.lastIndexOf('node_modules')
        if (modules < 0) continue
        const packageParts = parts[modules + 1].startsWith('@') ? 2 : 1
        packageRoots.add(resolve(projectRoot, ...parts.slice(0, modules + 1 + packageParts)))
      }
    }
  }

  const sections = []
  for (const packageRoot of [...packageRoots].sort()) {
    const { name, version } = JSON.parse(await readFile(join(packageRoot, 'package.json'), 'utf8'))
    const files = (await readdir(packageRoot)).sort()
    const licenses = files.filter(file => /^(?:licen[cs]es?|copying)(?:\.|$)/i.test(file))
    if (licenses.length === 0) throw new Error(`The bundled npm package ${name}@${version} has no license file.`)
    const notices = files.filter(file => /^(?:notice|third[-_ ]?party[-_ ]?notices?)(?:\.|$)/i.test(file))
    const texts = await Promise.all([...licenses, ...notices].map(async file => {
      const text = (await readFile(join(packageRoot, file), 'utf8')).trim()
      if (!text) throw new Error(`The npm notice ${name}@${version}/${file} is empty.`)
      return `--- ${file} ---\n${text}`
    }))
    sections.push(`=== ${name}@${version} ===\n\n${texts.join('\n\n')}`)
  }

  await writeFile(join(outputRoot, 'THIRD-PARTY-NOTICES.txt'), sections.join('\n\n') + '\n')
}
