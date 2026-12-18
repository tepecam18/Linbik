import { createHash } from 'node:crypto'
import { Client } from '@modelcontextprotocol/sdk/client/index.js'
import { StreamableHTTPClientTransport } from '@modelcontextprotocol/sdk/client/streamableHttp.js'

import { identity, timeout, unknown } from './settings.js'
const key = process.env.LINBIK_AGENT_KEY
const issuer = new URL(process.env.LINBIK_AGENT_TOKEN_URL)
const local = ['localhost', '127.0.0.1', '[::1]'].includes(issuer.hostname)
if (!key?.trim() || issuer.username || issuer.password ||
    !(issuer.protocol === 'https:' || (issuer.protocol === 'http:' && local))) {
  throw new Error('Configure LINBIK_AGENT_KEY and LINBIK_AGENT_TOKEN_URL (HTTPS or local loopback).')
}

let services = []
let refreshAt = 0
let pending

async function refreshCatalog() {
  const response = await fetch(issuer, {
    method: 'POST', headers: { Authorization: 'Bearer ' + key },
    redirect: 'error', signal: AbortSignal.timeout(Math.min(timeout, 15000))
  })
  if (!response.ok) throw httpError(response.status, 'Linbik token exchange')
  const list = (await response.json()).data?.services
  if (!Array.isArray(list)) throw new Error('Invalid Linbik catalog.')
  let deadline = Infinity
  for (const service of list) {
    const expires = Date.parse(service?.expiresAt)
    if (!Number.isFinite(expires) || expires <= Date.now()) {
      deadline = 0
      continue
    }
    deadline = Math.min(deadline, expires - 15000)
  }
  services = list
  refreshAt = list.length ? deadline : Date.now() + 15000
  return services
}

async function catalog() {
  if (Date.now() < refreshAt) return services
  pending ??= refreshCatalog().finally(() => { pending = undefined })
  return pending
}

function httpError(status, source) {
  const problem = status === 401 ? 'authentication failed' : status === 403 ? 'access denied' : 'request failed'
  return new Error(source + ' ' + problem + ' (HTTP ' + status + ').')
}

function describe(err) {
  if (err.name === 'TimeoutError' || err.code === -32001) return 'Request timed out.'
  if (err.cause?.code || err.message === 'fetch failed') return 'HTTP connection failed.'
  return err.message || 'Linbik request failed.'
}

async function withService(service, action, limit = timeout) {
  const url = URL.parse(service?.mcpUrl)
  if (!url || !['https:', 'http:'].includes(url.protocol) || url.username || url.password ||
      !service.serviceId || !service.accessToken || !(Date.parse(service.expiresAt) > Date.now())) {
    throw new Error('Invalid or expired MCP service in Linbik catalog.')
  }
  const client = new Client(identity)
  const deadline = AbortSignal.timeout(limit)
  const transport = new StreamableHTTPClientTransport(url, {
    fetch: async (input, init) => {
      const signal = init.signal ? AbortSignal.any([deadline, init.signal]) : deadline
      const response = await fetch(input, { ...init, signal })
      if (init.method === 'POST' && !response.ok) {
        if (response.status === 401 && services.includes(service)) refreshAt = 0
        void response.body?.cancel().catch(() => {})
        throw httpError(response.status, 'MCP')
      }
      return response
    },
    requestInit: { headers: { Authorization: 'Bearer ' + service.accessToken }, redirect: 'error' }
  })
  try {
    await client.connect(transport, { signal: deadline, timeout: limit })
    return await action(client, { signal: deadline, timeout: limit })
  } catch (err) {
    if (deadline.aborted && !err.message?.endsWith(unknown)) throw deadline.reason
    throw err
  } finally {
    await client.close()
  }
}

async function listTools() {
  const list = await catalog()
  const results = await Promise.allSettled(list.map(service =>
    withService(service, async (client, options) => {
      const tools = []
      const discovered = new Map()
      let cursor
      do {
        options.signal.throwIfAborted()
        const page = await client.listTools({ cursor }, options)
        for (const tool of page.tools) {
          const suffix = createHash('sha256').update(service.serviceId + '/' + tool.name).digest('hex').slice(0, 20)
          const alias = tool.name.slice(0, 40) + '_' + suffix
          discovered.set(alias, { serviceId: service.serviceId, name: tool.name })
          tools.push({ ...tool, name: alias, description: [service.description, tool.description].filter(Boolean).join('\n') })
        }
        cursor = page.nextCursor
      } while (cursor)
      return { tools, aliases: [...discovered] }
    }, Math.min(timeout, 10000))))
  const ok = []
  for (const [index, result] of results.entries()) {
    if (result.status === 'fulfilled') ok.push(result.value)
    else console.error('MCP service #%d skipped: %s', index + 1, describe(result.reason))
  }
  if (list.length && !ok.length) throw new Error('No MCP service available. ' + describe(results[0].reason))
  return { tools: ok.flatMap(r => r.tools), aliases: ok.flatMap(r => r.aliases) }
}

async function callTool(target, args) {
  const service = (await catalog()).find(s => s?.serviceId === target.serviceId)
  if (!service) throw new Error('Service access has expired.')
  return withService(service, async (client, options) => {
    try {
      return await client.callTool({ name: target.name, arguments: args }, undefined, options)
    } catch (err) {
      throw new Error(describe(options.signal.aborted ? options.signal.reason : err) + ' ' + unknown)
    }
  })
}

process.once('disconnect', () => process.exit(0))
process.on('message', async ({ id, list, target, args }) => {
  try {
    const result = list ? await listTools() : await callTool(target, args)
    process.send({ id, result })
  } catch (err) {
    process.send({ id, error: describe(err) })
  }
})
