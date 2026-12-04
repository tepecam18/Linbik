#!/usr/bin/env node
import { createHash } from 'node:crypto'
import { Client } from '@modelcontextprotocol/sdk/client/index.js'
import { StreamableHTTPClientTransport } from '@modelcontextprotocol/sdk/client/streamableHttp.js'
import { Server } from '@modelcontextprotocol/sdk/server/index.js'
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js'
import { CallToolRequestSchema, ListToolsRequestSchema } from '@modelcontextprotocol/sdk/types.js'

const identity = { name: 'linbik', version: '1.0.1' }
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
let targets = new Map()

async function refreshCatalog() {
  const response = await fetch(issuer, {
    method: 'POST', headers: { Authorization: 'Bearer ' + key },
    redirect: 'error', signal: AbortSignal.timeout(15000)
  })
  if (!response.ok) throw new Error('Linbik token exchange failed (HTTP ' + response.status + ').')
  const list = (await response.json()).data?.services
  if (!Array.isArray(list)) throw new Error('Invalid Linbik catalog.')
  let deadline = Infinity
  for (const service of list) {
    const url = new URL(service.mcpUrl)
    const expires = Date.parse(service.expiresAt)
    if (!['https:', 'http:'].includes(url.protocol) || url.username || url.password || !service.serviceId ||
        !service.accessToken || !Number.isFinite(expires) || expires <= Date.now()) {
      throw new Error('Invalid MCP service in Linbik catalog.')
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

async function withService(service, action) {
  const client = new Client(identity)
  const transport = new StreamableHTTPClientTransport(new URL(service.mcpUrl), {
    requestInit: { headers: { Authorization: 'Bearer ' + service.accessToken }, redirect: 'error' }
  })
  try {
    await client.connect(transport)
    return await action(client)
  } finally {
    await client.close()
  }
}

const server = new Server(identity, { capabilities: { tools: {} } })
server.setRequestHandler(ListToolsRequestSchema, async () => {
  const tools = []
  const discovered = new Map()
  for (const service of await catalog()) {
    await withService(service, async client => {
      let cursor
      do {
        const page = await client.listTools({ cursor })
        for (const tool of page.tools) {
          const suffix = createHash('sha256').update(service.serviceId + '/' + tool.name).digest('hex').slice(0, 20)
          const alias = tool.name.slice(0, 40) + '_' + suffix
          discovered.set(alias, { serviceId: service.serviceId, name: tool.name })
          tools.push({ ...tool, name: alias, description: [service.description, tool.description].filter(Boolean).join('\n') })
        }
        cursor = page.nextCursor
      } while (cursor)
    })
  }
  targets = discovered
  return { tools }
})
server.setRequestHandler(CallToolRequestSchema, async ({ params }) => {
  const target = targets.get(params.name)
  if (!target) throw new Error('List tools before calling a tool.')
  const service = (await catalog()).find(s => s.serviceId === target.serviceId)
  if (!service) throw new Error('Service access has expired.')
  return withService(service, client => client.callTool({ name: target.name, arguments: params.arguments }))
})
await server.connect(new StdioServerTransport())
