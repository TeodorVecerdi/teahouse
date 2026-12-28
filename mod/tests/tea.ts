import type { On } from 'claude-code'
import { mock } from 'claude-code/testing'

import type { Answer, Request } from '../types'

type Heard = Request & { id: number }

/** What stands beneath the mod in a test: a `tea serve` that answers what the test tells it to, and a session around it. */
export function teahouse(on: On, options: { hasProgram?: boolean; canHold?: boolean; opens?: () => Answer | undefined; session?: string; status?: 'busy' | 'idle'; store?: Record<string, unknown>; lost?: string[] } = {}) {
  const heard: Heard[] = []
  const answers = new Map<string, (request: Heard) => Answer | undefined>()
  const pieces: { stream: 'stdout'; base64: string }[] = []
  const log: string[] = []
  const logged: (string | undefined)[] = []
  const prompts: string[] = []
  const sent: unknown[] = []
  const registered: string[] = []
  let waiting: ((piece: unknown) => void) | undefined
  let manual = ''
  let starts = 0
  let hasEnded = false
  let session = options.session ?? 'session-1'
  const agents: { id: string; description: string; model: string; status?: string }[] = []

  answers.set('open', () => (options.opens === undefined ? { ok: true, room: { id: '1', name: 'here' }, arrival: '' } : options.opens()))
  answers.set('arrive', () => ({ ok: true, arrival: '' }))

  const push = (bytes: Uint8Array): void => {
    const piece = { stream: 'stdout' as const, base64: btoa(String.fromCharCode(...bytes)) }
    if (waiting === undefined) return void pieces.push(piece)
    const resolve = waiting
    waiting = undefined
    resolve({ value: piece })
  }
  const say = (message: unknown): void => push(new TextEncoder().encode(`${JSON.stringify(message)}\n`))
  const die = (code: number): void => {
    hasEnded = true
    waiting?.({ value: { exit: { code, signal: null } } })
    waiting = undefined
  }

  const clock = mock.clock(on, { now: 1_000_000 })
  const rows = mock.session(on)
  mock.store(on, options.store)
  on('fs.stat', () => {
    if (options.hasProgram === false) throw new Error('ENOENT')
    return { value: { kind: 'file', size: 1, mtimeMs: 0 } } as never
  })
  on('process.open', (_, e) => {
    if (options.canHold === false) throw new TypeError('$.process.open is not a function')
    const { argv } = e as unknown as { argv: string[] }
    starts++
    hasEnded = false
    return { value: { token: `child-${starts}`, pid: starts } } as never
  })
  on('process.send', (_, e) => {
    for (const line of (e as unknown as { text: string }).text.split('\n').filter(one => one !== '')) {
      const request = JSON.parse(line) as Heard
      heard.push(request)
      const answer = (answers.get(request.do) ?? (() => ({ ok: true })))(request)
      if (answer !== undefined) say({ ...answer, id: request.id })
    }
    return { value: undefined } as never
  })
  on('process.read', () => {
    const piece = pieces.shift()
    if (piece !== undefined) return { value: piece } as never
    if (hasEnded) return { value: { exit: { code: 0, signal: null } } } as never
    return new Promise(resolve => (waiting = resolve)) as never
  })
  on('process.end', () => (die(0), { value: undefined }) as never)
  on('process.close', () => (die(1), { value: undefined }) as never)
  on('process.run', () => ({ value: { exitCode: 0, stdout: 'Ada Lovelace\n', stderr: '' } }) as never)
  on('session.id', () => ({ value: session }))
  on('session.root', () => ({ value: 'D:/work' }))
  on('session.model', () => ({ value: 'opus' }))
  on('session.info', () => ({ value: { state: { status: options.status ?? 'idle' } } }) as never)
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  on('session.end', (_, e) => ({ sessionId: e.sessionId }))
  on('session.send', (_, e) => {
    sent.push([e.to, e.text])
    // As the engine answers for a workflow's agent whose run is over.
    const isLost = options.lost?.includes(String(e.to)) === true
    return (isLost ? { isDelivered: false, reason: 'Agent could not be resumed: No transcript found' } : { isDelivered: true }) as never
  })
  on('agent.list', () => ({ value: agents }) as never)
  // The engine answers a spawn with the id that the agent's loop will carry. Here the description stands for it.
  on('agent.spawn', (_, e) => ({ model: 'fable', agentId: e.description }) as never)
  on('turn.start', (_, e) => ({ turnId: e.turnId }))
  on('turn.complete', (_, e) => ({ text: e.answer }))
  on('classic.PostToolBatch', () => ({}))
  on('tool.register', (_, e) => (registered.push(e.name), (manual = e.description), { value: { tool: `mcp__teahouse__${e.name}` } }) as never)
  on('command.register', (_, e) => (registered.push(`/${e.name}`), { value: { command: e.name } }) as never)
  on('ui.log', (_, e) => (log.push((e as { text: string }).text), logged.push((e as { to?: string }).to), { value: undefined }) as never)
  on('prompt.submit', (_, e) => (prompts.push(e.text), { text: e.text }))

  return {
    clock,
    heard,
    log,
    logged,
    prompts,
    sent,
    registered,
    agents,
    say,
    push,
    die,
    manual: () => manual,
    starts: () => starts,
    become: (id: string) => (session = id),
    /** What `tea` answers to a verb. `undefined`: it doesn't. */
    answer: (verb: string, reply: (request: Heard) => Answer | undefined) => answers.set(verb, reply),
    asked: (verb: string) => heard.filter(request => request.do === verb),
    /** The rows the models got: whose, and what. */
    rows: () => rows.appended().map(row => `${row.agentId ?? 'main'}: ${row.message.content.map(block => ('text' in block ? block.text : '')).join('')}`),
  }
}

export const START = { cwd: 'D:/work', surface: 'terminal', isInteractive: true } as const
