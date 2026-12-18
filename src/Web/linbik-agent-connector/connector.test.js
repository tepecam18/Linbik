import test from 'node:test'
import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { createInterface } from 'node:readline'
import { once } from 'node:events'
import { fileURLToPath } from 'node:url'
import { createServer } from 'node:http'

for (const scenario of ['crash', 'socket', 'timeout', 'freeze', '401', '403', 'partial', 'expiry', 'all down', 'slow discovery', 'token denied']) {
  test('stdio recovery and no replay: ' + scenario, { timeout: 25000 }, t => exercise(t, scenario))
}

async function exercise(t, scenario) {
  let writes = 0
  let exchanges = 0
  const api = createServer(async (req, res) => {
    const json = value => res.writeHead(200, { 'content-type': 'application/json' }).end(JSON.stringify(value))
    if (req.url === '/token') {
      exchanges++
      if (scenario === 'token denied') return res.writeHead(401).end('private error detail')
      const service = { serviceId: 'test', mcpUrl: origin + '/mcp',
        accessToken: 'mock' + exchanges, expiresAt: new Date(Date.now() +
          (scenario === 'expiry' && exchanges === 1 ? 14000 : 60000)).toISOString() }
      const broken = { ...service, serviceId: 'broken', mcpUrl: origin + '/broken' }
      const services = ['partial', 'slow discovery'].includes(scenario) ? [broken, service] : scenario === 'all down' ? [broken] : [service]
      return json({ data: { services } })
    }
    if (req.url === '/broken' && scenario === 'slow discovery') return
    if (req.url === '/broken') return res.writeHead(503).end('private error detail')
    if (req.headers.authorization !== 'Bearer mock' + exchanges) return res.writeHead(401).end()
    if (req.method !== 'POST') return res.writeHead(405).end()
    let body = ''
    for await (const chunk of req) body += chunk
    const { id, method, params } = JSON.parse(body)
    const reply = result => json({ jsonrpc: '2.0', id, result })
    if (method === 'initialize') return reply({ protocolVersion: params.protocolVersion,
      capabilities: { tools: {} }, serverInfo: { name: 'mock', version: '1' } })
    if (method === 'tools/list') return reply({ tools: ['ReportProgress', 'GetProjectContext'].map(name =>
      ({ name, inputSchema: { type: 'object' } })) })
    if (method === 'tools/call') {
      if (params.name === 'ReportProgress') {
        writes++
        if (scenario === 'socket') return res.socket.destroy()
        if (scenario === 'timeout') return
        if (scenario === '401' || scenario === '403') return res.writeHead(Number(scenario)).end('private error detail')
        // Simulate loss after the remote write but before its response.
        res.writeHead(599).end()
        return
      }
      return reply({ content: [{ type: 'text', text: 'ok' }] })
    }
    res.writeHead(202).end()
  })
  api.listen(0, '127.0.0.1')
  await once(api, 'listening')
  const origin = 'http://127.0.0.1:' + api.address().port
  const preload = `if (process.send) {
    const send = globalThis.fetch
    globalThis.fetch = (url, init) => {
      return send(url, init).then(response => {
        if (response.status === 599) {
          if ('${scenario}' === 'freeze') Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0)
          process.exit(17)
        }
        return response
      })
    }
  }`
  const host = spawn(process.execPath, ['--import', 'data:text/javascript,' + encodeURIComponent(preload),
    process.env.TEST_CONNECTOR_PATH || fileURLToPath(new URL('./connector.js', import.meta.url))], {
    env: { ...process.env, LINBIK_AGENT_TOKEN_URL: origin + '/token', LINBIK_AGENT_KEY: 'mock',
      LINBIK_AGENT_TIMEOUT_MS: '1500' },
    stdio: ['pipe', 'pipe', 'inherit']
  })
  t.after(() => { host.stdin.end(); if (host.exitCode === null) host.kill(); api.closeAllConnections(); api.close() })
  const lines = createInterface({ input: host.stdout })[Symbol.asyncIterator]()
  async function rpc(id, method, params) {
    host.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n')
    if (id === undefined) return
    const response = JSON.parse((await lines.next()).value)
    assert.equal(response.id, id)
    return response
  }
  await rpc(1, 'initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'test', version: '1' } })
  await rpc(undefined, 'notifications/initialized', {})
  const listed = await rpc(2, 'tools/list', {})
  if (scenario === 'all down' || scenario === 'token denied') {
    assert.match(listed.error.message, scenario === 'all down' ? /503/ : /token exchange authentication failed/)
    assert.doesNotMatch(listed.error.message, /private error detail/)
    return
  }
  assert.equal(listed.result.tools.length, 2)
  const [write, read] = listed.result.tools
  if (['partial', 'expiry', 'slow discovery'].includes(scenario)) {
    const next = await rpc(3, 'tools/call', { name: read.name, arguments: {} })
    assert.equal(next.result.content[0].text, 'ok')
    assert.equal(exchanges, scenario === 'expiry' ? 2 : 1)
    return
  }
  if (scenario === 'timeout') {
    // Send a second request before the first response. Match replies by ID.
    host.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: 3, method: 'tools/call',
      params: { name: write.name, arguments: {} } }) + '\n')
    const fast = await rpc(5, 'tools/call', { name: read.name, arguments: {} })
    assert.equal(fast.result.content[0].text, 'ok')
    const slow = JSON.parse((await lines.next()).value)
    assert.equal(slow.id, 3)
    assert.match(slow.error.message, /timed out.*Result unknown/)
    assert.equal(writes, 1)
    assert.equal(exchanges, 1)
    return
  }
  const failed = await rpc(3, 'tools/call', { name: write.name, arguments: { changes: 'ş'.repeat(2346) } })
  assert.match(failed.error.message, /Result unknown/)
  assert.doesNotMatch(failed.error.message, /private error detail/)
  if (scenario === '401') assert.match(failed.error.message, /authentication failed/)
  if (scenario === '403') assert.match(failed.error.message, /access denied/)
  if (scenario === 'socket') assert.match(failed.error.message, /connection failed/)
  if (scenario === 'freeze') assert.match(failed.error.message, /timed out/)
  const next = await rpc(4, 'tools/call', { name: read.name, arguments: {} })
  assert.equal(next.result.content[0].text, 'ok')
  assert.equal(exchanges, ['socket', '403'].includes(scenario) ? 1 : 2)
  assert.equal(writes, 1)
  host.stdin.end()
  assert.equal((await once(host, 'exit'))[0], 0)
}
