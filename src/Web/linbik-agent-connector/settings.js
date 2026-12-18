import { readFileSync } from 'node:fs'

const { version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8'))
export const identity = { name: 'linbik', version }
export const timeout = Number(process.env.LINBIK_AGENT_TIMEOUT_MS ?? 40000)
if (!Number.isInteger(timeout) || timeout < 500 || timeout > 300000) {
  throw new Error('LINBIK_AGENT_TIMEOUT_MS must be between 500 and 300000.')
}
export const unknown = 'Result unknown. Check remote state before retrying.'
