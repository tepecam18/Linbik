import { execFileSync } from 'node:child_process'
import { copyFileSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { createHash } from 'node:crypto'

// Run via npm so npm_execpath uses the same npm installation on Windows and Unix.
const app = resolve(process.argv[2] ?? '../../../../ptts/src/Clients/Linbik.App')
const setup = join(app, 'app/components/AgentConnectionSetup.vue')
const source = readFileSync(setup, 'utf8')
const { name, version } = JSON.parse(readFileSync('package.json', 'utf8'))
const filename = name + '-' + version + '.tgz'
const pattern = /\/downloads\/linbik-agent-connector-[\d.]+\.tgz/g
if (source.match(pattern)?.length !== 1) throw new Error('Expected one connector URL in ' + setup)
const updated = source.replace(pattern, '/downloads/' + filename)
const temp = mkdtempSync(resolve('node_modules/.connector-pack-'))
try {
  execFileSync(process.execPath, [process.env.npm_execpath, 'pack', '--pack-destination', temp], { stdio: 'inherit' })
  const archive = join(temp, filename)
  execFileSync('tar', ['-xzf', archive, '-C', temp])
  execFileSync(process.execPath, ['--test', 'connector.test.js'], {
    stdio: 'inherit',
    env: { ...process.env, TEST_CONNECTOR_PATH: join(temp, 'package/connector.js') }
  })
  copyFileSync(archive, join(app, 'public/downloads', filename))
  if (source !== updated) writeFileSync(setup, updated)
  console.log(filename, 'SHA256', createHash('sha256').update(readFileSync(archive)).digest('hex'))
} finally {
  rmSync(temp, { recursive: true, force: true })
}
