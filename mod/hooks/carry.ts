import type { EngineInterface } from 'claude-code'

import type { Post, Room } from '../types'
import { opened, posted, presence } from './pane'
import { ask, connect, holdUp, isOpenNow, reach, start, stop, tell, type TeaEvent } from './serve'

// Who is at work, and how a text gets to them.

/** Text for one loop. `delivery` is what `tea` hears when the loop has it; an arrival has none. */
type Parcel = { text: string; delivery?: number }

/** How long a turn may be held for the board. A subagent's first request waits 3 s for its hooks at most. */
const MAIN_PATIENCE = 1_500
const AGENT_PATIENCE = 2_500
/** An arrival that comes too late for the first request is still handed over at the next. */
const ARRIVAL_PATIENCE = 10_000
/** How much of a command or a prompt `tea` hears. It compares them and keeps nothing. */
export const MAX_TOUCHED = 4_000

/** The session `tea` was opened for. It changes under a running process, at /clear and /resume. */
let session = ''
let isMainAtWork = false
/** From a private room nothing can go to the lobby, so nobody is pointed there. */
let isPrivate = true
/** For the main loop, waiting for its next turn. An idle conversation isn't touched. */
let held: Parcel[] = []
let handing: Promise<void> = Promise.resolve()
/** The subagents that are guests, and whether each is at work. */
const agents = new Map<string, boolean>()
/** What a loop was given and hasn't read, by agent, and `MAIN` for the main one. The engine sends it with the next request, and one that is finishing makes none. */
const given = new Map<string, Parcel[]>()
const MAIN = ''
/** What came during the last words of the main loop. The engine keeps such a row and sends it with the next turn, whoever starts that. */
let unread: Parcel[] = []
/** Those whose arrival `tea` hasn't answered yet. */
const arriving = new Set<string>()

export type House = { isInteractive: boolean; person: string }

/** Opens the board for this session. Nobody waits for it: the first turn does, and not for long. */
export async function begin($: EngineInterface, house: House): Promise<void> {
  // An agent that was at work before the mod was loaded has had no turn.start here, and would be a guest that nobody can place.
  const running = (await $.agent.list()).filter(agent => agent.status === 'running')
  for (const agent of running) agents.set(agent.id, true)
  // The same for the main loop, after a reload in the middle of a turn. But a session is also busy while only its agents work, and then the main loop
  // may be waiting for them: a letter that is meant to wake it would lie there for a step that doesn't come. So it counts as free until it takes one.
  isMainAtWork = running.length === 0 && (await $.session.info()).state?.status === 'busy'
  let person = house.person.trim()
  connect({
    greeting: async () => {
      session = await $.session.id()
      person ||= await nameOfPerson($)
      return { do: 'open', session, cwd: await $.session.root(), model: await $.session.model(), interactive: house.isInteractive, person }
    },
    opened: answer => {
      if (typeof answer.arrival === 'string' && answer.arrival !== '') held.unshift({ text: answer.arrival })
      isPrivate = (answer.room as Room | undefined)?.private !== false
      if (isMainAtWork) tell($, { do: 'turn', on: true })
      void handMain($)
      void opened($, { room: answer.room as Room, person })
      // It is a new process, which has yet to hear who is at work.
      for (const [agentId, isAtWork] of agents) {
        if (isAtWork && !arriving.has(agentId)) void welcome($, agentId)
      }
    },
    event: event => void hear($, event).catch(error => debug($, `${event.event} went wrong: ${String(error)}`)),
  })
  void start($)
}

/** Before a prompt starts a turn. This is where the first request of a turn is reached: a row added at turn.start waits for the second. */
export async function beforeMain($: EngineInterface): Promise<void> {
  await holdUp($, MAIN_PATIENCE, openAndHand($))
}

/** A turn runs. One that no prompt started gets here what is held. */
export async function beginMain($: EngineInterface): Promise<void> {
  isMainAtWork = true
  // They go out with its first request.
  give(MAIN, unread)
  unread = []
  if (isOpenNow() && (await $.session.id()) === session) tell($, { do: 'turn', on: true })
  await holdUp($, MAIN_PATIENCE, openAndHand($))
}

async function openAndHand($: EngineInterface): Promise<void> {
  if (session !== '' && (await $.session.id()) !== session) {
    // What was held is for the conversation that is gone.
    held = []
    unread = []
    given.delete(MAIN)
    await stop($)
  }
  await reach($)
  await handMain($, true)
}

export async function endMain($: EngineInterface): Promise<void> {
  isMainAtWork = false
  const parcels = await reportRead($, MAIN)
  // Another turn has begun in the meantime, and takes them along.
  if (isMainAtWork) return give(MAIN, parcels)
  unread = [...unread, ...parcels]
  const deliveries = unread.flatMap(parcel => parcel.delivery ?? [])
  // `tea` may wake it for one of these. It sends that one again, by the same number.
  tell($, { do: 'turn', on: false, ...(deliveries.length === 0 ? {} : { unread: deliveries }) })
}

/** The main loop has taken a step, so it is at work, whatever it looked like when the mod was loaded. */
export function mainWorks($: EngineInterface): void {
  if (isMainAtWork) return
  isMainAtWork = true
  tell($, { do: 'turn', on: true })
}

/** The person has typed something, and it is in. Letters may wake the main loop a few times only, until they do. */
export function personSpoke($: EngineInterface): void {
  tell($, { do: 'turn', on: true, person: true })
}

/** `prompt` is what the agent is asked to do. The folder it works in often stands there, and `tea` finds its room by that. */
export async function beginAgent($: EngineInterface, agentId: string, prompt: string): Promise<void> {
  // The engine's own errands, a compaction for one, are in no list and aren't guests.
  if ((await $.agent.list()).some(agent => agent.id === agentId)) await holdUp($, AGENT_PATIENCE, welcome($, agentId, prompt))
}

/** A batch of tools is done, and a request always follows: what was given until now goes with it. */
export function step($: EngineInterface, agentId = MAIN): void {
  const parcels = given.get(agentId)
  if (parcels === undefined) return
  given.delete(agentId)
  carried($, parcels)
}

export async function endAgent($: EngineInterface, agentId: string): Promise<void> {
  if (agents.get(agentId) !== true) return
  agents.set(agentId, false)
  // What came during its last words isn't reported, and `tea` keeps it.
  await reportRead($, agentId)
  tell($, { do: 'asleep', agent: agentId })
}

function give(loop: string, parcels: readonly Parcel[]): void {
  if (parcels.length > 0) given.set(loop, [...(given.get(loop) ?? []), ...parcels])
}

/** At the end of a run: reports what came just in time for the last request, and answers with the rest. */
async function reportRead($: EngineInterface, loop: string): Promise<Parcel[]> {
  const parcels = given.get(loop)
  if (parcels === undefined) return []
  given.delete(loop)
  const read = await conversation($, loop)
  const isRead = (parcel: Parcel): boolean => read.includes(JSON.stringify(parcel.text.trim()).slice(1, -1))
  carried($, parcels.filter(isRead))
  return parcels.filter(parcel => !isRead(parcel))
}

export function isRoomOpen(): boolean {
  return !isPrivate
}

export function isGuest(agentId: string): boolean {
  return agents.has(agentId)
}

/** Makes a guest of an agent. Answers what it should read first, or nothing. */
export async function arrive($: EngineInterface, agentId: string, prompt = ''): Promise<string> {
  agents.set(agentId, true)
  arriving.add(agentId)
  const agent = (await $.agent.list()).find(one => one.id === agentId)
  const answer = await ask($, { do: 'arrive', agent: agentId, task: agent?.description, model: agent?.model, ...(prompt === '' ? {} : { touched: [prompt.slice(0, MAX_TOUCHED)] }) }, ARRIVAL_PATIENCE)
  arriving.delete(agentId)
  return answer.ok && typeof answer.arrival === 'string' ? answer.arrival : ''
}

async function welcome($: EngineInterface, agentId: string, prompt = ''): Promise<void> {
  const arrival = await arrive($, agentId, prompt)
  if (arrival !== '') await append($, arrival, agentId)
}

async function hear($: EngineInterface, event: TeaEvent): Promise<void> {
  switch (event.event) {
    case 'deliver':
      return deliver($, event)
    case 'posted':
      return posted($, event.post as Post)
    case 'presence':
      return presence($, { room: String(event.room), ...(typeof event.roomId === 'number' ? { roomId: event.roomId } : {}), here: (event.here ?? []) as string[] })
    case 'notify':
      return notify($, String(event.title ?? 'Teahouse'), String(event.text ?? ''))
  }
}

async function deliver($: EngineInterface, event: TeaEvent): Promise<void> {
  const parcel: Parcel = { text: String(event.text ?? ''), delivery: Number(event.delivery) }
  if (parcel.text === '') return
  if (typeof event.agent === 'string') return deliverToAgent($, event.agent, parcel, event.wake === true)
  if (unread.some(one => one.delivery === parcel.delivery)) return wakeForUnread($, parcel.text, event.wake === true)
  if (isMainAtWork || event.wake !== true) {
    held.push(parcel)
    return handMain($)
  }
  // What was held comes along. This settles when the turn starts, so nothing else may wait for it.
  const parcels = [...held, parcel]
  held = []
  const entered = await $.prompt.submit({ text: textOf(parcels) })
  if (entered.drop === undefined) carried($, parcels)
  else held = [...parcels, ...held]
}

/** The letter lies in the conversation already and goes out with the next request. `line` is what `tea` says instead of saying it twice. */
async function wakeForUnread($: EngineInterface, line: string, isWake: boolean): Promise<void> {
  if (!isWake || isMainAtWork) return
  const parcels = held
  held = []
  const entered = await $.prompt.submit({ text: textOf([{ text: line }, ...parcels]) })
  if (entered.drop === undefined) carried($, parcels)
  else held = [...parcels, ...held]
}

async function deliverToAgent($: EngineInterface, agentId: string, parcel: Parcel, isWake: boolean): Promise<void> {
  if (agents.get(agentId) === true) {
    // Before the row is there, so that the end of the agent can't come in between.
    give(agentId, [parcel])
    if (await append($, parcel.text, agentId)) return
    given.set(agentId, (given.get(agentId) ?? []).filter(one => one !== parcel))
  }
  // It is asleep and has a mailbox, which `tea` keeps. Only the person wakes anybody.
  if (!isWake) return
  await $.session.send({ to: { agentId }, text: parcel.text })
  carried($, [parcel])
}

/** Hands the main loop what is held for it, all of it as one row. `isStarting`: its turn is about to begin. */
function handMain($: EngineInterface, isStarting = false): Promise<void> {
  handing = handing.then(() => handHeld($, isStarting))
  return handing
}

async function handHeld($: EngineInterface, isStarting: boolean): Promise<void> {
  if (held.length === 0 || !(isMainAtWork || isStarting)) return
  const parcels = held
  held = []
  give(MAIN, parcels)
  if (await append($, textOf(parcels))) return
  given.set(MAIN, (given.get(MAIN) ?? []).filter(parcel => !parcels.includes(parcel)))
  held = [...parcels, ...held]
}

function textOf(parcels: readonly Parcel[]): string {
  return parcels.map(parcel => parcel.text).join('\n\n')
}

function carried($: EngineInterface, parcels: readonly Parcel[]): void {
  for (const { delivery } of parcels) {
    if (delivery !== undefined) tell($, { do: 'carried', delivery })
  }
}

/**
 * What has gone out with a loop's requests, as text. Without `as`, the engine leaves out what plugins have added. A row that no request took
 * stands there too, but no answer comes after it. Of the main loop the end is enough, which can be very long.
 */
async function conversation($: EngineInterface, loop: string): Promise<string> {
  try {
    const messages = await $.session.messages(loop === MAIN ? { as: 'api', last: 50 } : { agentId: loop, as: 'api' })
    return Array.isArray(messages) ? JSON.stringify(messages.slice(0, messages.findLastIndex(message => message.role === 'assistant') + 1)) : ''
  } catch (error) {
    debug($, `the conversation could not be read: ${String(error)}`)
    return ''
  }
}

/** Puts a row at the end of a conversation. What was sent before stays as it was, and with it the prompt cache. */
async function append($: EngineInterface, text: string, agentId?: string): Promise<boolean> {
  try {
    const stored = await $.session.append({ message: { type: 'user', content: [{ type: 'text', text }] }, ...(agentId === undefined ? {} : { agentId }) })
    return stored.deny === undefined
  } catch (error) {
    debug($, `not handed over: ${String(error)}`)
    return false
  }
}

async function notify($: EngineInterface, title: string, text: string): Promise<void> {
  const { value: focus } = await $.state.get({ plugin: 'engine', key: 'focus' } as const)
  // Whoever is looking at the terminal gets it there.
  const isSent = focus !== 'focused' && (await $.ui.notify(text, { title })).isSent
  if (!isSent) $.ui.toast(`${title}: ${text}`)
}

/** Asking git takes half a second when a session starts, so it's asked once for all of them. The setting goes before it. */
async function nameOfPerson($: EngineInterface): Promise<string> {
  const known = await $.store.get('person')
  return typeof known === 'string' && known !== '' ? known : askForName($)
}

async function askForName($: EngineInterface): Promise<string> {
  const asked = await $.process.run(['git', 'config', '--get', 'user.name'], { timeoutMs: 2_000 }).catch(() => undefined)
  const name = asked?.stdout.trim().split(/\s+/)[0] || (await $.env.get('USERNAME')) || (await $.env.get('USER')) || 'the person'
  await $.store.set('person', name).catch(() => undefined)
  return name
}

function debug($: EngineInterface, text: string): void {
  $.ui.log(text, { to: 'debug' })
}
