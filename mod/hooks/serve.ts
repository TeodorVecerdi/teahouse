import type { EngineInterface } from 'claude-code'

import type { Answer, Request } from '../types'

/** A line `tea` sends without being asked. */
export type TeaEvent = { event: string; [field: string]: unknown }

/** What the other half of the mod wants to know. No `$` in here: the engine lets it go to top-level functions alone. */
export type Listener = {
  /** The `open` request, asked for at each start: the session may be another one by then. */
  greeting: () => Promise<Request>
  /** `tea` runs and has answered `open`. */
  opened: (answer: Answer) => void
  event: (event: TeaEvent) => void
}

type Child = Awaited<ReturnType<EngineInterface['process']['open']>>['token']

const ASK_PATIENCE = 2_000
const OPEN_PATIENCE = 10_000
/** The waits before it is started again. After the last one only a request starts it. */
const RETRIES = [1_000, 4_000, 15_000, 60_000, 300_000]
/** It ran this long, so what ended it is a new trouble and not the old one. */
const STEADY = 60_000
/** Requests ask for a start as often as they like, and get one this often. */
const REST = 15_000
/** How long a stopped one may take to leave. */
const GOODBYE = 3_000

const AWAY = 'The teahouse is closed at the moment, nothing was sent. Go on without it.'
const LATE = 'The teahouse did not answer in time. What you sent may still have arrived. Go on without it.'

/** Resolves `value`, or `late` when it takes longer than `ms`. */
export async function within<T>($: EngineInterface, ms: number, value: Promise<T>, late: T): Promise<T> {
  const timer = new AbortController()
  const slept = $.clock.sleep(ms, { signal: timer.signal }).then(
    () => late,
    // Aborted because `value` was first, or refused: then `value` alone decides.
    () => value,
  )
  try {
    return await Promise.race([value, slept])
  } finally {
    timer.abort()
  }
}

// One `tea serve` for the session, held open, and JSON lines both ways. The functions stand by themselves and share what is
// below, because the engine refuses a module that hands `$` to anything but a top-level function.

let listener: Listener | undefined
let child: Child | undefined
let opening: Promise<boolean> | undefined
let program: string | undefined
let lastId = 0
let failures = 0
let isOpen = false
let openedAt = 0
let triedAt = -Infinity
let isRetryDue = false
/** Somebody waited for it in vain, and it has answered nothing since. Nobody waits a second time. */
let isLate = false
let said = ''
const waiting = new Map<number, (answer: Answer) => void>()

/** One line in the debug log, and not the same one twice. */
function note($: EngineInterface, text: string): void {
  if (text === said) return
  said = text
  $.ui.log(text, { to: 'debug' })
}

/** Whoever has installed it and sees nothing of it has to know why, so this is a line in the conversation. */
function stayClosed($: EngineInterface, why: string): void {
  $.ui.log(`The teahouse stays closed: ${why}.`)
}

export function connect(to: Listener): void {
  listener = to
}

export function isOpenNow(): boolean {
  return isOpen
}

async function find($: EngineInterface): Promise<string | undefined> {
  if (program !== undefined) return program
  for (const name of ['tea.exe', 'tea']) {
    const path = `${$.plugin.root}/bin/${name}`
    const isThere = await $.fs.stat(path).then(stat => stat !== undefined, () => false)
    if (isThere) return (program = path)
  }
  return undefined
}

async function send($: EngineInterface, request: Request): Promise<Answer> {
  const token = child
  if (token === undefined) return { ok: false, error: AWAY }
  const id = ++lastId
  const answered = new Promise<Answer>(resolve => waiting.set(id, resolve))
  try {
    await $.process.send({ token, text: `${JSON.stringify({ ...request, id })}\n` })
  } catch (error) {
    waiting.delete(id)
    return { ok: false, error: `${AWAY} (${String(error)})` }
  }
  return answered
}

function take($: EngineInterface, line: string): void {
  if (line.trim() === '') return
  let message: Record<string, unknown>
  try {
    message = JSON.parse(line) as Record<string, unknown>
  } catch {
    return note($, 'tea wrote a line that is no JSON')
  }
  if (typeof message.event === 'string') return listener?.event(message as TeaEvent)
  isLate = false
  const id = Number(message.id)
  const resolve = waiting.get(id)
  waiting.delete(id)
  resolve?.(message as Answer)
}

async function listen($: EngineInterface, token: Child): Promise<void> {
  // As bytes, because a piece may end in the middle of a character. A line never does.
  let rest = ''
  let why = 'ended'
  try {
    for (;;) {
      const piece = await $.process.read({ token, as: 'bytes' })
      if ('exit' in piece) {
        why = `ended with ${piece.exit.code ?? piece.exit.signal}`
        break
      }
      if (piece.stream === 'stderr' || !('base64' in piece)) continue
      const lines = (rest + atob(piece.base64)).split('\n')
      rest = lines.pop() ?? ''
      for (const line of lines) take($, decode(line))
    }
  } catch (error) {
    why = String(error)
  }
  // A stopped one has a successor already, and that one is none of its business.
  if (child !== token) return
  child = undefined
  opening = undefined
  for (const resolve of waiting.values()) resolve({ ok: false, error: AWAY })
  waiting.clear()
  const wasOpen = isOpen
  isOpen = false
  const now = await $.clock.now().catch(() => undefined)
  // Not even the time is to be had: the mod itself was taken out, and nobody is left to start it for.
  if (now === undefined) return
  if (wasOpen && now - openedAt > STEADY) failures = 0
  retry($, why)
}

function retry($: EngineInterface, why: string): void {
  const wait = RETRIES[failures++]
  note($, `tea ${why}; ${wait === undefined ? 'it stays closed until somebody asks for it' : `again in ${wait / 1000} s`}`)
  if (wait === undefined || isRetryDue) return
  isRetryDue = true
  $.clock.after(wait, () => {
    isRetryDue = false
    void start($)
  })
}

/** Starts the process, and says whether that worked. It has nothing to do before `open`. */
export async function hold($: EngineInterface): Promise<boolean> {
  try {
    const path = await find($)
    if (path === undefined) {
      const { platform } = await $.session.info()
      stayClosed($, platform === undefined || platform === 'windows' || platform === 'unknown' ? 'this copy of the plugin has no tea.exe. The README says how to get one that has it' : 'it runs on Windows only, so far')
      return false
    }
    // In its own folder: a process that stands in a worktree keeps Windows from deleting it.
    const { token } = await $.process.open({ argv: [path, 'serve'], cwd: `${$.plugin.root}/bin` })
    child = token
    void listen($, token)
    return true
  } catch (error) {
    // An older Claude Code, which can't hold a process open, ends up here too.
    stayClosed($, String(error))
    return false
  }
}

async function launch($: EngineInterface): Promise<boolean> {
  if (listener === undefined) return false
  triedAt = await $.clock.now()
  if (child === undefined && !(await hold($))) {
    retry($, 'did not start')
    return false
  }
  const token = child
  if (token === undefined) return false
  const answer = await within($, OPEN_PATIENCE, listener.greeting().then(request => send($, request)), { ok: false, error: 'no answer' })
  if (child !== token) return false
  if (!answer.ok) {
    // Listening ends with it, and that is where the next try is made.
    note($, `tea did not open: ${answer.error ?? 'no reason given'}`)
    await $.process.close({ token }).catch(() => undefined)
    return false
  }
  openedAt = await $.clock.now()
  isOpen = true
  listener.opened(answer)
  return true
}

/** Starts `tea` unless it runs. True once it has answered `open`. */
export async function start($: EngineInterface): Promise<boolean> {
  if (opening !== undefined) return opening
  const mine = launch($).catch(error => {
    note($, `tea could not be started: ${String(error)}`)
    return false
  })
  opening = mine
  const hasOpened = await mine
  if (!hasOpened && opening === mine) opening = undefined
  return hasOpened
}

/** Closes its input, which is how it is told to end. */
export async function stop($: EngineInterface): Promise<void> {
  const token = child
  child = undefined
  opening = undefined
  failures = 0
  isOpen = false
  triedAt = -Infinity
  for (const resolve of waiting.values()) resolve({ ok: false, error: AWAY })
  waiting.clear()
  if (token === undefined) return
  await $.process.end({ token }).catch(() => undefined)
  // It ends by itself. One that hangs is not left behind.
  $.clock.after(GOODBYE, () => void $.process.close({ token }).catch(() => undefined))
}

/** As `start`, but one that has just failed gets its rest first. */
export async function reach($: EngineInterface): Promise<boolean> {
  const isResting = opening === undefined && (await $.clock.now()) - triedAt < REST
  return !isResting && start($)
}

/** Holds a turn until `work` is done, and never for longer than `ms`. A `tea` that hangs costs one such wait and not one each turn. */
export async function holdUp($: EngineInterface, ms: number, work: Promise<void>): Promise<void> {
  if (isLate) return
  const isDone = await within($, ms, work.then(() => true), false)
  if (!isDone) isLate = true
}

/** One request, answered within `patience` ms or with `ok: false`. Never throws. */
export async function ask($: EngineInterface, request: Request, patience = ASK_PATIENCE): Promise<Answer> {
  try {
    return await within($, patience, openAndSend($, request), { ok: false, error: LATE })
  } catch (error) {
    return { ok: false, error: `${AWAY} (${String(error)})` }
  }
}

async function openAndSend($: EngineInterface, request: Request): Promise<Answer> {
  return (await reach($)) ? send($, request) : { ok: false, error: AWAY }
}

/** A request whose answer nobody waits for. Never starts `tea`. */
export function tell($: EngineInterface, request: Request): void {
  if (isOpen) void send($, request)
}

/** From a string that holds one byte in each character, as `atob` makes them. */
function decode(bytes: string): string {
  return new TextDecoder().decode(Uint8Array.from(bytes, character => character.charCodeAt(0)))
}
