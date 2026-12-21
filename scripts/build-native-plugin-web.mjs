import { access, readdir, readFile } from 'node:fs/promises'
import { join, resolve } from 'node:path'
import { spawn } from 'node:child_process'

const repositoryRoot = resolve(import.meta.dirname, '..')
const pluginsRoot = join(repositoryRoot, 'src', 'tndrft.Plugins')
const npmCommand = process.platform === 'win32' ? 'npm.cmd' : 'npm'

async function exists(path) {
  try {
    await access(path)
    return true
  } catch (error) {
    if (error?.code === 'ENOENT') return false
    throw error
  }
}

function run(command, arguments_, cwd) {
  return new Promise((resolvePromise, reject) => {
    const executable = process.platform === 'win32' ? (process.env.ComSpec ?? 'cmd.exe') : command
    const childArguments = process.platform === 'win32'
      ? ['/d', '/s', '/c', [command, ...arguments_].join(' ')]
      : arguments_
    const child = spawn(executable, childArguments, { cwd, stdio: 'inherit', shell: false })
    child.on('error', reject)
    child.on('exit', code => {
      if (code === 0) resolvePromise()
      else reject(new Error(`${command} ${arguments_.join(' ')} failed with exit code ${code ?? 'unknown'}.`))
    })
  })
}

const entries = (await readdir(pluginsRoot, { withFileTypes: true }))
  .filter(entry => entry.isDirectory())
  .sort((left, right) => left.name.localeCompare(right.name))

for (const entry of entries) {
  const webRoot = join(pluginsRoot, entry.name, 'web')
  const packagePath = join(webRoot, 'package.json')
  if (!(await exists(packagePath))) continue

  const packageJson = JSON.parse(await readFile(packagePath, 'utf8'))
  console.log(`Building native plug-in web bundle: ${entry.name}`)
  await run(npmCommand, ['ci', '--no-audit', '--no-fund'], webRoot)
  await run(npmCommand, ['run', 'typecheck'], webRoot)
  if (packageJson.scripts?.test) await run(npmCommand, ['test'], webRoot)
  await run(npmCommand, ['run', 'build'], webRoot)
}
