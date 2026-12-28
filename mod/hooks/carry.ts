import type { EngineInterface } from 'claude-code'

import type { Post, Room } from '../types'
import { opened, posted, presence } from './pane'
import { ask, connect, holdUp, isOpenNow, reach, start, stop, tell, within, type TeaEvent } from './serve'

// Who is at work, and how a text gets to them.

/** Text for one loop. `delivery` is what `tea` hears when the loop has it; an arrival has none. */
type Parcel = { text: string; delivery?: number }

/** How long a turn may be held for the board. A subagent's first request waits 3 s for its hooks at most. */
const MAIN_PATIENCE = 1_500
const AGENT_PATIENCE = 2_500
/** An arrival that comes too late for the first request is still handed over at the next. */
const ARRIVAL_PATIENCE = 10_000
/**
 * How long the first turn of an agent that no list has waits to hear who it is. `agent.spawn` is answered at the moment the agent starts, and in
 * a real session its turn began before that answer was here, in the same millisecond. An errand of the engine waits this long for nothing.
 */
const SPAWN_PATIENCE = 150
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
/** The subagents that are guests, and whether each is at work. Whoever is not in here is nobody on the board, and `tea` hears nothing of them. */
const agents = new Map<string, boolean>()
/**
 * The guests that no list of the engine knows: a workflow's agents, with what `agent.spawn` said of each. Their run is all there is of them: once
 * it is over, the engine has nothing left to wake them from.
 */
const unlisted = new Map<string, { task?: string; model?: string }>()
/** What a workflow's agent is called by the engine when a script doesn't say otherwise. One that nobody announced is known by this. */
const WORKFLOW = 'workflow-subagent'
/** Those whose turn has begun and of whom nothing is known yet, each with what ends its wait. */
const strangers = new Map<string, () => void>()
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
  const running = await atWork($)
  // The same for the main loop, after a reload in the middle of a turn. But a session is also busy while only its agents work, and then the main loop
  // may be waiting for them: a letter that is meant to wake it would lie there for a step that doesn't come. So it counts as free until it takes one.
  isMainAtWork = running.length === 0 && (await $.session.info()).state?.status === 'busy'
  let person = house.person.trim()
  connect({
    greeting: async () => {
      session = await $.session.id()
      person ||= await nameOfPerson($)
      return { do: 'open', session, cwd: await $.session.root(), model: await $.session.model(), interactive: house.isInteractive, person, keeps: await daysKept($) }
    },
    opened: answer => {
      if (typeof answer.arrival === 'string' && answer.arrival !== '') held.unshift({ text: answer.arrival })
      isPrivate = (answer.room as Room | undefined)?.private !== false
      if (isMainAtWork) tell($, { do: 'turn', on: true })
      void handMain($)
      void opened($, { room: answer.room as Room, person })
      // It is a new process, which has yet to hear who is at work.
      void welcomeAgain($)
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
    // What was held is for the conversation that is gone, and so are its agents: one that still runs is a guest of the new one.
    held = []
    unread = []
    given.clear()
    unlisted.clear()
    await atWork($)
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
  const isListed = (await $.agent.list()).some(agent => agent.id === agentId)
  if (!isListed && !unlisted.has(agentId)) {
    await within($, SPAWN_PATIENCE, new Promise<void>(resolve => strangers.set(agentId, resolve)), undefined)
    strangers.delete(agentId)
  }
  // The engine's own errands, a compaction for one, are in no list, nobody announces them, and they aren't guests.
  if (isListed || unlisted.has(agentId)) await holdUp($, AGENT_PATIENCE, welcome($, agentId, prompt))
}

/** A workflow starts an agent. No list will have it, so this is where its label and its model are to be had. */
export function announce(agentId: string, task: string | undefined, model: string | undefined): void {
  unlisted.set(agentId, { ...(task ? { task } : {}), ...(model ? { model } : {}) })
  strangers.get(agentId)?.()
}

/**
 * Whether a batch of tools was a guest's, and so a step that `tea` counts. An errand of the engine takes steps too and is nobody. A workflow's agent
 * that nobody announced, because the mod was loaded in the middle of its run, is known by its type, and becomes a guest here.
 */
export function works($: EngineInterface, agentId: string, type: string | undefined): boolean {
  if (!agents.has(agentId)) {
    if (type !== WORKFLOW) return false
    announce(agentId, 'a workflow agent', undefined)
    // Its arrival is what `tea` hears of this batch. The next one is a step.
    void welcome($, agentId)
    return false
  }
  // One that was taken for finished and works: `tea` takes it for awake again as well.
  agents.set(agentId, true)
  return true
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
  tell($, { do: 'asleep', agent: agentId, ...(unlisted.delete(agentId) ? { left: true } : {}) })
}

/** Those of the engine's list who are at work now, and nobody else: what was known before is of a conversation that is gone. */
async function atWork($: EngineInterface): Promise<string[]> {
  const running = (await $.agent.list()).filter(agent => agent.status === 'running').map(agent => agent.id)
  agents.clear()
  arriving.clear()
  for (const agentId of running) agents.set(agentId, true)
  return running
}

/** A new `tea` hears who is at work. Of one in the engine's list the list knows it, also when its end was never heard here. */
async function welcomeAgain($: EngineInterface): Promise<void> {
  const running = new Set((await $.agent.list()).filter(agent => agent.status === 'running').map(agent => agent.id))
  for (const [agentId, isAtWork] of agents) {
    if (!isAtWork || arriving.has(agentId)) continue
    if (running.has(agentId) || unlisted.has(agentId)) void welcome($, agentId)
    else agents.set(agentId, false)
  }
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
  const agent = (await $.agent.list()).find(one => one.id === agentId) ?? unlisted.get(agentId)
  const task = agent === undefined ? undefined : 'description' in agent ? agent.description : agent.task
  const answer = await ask($, { do: 'arrive', agent: agentId, task, model: agent?.model, ...(prompt === '' ? {} : { touched: [prompt.slice(0, MAX_TOUCHED)] }) }, ARRIVAL_PATIENCE)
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
  const isAtWork = agents.get(agentId)
  if (isAtWork === true) {
    // Before the row is there, so that the end of the agent can't come in between.
    give(agentId, [parcel])
    if (await append($, parcel.text, agentId)) return
    given.set(agentId, (given.get(agentId) ?? []).filter(one => one !== parcel))
  }
  if (!isWake) {
    // It is asleep and has a mailbox, which `tea` keeps: only the person wakes anybody. But one that `tea` takes for awake and that is no guest
    // here has no loop to hand anything to. Said so, it goes back into the mailbox, and whoever wrote it is told.
    if (isAtWork === undefined) tell($, { do: 'asleep', agent: agentId })
    return
  }
  const sent = await $.session.send({ to: { agentId }, text: parcel.text }).catch(() => undefined)
  if (sent?.isDelivered === true) return carried($, [parcel])
  // The engine can't bring it back. Then nobody can, and nobody is offered to try again.
  agents.set(agentId, false)
  tell($, { do: 'asleep', agent: agentId, left: true })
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

/** For how many days the engine keeps the record of a session that is over. That long somebody can come back, and `tea` keeps a name for them that they haven't used. */
async function daysKept($: EngineInterface): Promise<number | undefined> {
  const days: unknown = await $.settings.read({ key: 'cleanupPeriodDays' }).catch(() => undefined)
  return typeof days === 'number' && days >= 1 ? Math.floor(days) : undefined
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
