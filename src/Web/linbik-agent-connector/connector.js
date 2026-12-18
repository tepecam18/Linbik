#!/usr/bin/env node
import { fork } from 'node:child_process'
import { Server } from '@modelcontextprotocol/sdk/server/index.js'
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js'
import { CallToolRequestSchema, ListToolsRequestSchema } from '@modelcontextprotocol/sdk/types.js'

import { identity, timeout, unknown } from './settings.js'

const server = new Server(identity, { capabilities: { tools: {} } })
let targets = new Map()
let active
let sequence = 0

// Keep the host's stdio transport and tool aliases alive across HTTP worker exits.
function startWorker() {
  const child = fork(new URL('./worker.js', import.meta.url), [], {
    stdio: ['ignore', 'ignore', 'inherit', 'ipc'], windowsHide: true
  })
  const requests = new Map()
  const state = { child, requests, stop }
  function stop(reason) {
    if (active !== state) return
    active = undefined
    console.error('Linbik HTTP worker stopped (%s), pending=%d', reason, requests.size)
    if (child.exitCode === null && child.signalCode === null && !child.killed) child.kill()
    // Never replay a request. The remote transaction might already have committed.
    for (const { reject, timer } of requests.values()) {
      clearTimeout(timer)
      reject(new Error('Linbik ' + (reason === 'timeout' ? 'worker timed out. ' : 'connection interrupted. ') + unknown))
    }
    requests.clear()
  }
  child.once('error', err => stop(err.code ?? 'process error'))
  child.once('exit', (code, signal) => {
    if (active === state) stop(signal ?? code)
    else if (code && !child.killed) console.error('Linbik worker exit code: %d', code)
  })
  child.once('disconnect', () => stop('IPC disconnect'))
  child.on('message', ({ id, error, result }) => {
    const request = requests.get(id)
    if (!request) return
    clearTimeout(request.timer)
    requests.delete(id)
    if (error) request.reject(new Error(error))
    else request.resolve(result)
  })
  return state
}

function request(payload) {
  const state = active ??= startWorker()
  const id = ++sequence
  return new Promise((resolve, reject) => {
    // Last resort if the worker event loop stalls, including token exchange and startup.
    const timer = setTimeout(() => state.stop('timeout'), timeout + Math.min(timeout, 15000) + 5000)
    state.requests.set(id, { resolve, reject, timer })
    try {
      state.child.send({ id, ...payload }, err => { if (err) state.stop('IPC send failed') })
    } catch (err) {
      clearTimeout(timer)
      state.requests.delete(id)
      reject(err)
    }
  })
}

server.setRequestHandler(ListToolsRequestSchema, async () => {
  const { tools, aliases } = await request({ list: true })
  targets = new Map(aliases)
  return { tools }
})
server.setRequestHandler(CallToolRequestSchema, ({ params }) => {
  const target = targets.get(params.name)
  if (!target) throw new Error('List tools before calling a tool.')
  return request({ target, args: params.arguments })
})
process.stdin.once('end', () => {
  const state = active
  active = undefined
  if (state) {
    for (const { timer } of state.requests.values()) clearTimeout(timer)
    state.child.kill()
  }
  void server.close()
})
await server.connect(new StdioServerTransport())
