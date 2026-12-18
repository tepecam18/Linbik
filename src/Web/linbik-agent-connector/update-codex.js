import { readFileSync, writeFileSync, renameSync, unlinkSync } from 'node:fs'
import { homedir } from 'node:os'
import { join, resolve } from 'node:path'

const { name, version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8'))
const app = resolve(process.argv[2] ?? '../../../../ptts/src/Clients/Linbik.App')
const filename = name + '-' + version + '.tgz'
const local = readFileSync(join(app, 'public/downloads', filename))
const url = 'https://linbik.com/downloads/' + filename
const response = await fetch(url, { redirect: 'error', signal: AbortSignal.timeout(15000) })
if (!response.ok || !local.equals(new Uint8Array(await response.arrayBuffer()))) {
  throw new Error('Published connector differs from local archive. Codex configuration unchanged.')
}

const config = join(process.env.CODEX_HOME || join(homedir(), '.codex'), 'config.toml')
const original = readFileSync(config, 'utf8')
let selected = false
let matches = 0
const updated = original.split('\n').map(line => {
  if (/^\s*\[/.test(line)) selected = /^\s*\[mcp_servers\.(linbik|leptudo)\]\s*(#.*)?$/.test(line)
  if (!selected || !/^\s*args\s*=/.test(line)) return line
  return line.replace(/https:\/\/linbik\.com\/downloads\/linbik-agent-connector-[\d.]+\.tgz(?=["'])/g, () => {
    matches++
    return url
  })
}).join('\n')
if (!matches) throw new Error('No matching Codex connector arguments found.')
if (updated !== original) {
  const temp = config + '.' + process.pid + '.tmp'
  writeFileSync(temp, updated, { mode: 0o600, flag: 'wx' })
  try {
    if (readFileSync(config, 'utf8') !== original) throw new Error('Configuration changed during update.')
    renameSync(temp, config)
  } catch (err) {
    unlinkSync(temp)
    throw err
  }
}
console.log('Verified connector %s for %d Codex configuration(s). Restart Codex to load it.', version, matches)
