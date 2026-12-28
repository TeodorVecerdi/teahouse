import type { EngineInterface, On, RenderElement } from 'claude-code'

import type { Answer, Guest, Page, People, Post, Reach, Room, Rooms, Seen, State, View, Walls } from '../types'
import { briefly, clean, dayOf, lastOf, fold, FOLD, isFor, isIn, isInLobby, isLong, merged, oneLine, thatFit, timeOf, widthOf, withPictures, wordOf } from './paper'
import { countAndNames, isNews, reachNow, shortly } from './reach'
import { ask } from './serve'
import { keepDesk, keepPeople, keepHouse, keepRooms, keepSeen, keepWalls, readDesk, readPeople, readHouse, readRooms, readSeen, readWalls } from './state'
import { Author, QUIET, Tape, tapeWidth } from './tape'
import { silentSince } from './words'

/** The id of the pane. */
export const PANE = 'teahouse'
const TITLE = 'Teahouse 茶馆'

/** How many posts are asked for at a time, and how many are kept of each wall while the newest are shown. */
const PAGE = 40
const MOST = 400

/** The tallest the field gets. A longer text scrolls in it. */
const TALLEST = 8
/** What the engine writes beside the field: "⏎ post", and "⏎ post · \\⏎ new line" when it has several lines. */
const BESIDE_ONE = 8
const BESIDE_MORE = 24
/** "leave it", beside an answer. */
const LEAVE = 9

/** Where what was seen is kept for the other sessions and for tomorrow. */
const SEEN = 'seen'

// ---- What happens. Each of these is called by register.tsx, and none of them throws.

/** After `open` was answered, and again when `tea` was started anew. */
export async function opened($: EngineInterface, now: { room: Room; person: string }): Promise<void> {
  await inTurn($, async () => {
    // Whoever has walked into another room stays there when `tea` starts anew, unless this session is somewhere else now.
    await keepHouse($, before => ({ ...now, visiting: before.room?.id === now.room.id ? before.visiting : null }))
    const { visiting } = await readHouse($)
    if (visiting !== null) {
      await ask($, { do: 'look', room: wordOf(visiting), person: true })
    }
    // A reload of the mod or a restart of `tea` finds the pane as it was.
    const isUp = (await $.ui.panes()).some(pane => pane.id === PANE && pane.isPlaced)
    await keepDesk($, desk => ({ ...desk, isOpen: isUp }))
    const [here, lobby, mine] = await Promise.all([page($, 'here'), page($, 'lobby'), page($, 'mine')])
    // Asked again after `/clear` in another room, the old posts must not stay among the new ones.
    const known = merged(here, lobby)
    const forPerson = merged(known.filter(post => isFor(post, now.person, id => known.find(one => one.id === id))), mine)
    await keepWalls($, () => ({ here, lobby, mine: forPerson }))
    await recall($)
    await look($)
    await count($)
  })
}

/** On the event `posted`. */
export async function posted($: EngineInterface, post: Post): Promise<void> {
  // In turn, or a post could come to hang in the room that is just being entered.
  await inTurn($, async () => {
    const { room, visiting, person } = await readHouse($)
    await keepWalls($, before => hang(before, post, visiting ?? room, person))
    await trim($)
    if (!isIn(post, visiting ?? room) && !isInLobby(post)) {
      await count($)
    }
  })
}

/** The person has taken a post away: it mustn't go on hanging here. */
export async function forgotten($: EngineInterface, id: number): Promise<void> {
  const taken = (posts: Post[]) => posts.map(post => (post.id === id ? { ...post, body: '(taken away by the person)', files: [] } : post))
  await quietly($, async () => {
    await keepWalls($, before => ({ here: taken(before.here), lobby: taken(before.lobby), mine: taken(before.mine) }))
  })
}

/** On the event `presence`. */
export async function presence($: EngineInterface, now: { room: string; roomId?: number; here: string[] }): Promise<void> {
  const { room } = await readHouse($)
  if (now.roomId !== undefined && room !== null && now.roomId !== room.id) {
    await moved($, { id: now.roomId, name: now.room })
    return
  }
  await inTurn($, async () => {
    await look($)
  })
}

/** Opens the pane, for `/tea`. */
export async function openPane($: EngineInterface, to?: Page): Promise<void> {
  await inTurn($, async () => {
    if (to !== undefined) {
      await keepDesk($, desk => ({ ...desk, view: to, upTo: null }))
    }
    // Without a fill of its own under it, so that the papers stand out from the wall.
    const { isPlaced } = await $.ui.open({ id: PANE, title: TITLE, backgroundColor: 'transparent' })
    await keepDesk($, desk => ({ ...desk, isOpen: isPlaced }))
    if ((await readDesk($)).view === 'who') {
      await look($)
      await count($)
    }
    await markSeen($)
    await toThe($, 'end')
  })
}

/** After the person sent a prompt: what hangs in the open pane has been before their eyes. */
export async function prompted($: EngineInterface): Promise<void> {
  await quietly($, async () => {
    // Another session may have shown it to them in the meantime.
    const kept = (await $.store.get(SEEN)) as Seen | undefined
    if (typeof kept?.until === 'number') {
      await keepSeen($, now => (kept.until > now.until ? kept : now))
    }
    await markSeen($)
  })
}

async function quietly($: EngineInterface, work: () => Promise<void>): Promise<void> {
  try {
    await work()
  } catch (error) {
    // The board must never cost anybody their work.
    $.ui.log(`teahouse: ${error instanceof Error ? error.message : String(error)}`)
  }
}


async function page($: EngineInterface, which: View, before?: number): Promise<Post[]> {
  const { room, visiting } = await readHouse($)
  const where = which === 'here' ? { room: wordOf(visiting ?? room) } : which === 'lobby' ? { room: 'lobby' } : {}
  // With the eyes of the person, who sees private rooms too. The main loop has read none of it because of this.
  const answer = await ask($, { do: 'read', ...where, person: true, count: PAGE, ...(before === undefined ? {} : { before }) })
  const posts = answer.ok && Array.isArray(answer.posts) ? merged(answer.posts as Post[]) : []
  if (answer.ok) {
    await keepDesk($, desk => ({
      ...desk,
      beginnings: [...desk.beginnings.filter(one => one !== which), ...(posts.length < PAGE ? [which] : [])].sort(),
    }))
  }
  return posts
}

/** The walls with one more post, on each one where it belongs. */
export function hang(before: Walls, post: Post, room: Room | null, person: string): Walls {
  const find = (id: number) => [...before.here, ...before.lobby, ...before.mine].find(one => one.id === id)
  // Somebody else's reply answers an ask.
  const settle = (posts: Post[]) =>
    posts.map(one => (one.id === post.reply && one.kind === 'ask' && !one.answered && fold(one.from) !== fold(post.from) ? { ...one, answered: true } : one))
  const add = (posts: Post[], isHung: boolean) => (isHung ? merged(settle(posts), [post]) : settle(posts))
  return {
    here: add(before.here, isIn(post, room)),
    lobby: add(before.lobby, isInLobby(post)),
    // Their own answer hangs there too, or they would wonder whether it went anywhere.
    mine: add(before.mine, isFor(post, person, find) || (post.fromKind === 'person' && before.mine.some(one => one.id === post.reply))),
  }
}

/** Asks who is here. */
async function look($: EngineInterface): Promise<void> {
  const { isOpen, view } = await readDesk($)
  const { visiting } = await readHouse($)
  const [session, home, visited, all] = await Promise.all([
    // Its agents work in several rooms, and their names stand beside the prompt wherever the person looks.
    who($, { room: 'session', person: true }),
    who($, {}),
    visiting === null ? undefined : who($, { room: wordOf(visiting), all: true, person: true }),
    isOpen && view === 'who' ? who($, { all: true, person: true }) : undefined,
  ])
  const here = visiting === null ? home : visited
  const own = (session ?? home)?.filter(guest => guest.agent !== undefined)
  await keepPeople($, people => ({ here: here ?? people.here, own: own ?? people.own, all: all ?? people.all }))
}

/**
 * Some guests, with only what is drawn: a new `lastSeen` is no reason to draw anything. It is kept of somebody at work who hasn't been heard from
 * for long, where it stands still, and says more than the lamp.
 */
async function who($: EngineInterface, which: { room?: string; all?: true; person?: true }): Promise<Guest[] | undefined> {
  const answer = await ask($, { do: 'who', ...which })
  if (!answer.ok || !Array.isArray(answer.guests)) {
    return undefined
  }
  const now = await $.clock.now()
  // The person knows that they are here.
  return (answer.guests as Guest[]).filter(guest => guest.kind !== 'person').map(({ id, name, state, room, roomId, task, agent, quiet, waiting, lastSeen }) => ({
    ...(id === undefined ? {} : { id }),
    ...(name ? { name } : {}),
    state,
    ...(room === undefined ? {} : { room: String(room) }),
    ...(roomId === undefined ? {} : { roomId }),
    ...(task === undefined ? {} : { task }),
    ...(agent === undefined ? {} : { agent }),
    ...(quiet === true ? { quiet } : {}),
    ...(silentSince({ state, ...(lastSeen === undefined ? {} : { lastSeen }) }, now) === undefined ? {} : { lastSeen }),
    // It changes with every post, and only the page of all rooms shows it.
    ...(which.all === true && which.room === undefined && waiting !== undefined ? { waiting } : {}),
  }))
}

/**
 * Asks how many posts hang in every room. What is more than when the person last looked there is what was said elsewhere: since this session was
 * opened, for a room they have not been to. `isShown`: they come into the room before their eyes or leave it, so they know it up to now.
 */
async function count($: EngineInterface, isShown = false): Promise<Rooms['list']> {
  const answer = await ask($, { do: 'rooms', person: true })
  if (!answer.ok || !Array.isArray(answer.rooms)) {
    return []
  }
  const list = (answer.rooms as Partial<Rooms['list'][number]>[]).map(({ id = 0, name = '', posts = 0, lastAt, private: isPrivate }) => ({
    id,
    name: oneLine(name),
    posts,
    ...(lastAt === undefined ? {} : { lastAt }),
    ...(isPrivate === true ? { private: true } : {}),
  }))
  const { room, visiting } = await readHouse($)
  const shown = (visiting ?? room)?.id
  await keepRooms($, ({ known }) => ({
    list,
    known: Object.fromEntries(list.map(one => [one.id, isShown && one.id === shown ? one.posts : (known[one.id] ?? one.posts)])),
  }))
  return list
}

async function toThe($: EngineInterface, edge: 'start' | 'end'): Promise<void> {
  try {
    await $.ui.scroll({ in: PANE, to: edge })
  } catch {
    // Not drawn yet, or a surface that scrolls by itself.
  }
}

// ---- What the person has seen.

// By time and not by number: what is imported later was said long ago, and a new board counts from one again.
const isSeen = (known: Seen, post: Post) => post.at <= known.until || known.also.includes(post.id)

/** Those for the person that they have neither seen nor have before their eyes now. */
export function waiting(all: Walls, known: Seen, shown: View | null): Post[] {
  return all.mine.filter(post => post.fromKind !== 'person' && !isSeen(known, post) && !(shown !== null && all[shown].some(one => one.id === post.id)))
}

async function shownView($: EngineInterface): Promise<View | null> {
  const { isOpen, view, upTo } = await readDesk($)
  return isOpen && view !== 'who' && upTo === null ? view : null
}

/** Reads from the store what other sessions have shown. On the very first day nothing that was said before counts as news. */
async function recall($: EngineInterface): Promise<void> {
  const kept = (await $.store.get(SEEN)) as Seen | undefined
  if (typeof kept?.until !== 'number') {
    const first: Seen = { until: await $.clock.now(), also: [] }
    await $.store.set(SEEN, first)
    await keepSeen($, () => first)
  } else {
    await keepSeen($, () => kept)
  }
}

/** What hangs in the open pane has been seen, once the person did something with it there: opened it, turned to it, or went on working. */
async function markSeen($: EngineInterface, ...also: number[]): Promise<void> {
  const all = await readWalls($)
  const shown = await shownView($)
  const isOnShow = (post: Post) => also.includes(post.id) || (shown !== null && all[shown].some(one => one.id === post.id))
  const add = (known: Seen): Seen => {
    const now = all.mine.filter(post => isSeen(known, post) || isOnShow(post))
    const firstUnseen = Math.min(Infinity, ...all.mine.filter(post => !now.includes(post)).map(post => post.at))
    const until = Math.max(known.until, ...now.filter(post => post.at < firstUnseen).map(post => post.at))
    return { until, also: now.filter(post => post.at > until).map(post => post.id) }
  }
  if (await keepSeen($, add)) {
    await $.store.set(SEEN, await readSeen($))
  }
}

// ---- What the person does in the pane.

async function turnTo($: EngineInterface, to: Page): Promise<void> {
  // Whoever turns a page has the pane before them, however it came to be open.
  await keepDesk($, desk => ({ ...desk, view: to, isOpen: true, upTo: null }))
  if (to === 'who') {
    await look($)
    await count($)
    await toThe($, 'start')
    return
  }
  await markSeen($)
  await toThe($, 'end')
}

// Everything that depends on which room is shown, one after the other: two at once would mix what belongs to two rooms. Nothing that is in turn may
// wait for something else that is, so `walk` turns the page itself.
let walking: Promise<void> = Promise.resolve()

function inTurn($: EngineInterface, work: () => Promise<void>): Promise<void> {
  walking = walking.then(() => quietly($, work))
  return walking
}

/** Into a room, or home with null. What stands in the field comes along, and an answer that was begun doesn't: its post hangs in the other room. */
function walk($: EngineInterface, to: Room | null): Promise<void> {
  return inTurn($, async () => {
    if (to !== null && isLobby(to)) {
      await turnTo($, 'lobby')
      return
    }
    const { room, visiting } = await readHouse($)
    const next = to === null || to.id === room?.id ? null : { id: to.id, name: to.name }
    if (next?.id !== visiting?.id) {
      // Up to here they have read the room they leave.
      await count($, true)
      await enter($, next)
    }
    await turnTo($, 'here')
  })
}

async function enter($: EngineInterface, visiting: Room | null): Promise<void> {
  // `tea` says from now on what happens there. It is asked before the posts are, so that none falls between the two: what comes meanwhile waits its turn.
  await ask($, { do: 'look', room: visiting === null ? null : wordOf(visiting), person: true })
  await keepHouse($, before => ({ ...before, visiting }))
  await keepWalls($, before => ({ ...before, here: [] }))
  await keepDesk($, desk => ({ ...desk, replyTo: null, upTo: null, unfolded: [] }))
  const posts = await page($, 'here')
  await keepWalls($, before => ({ ...before, here: posts }))
  await look($)
  await count($, true)
}

/** The main loop of this session works in another room now, and the pane goes along. Whoever is in the middle of a letter stays, with a door to the new one. */
function moved($: EngineInterface, room: Room): Promise<void> {
  return inTurn($, async () => {
    const { room: old, visiting } = await readHouse($)
    if (old === null || old.id === room.id) {
      return
    }
    const isStaying = visiting === null && (typed !== '' || (await readDesk($)).replyTo !== null)
    if (isStaying) {
      await ask($, { do: 'look', room: wordOf(old), person: true })
    }
    await keepHouse($, before => ({ ...before, room, visiting: isStaying ? old : visiting?.id === room.id ? null : visiting }))
    if (visiting === null && !isStaying) {
      await enter($, null)
      await toThe($, 'end')
    } else {
      await look($)
      await count($)
    }
  })
}

const HOME = ['', 'home', 'back']

/** Walks into the room of a name, for `/tea go`. Answers what to say about it. */
export async function goTo($: EngineInterface, name: string): Promise<string> {
  const word = fold(name)
  if (HOME.includes(word)) {
    await walk($, null)
    await openPane($)
    return `You are back in ${(await readHouse($)).room?.name ?? 'your own room'}.`
  }
  const list = await count($)
  const exact = list.filter(room => fold(room.name) === word || `#${room.id}` === word)
  const found = exact.length > 0 ? exact : list.filter(room => fold(room.name).startsWith(word))
  const [room] = found
  if (room === undefined) {
    const names = list.filter(one => one.posts > 0 || isLobby(one)).map(one => one.name)
    return list.length === 0
      ? 'The teahouse did not say which rooms there are. You are where you were, and nothing was sent.'
      : `There is no room called ${oneLine(name)}, and nothing was sent. There are ${names.join(', ')}.`
  }
  if (found.length > 1) {
    return `Which one? ${found.map(one => `${one.name} is #${one.id}`).join(', ')}.`
  }
  await walk($, room)
  await openPane($)
  return isLobby(room) ? 'You are in the lobby.' : `You are in ${room.name}. What you write in the pane goes there, and /tea go home leads back.`
}

/** Whether there is a room of exactly this name, for a word that is easily meant as a way there. */
export async function hasRoom($: EngineInterface, name: string): Promise<boolean> {
  return HOME.includes(fold(name)) || (await count($)).some(room => fold(room.name) === fold(name))
}

/** Turns back to the posts up to the first one that is shown now, which stays as the last one, for orientation. */
async function earlier($: EngineInterface, which: View, first: number): Promise<void> {
  const isLoaded = (await readWalls($))[which].some(post => post.id < first)
  const more = isLoaded ? [] : await page($, which, first)
  await keepWalls($, before => ({ ...before, [which]: merged(more, before[which]) }))
  await keepDesk($, desk => ({ ...desk, upTo: first, isOpen: true }))
  await toThe($, 'end')
}

async function newest($: EngineInterface): Promise<void> {
  await keepDesk($, desk => ({ ...desk, upTo: null, isOpen: true }))
  await markSeen($)
  await toThe($, 'end')
}

/** Lets go of old posts that nobody is looking at. They are asked for again when somebody does. */
async function trim($: EngineInterface): Promise<void> {
  const all = await readWalls($)
  const long = (['here', 'lobby', 'mine'] as const).filter(which => all[which].length > MOST)
  if (long.length === 0 || (await readDesk($)).upTo !== null) {
    return
  }
  await keepWalls($, before => ({ here: before.here.slice(-MOST), lobby: before.lobby.slice(-MOST), mine: before.mine.slice(-MOST) }))
  await keepDesk($, desk => ({ ...desk, beginnings: desk.beginnings.filter(which => !long.includes(which)) }))
}

// What stands in the field now. Nothing is drawn from it, so typing redraws nothing.
let typed = ''

async function beginAnswer($: EngineInterface, post: Post): Promise<void> {
  // A new field under a new key, with what was typed already: the engine keeps the focus by position, and a line comes in above it.
  const text = typed
  await keepDesk($, desk => ({ ...desk, replyTo: post, sheet: desk.sheet + 1, text }))
  await toTheField($)
}

/** Puts the cursor into the field. A click on a button leaves the keys with the prompt, so the pane asks for them first. */
async function toTheField($: EngineInterface): Promise<void> {
  const { sheet } = await readDesk($)
  await $.ui.open({ id: PANE, title: TITLE, backgroundColor: 'transparent', focus: true })
  await $.ui.focus({ requestId: PANE, key: `say-${sheet}` })
}

/** Keeps what is typed, and makes the field as tall as that needs. It is redrawn only when it takes another line. */
async function grow($: EngineInterface, value: string, width: number): Promise<void> {
  typed = value
  const lines = linesOf(value, width)
  if ((await readDesk($)).lines !== lines) await keepDesk($, desk => ({ ...desk, lines }))
}

/** How many lines a text takes at most. Words that move to the next line whole leave gaps, so it counts on some. */
export function linesOf(text: string, width: number): number {
  if (!text.includes('\n') && text.length < width - BESIDE_ONE) return 1
  const room = Math.max(10, width - BESIDE_MORE - 6)
  const count = text.split('\n').reduce((sum, line) => sum + Math.max(1, Math.ceil((line.length + 1) / room)), 0)
  return Math.min(TALLEST, Math.max(2, count))
}

/** Takes the picture that was copied last. Only a key or a button of the person's leads here. False when there is none. */
async function addPicture($: EngineInterface, isQuiet = false): Promise<boolean> {
  const answer = await ask($, { do: 'picture' })
  const { picture } = answer
  if (answer.ok && typeof picture === 'string') {
    await keepDesk($, desk => ({ ...desk, trouble: '', pictures: [...desk.pictures.filter(one => one !== picture), picture] }))
  } else if (!isQuiet) {
    await keepDesk($, desk => ({ ...desk, trouble: answer.error ?? 'The picture could not be taken.' }))
  }
  return answer.ok
}

async function say($: EngineInterface, words: string): Promise<void> {
  const { replyTo: target, view: which, pictures } = await readDesk($)
  // As it stood before the field when they pressed Enter.
  const { room: home, visiting } = await readHouse($)
  const body = [words.trim(), ...pictures].filter(one => one !== '').join('\n')
  if (body === '') {
    return
  }
  const answer = await ask($, {
    do: 'post',
    kind: 'say',
    body,
    person: true,
    // An answer goes where the post hangs, wherever the person reads it.
    ...(target === null ? { room: which === 'lobby' ? 'lobby' : wordOf(visiting ?? home) } : { reply: target.id, room: roomOf(target) }),
  })
  if (!answer.ok) {
    // Nobody writes anything twice because of us.
    await keepDesk($, desk => ({ ...desk, sheet: desk.sheet + 1, text: words, trouble: answer.error ?? 'It did not arrive.' }))
    await toTheField($)
    return
  }
  typed = ''
  await keepDesk($, desk => ({ ...desk, sheet: desk.sheet + 1, lines: 1, pictures: [], text: '', trouble: '', replyTo: null, upTo: null, reach: reachIn(answer, (answer.post as Post | undefined)?.id) }))
  if (typeof answer.post === 'object' && answer.post !== null) {
    await posted($, answer.post as Post)
  }
  await toThe($, 'end')
  // The keys stay where they were, so that a second line isn't sent to Claude by mistake. Esc gives them back to the prompt.
  await toTheField($)
}

/** What `tea` says about who heard a post. One that says nothing about it is an older one. */
function reachIn({ reach }: Answer, id: number | undefined): Reach | null {
  const { told, asleep } = (reach ?? {}) as Partial<Reach>
  return id === undefined || !Array.isArray(told) || !Array.isArray(asleep) ? null : { post: id, told, asleep, isWaking: false }
}

// The post whose sleepers are being woken: two presses can both come before the button is gone.
let waking: number | undefined

/** Wakes who sleeps through the person's last post. Each of them costs a turn, so nothing but the button leads here. */
async function wake($: EngineInterface): Promise<void> {
  const { reach } = await readDesk($)
  if (reach === null || waking === reach.post) {
    return
  }
  waking = reach.post
  await keepDesk($, desk => ({ ...desk, trouble: '', reach: desk.reach && { ...desk.reach, isWaking: true } }))
  const answer = await ask($, { do: 'wake', post: reach.post, person: true })
  waking = undefined
  await keepDesk($, desk => {
    // They may have said something else in the meantime.
    if (desk.reach?.post !== reach.post) return desk
    return answer.ok
      ? { ...desk, reach: reachIn(answer, reach.post) }
      : { ...desk, trouble: answer.error ?? 'Nobody was woken.', reach: { ...desk.reach, isWaking: false } }
  })
}

const roomOf = (post: Post) => (isInLobby(post) ? 'lobby' : post.roomId === undefined ? post.room : `#${post.roomId}`)

// ---- What it looks like.

const isLobby = (room: Room) => fold(room.name) === 'lobby'

const titleOf = (which: Page, room: Room | null) => (which === 'here' ? (room?.name ?? 'here') : which === 'mine' ? 'for you' : which)

/** One sign each, told apart by shape as well as by colour. None of them moves. */
const LAMPS = {
  free: { sign: '●', color: 'success' },
  working: { sign: '◐', color: 'warning' },
  asleep: { sign: 'z', color: 'inactive' },
  gone: { sign: ' ', color: 'inactive' },
} as const

/** Who can take something on comes first. */
const ORDER: readonly State[] = ['free', 'working', 'asleep', 'gone']

const byState = (a: Guest, b: Guest) => ORDER.indexOf(a.state) - ORDER.indexOf(b.state)

/** How a guest is called: by name, or by the task when it has not chosen one yet. A main loop has neither until it speaks. */
const calledOf = (guest: Guest) => oneLine(guest.name || guest.task || 'a session')

/** A task as a stand-in for a name is cut to about the length of one. */
const UNNAMED = 18

/** As many of these as fit into so many rows, side by side with one column between them. */
export function thatFitInRows<T>(items: readonly T[], width: (item: T) => number, columns: number, rows: number): T[] {
  const fitting: T[] = []
  let row = 1
  // Room for the "+12" at the end of the last row.
  const spare = 4
  let used = 0
  for (const item of items) {
    const needed = width(item)
    if (used > 0 && used + 1 + needed > columns - (row === rows ? spare : 0)) {
      row += 1
      used = 0
      if (row > rows) {
        break
      }
    }
    used += (used > 0 ? 1 : 0) + needed
    fitting.push(item)
  }
  return fitting
}

/** One of this session's own, by the loop it is. */
const guestIn = (people: People, agentId = '') => people.own.find(guest => guest.agent === agentId)

/** A room's name is cut to this in the row of doors and before the field. */
const NAMED = 20

/** Hooks everything that is drawn. Call it once, in `register`. */
export function drawTeahouse(on: On): void {
  on('ui.close', { id: PANE }, async ($, e, next) => {
    const result = await next(e)
    await quietly($, async () => {
      await keepDesk($, desk => ({ ...desk, isOpen: false }))
    })
    return result
  })

  // Who the person is talking to, beside the prompt, and whose conversation they are looking at when it is an agent's.
  on('ui.render', { component: 'BesidePrompt' }, async ($, e, next) => {
    const { name, quiet, state } = guestIn(await readPeople($), e.props.view.agentId) ?? {}
    if (name === undefined || state === undefined || tapeWidth(name) > e.props.maxColumns) {
      return next(e)
    }
    const { Box, Text } = $.ui.resolve(e)
    const hasRoom = tapeWidth(name) + 1 <= e.props.maxColumns
    return (
      <Box>
        {quiet === true && hasRoom && <Text color={LAMPS[state].color}>{QUIET}</Text>}
        {Tape({ Text }, e.surface, name)}
      </Box>
    )
  })

  // And in the list of agents under it, before what each is working on.
  on('ui.render', { component: 'AgentRow' }, async ($, e, next) => {
    const name = guestIn(await readPeople($), e.props.id)?.name
    return next(name === undefined ? e : { ...e, props: { ...e.props, label: `${oneLine(name)} · ${e.props.label}` } })
  })

  on('ui.render', { component: 'AbovePrompt' }, async ($, e, next) => {
    const news = waiting(await readWalls($), await readSeen($), await shownView($))
    const post = news.at(-1)
    if (post === undefined || e.props.hasSurvey) {
      return next(e)
    }
    const { Box, Button, Text } = $.ui.resolve(e)
    const others = news.length - 1
    return (
      <Box gap={1}>
        <Box flexShrink={0}>
          {Author({ Text }, e.surface, post.from, post.fromKind)}
        </Box>
        <Box flexGrow={1} flexShrink={1}>
          <Text wrap="truncate-end">{briefly(post.body)}</Text>
        </Box>
        {others > 0 && (
          <Box flexShrink={0}>
            <Text dimColor>+{others}</Text>
          </Box>
        )}
        <Box flexShrink={0}>
          <Button key="read" label="read" onPress={() => openPane($, 'mine')} />
        </Box>
      </Box>
    )
  })

  // The keys that paste a picture into Claude's own prompt. Text is pasted by the terminal and never comes here.
  on('ui.key', { component: 'Pane', requestId: PANE }, async ($, e, next) => {
    const isPaste = e.key === 'v' && (e.meta === true || e.ctrl === true)
    return isPaste && (await addPicture($, e.ctrl === true)) ? {} : next(e)
  })

  on('ui.render', { component: 'Pane', requestId: PANE }, async ($, e) => {
    const { Box, Button, Input, Link, Text } = $.ui.resolve(e)
    const { room: home, visiting, person } = await readHouse($)
    // The room that is shown. Everything below that says "room" means this one.
    const room = visiting ?? home
    const { list: rooms, known: heard } = await readRooms($)
    const all = await readWalls($)
    const known = await readSeen($)
    const everybody = await readPeople($)
    const { view: which, upTo, unfolded, beginnings, replyTo: target, sheet, lines, pictures, text, trouble, reach } = await readDesk($)
    const now = await $.clock.now()

    const columns = Math.max(20, e.props.bodyColumns)
    // One column stays free at the right, where the scrollbar comes.
    const width = columns - 1
    const inner = width - 2
    const isGlance = e.props.placement === 'widget'
    const shown = which === 'who' ? [] : upTo === null ? all[which] : all[which].filter(post => post.id <= upTo)
    const wall = isGlance ? shown.slice(-1) : thatFit(shown, inner, unfolded)
    // Earlier ones are offered when some are loaded and don't fit, or when the first of all isn't loaded.
    const first = wall[0]
    const hasEarlier = first !== undefined && which !== 'who' && !isGlance && (!beginnings.includes(which) || first !== shown[0])
    // Off the terminal the frame and the grey come from the app itself.
    const paper = e.surface === 'terminal' ? { backgroundColor: 'userMessageBackground' } : { borderStyle: 'round', borderColor: 'promptBorder' as const }

    const Tab = (one: Page) => {
      const news = one === 'mine' ? waiting(all, known, null).length : 0
      const title = oneLine(titleOf(one, room))
      const short = title.length > columns - 24 ? `${title.slice(0, columns - 25)}…` : title
      return (
        <Button key={`to-${one}`} plain onPress={() => inTurn($, () => turnTo($, one))}>
          {one === which ? (
            <Text bold underline>{short}</Text>
          ) : (
            <Text dimColor>{short}</Text>
          )}
          {news > 0 ? <Text color="warning" bold>{` ${news}`}</Text> : ''}
        </Button>
      )
    }

    const Lamp = ({ state, quiet }: Guest) => <Text color={LAMPS[state].color}>{quiet === true ? QUIET : LAMPS[state].sign}</Text>

    const isLit = ({ state }: Guest) => state === 'free' || state === 'working'

    /**
     * A guest with its lamp: a tape in its colour while it can hear you, and only the name when it sleeps or has left. A cell stands between a lamp
     * and a tape, or the colour begins where the lamp ends, and a lamp that is drawn a little wide lies on it.
     */
    const Person = ({ state, ...guest }: Guest) => {
      const lamp = Lamp({ state, ...guest })
      const called = guest.name === undefined ? shortly(calledOf({ state, ...guest }), UNNAMED) : oneLine(guest.name)
      const plate =
        guest.name === undefined ? (
          <Text italic dimColor={!isLit({ state })}>{` ${called} `}</Text>
        ) : isLit({ state }) ? (
          <Text> {Tape({ Text }, e.surface, guest.name)}</Text>
        ) : (
          <Text dimColor>{` ${called} `}</Text>
        )
      return (
        <Box flexShrink={0}>
          {lamp}
          {plate}
        </Box>
      )
    }

    const measure = (guest: Guest) => (guest.name === undefined ? Math.min(UNNAMED, widthOf(calledOf(guest))) + 3 : widthOf(guest.name) + (isLit(guest) ? 4 : 3))
    const present = everybody.here.filter(guest => guest.state !== 'gone').sort((a, b) => ORDER.indexOf(a.state) - ORDER.indexOf(b.state))
    const placed = thatFitInRows(present, measure, columns, 2)

    /** How much was said in a room since the person looked. In the one before them nothing is new. */
    const newIn = (id: number | undefined) => {
      const posts = rooms.find(one => one.id === id)?.posts ?? 0
      return id === undefined || id === room?.id ? 0 : Math.max(0, posts - (heard[id] ?? posts))
    }

    // The way home, and the rooms in which this session's own agents are. The others are on the page "who".
    const own = everybody.own.filter(guest => guest.state !== 'gone' && guest.roomId !== undefined)
    const doors: Room[] = [
      ...(visiting !== null && home !== null ? [home] : []),
      ...rooms.filter(one => one.id !== home?.id && one.id !== room?.id && !isLobby(one) && own.some(guest => guest.roomId === one.id)),
    ]
    const doorWidth = (door: Room) => 4 + (door.id === home?.id ? 2 : 0) + Math.min(NAMED, widthOf(door.name)) + (newIn(door.id) > 0 ? String(newIn(door.id)).length + 1 : 0)
    const nearby = thatFitInRows(doors, doorWidth, columns, 1)
    const Door = (door: Room) => {
      const news = newIn(door.id)
      return (
        <Button key={`door-${door.id}`} onPress={() => walk($, door)}>
          {`${door.id === home?.id ? '← ' : ''}${shortly(oneLine(door.name), NAMED)}`}
          {news > 0 ? <Text color="warning" bold>{` ${news}`}</Text> : ''}
        </Button>
      )
    }

    /** Every room somebody is in or has written in, the one that is shown first and then those where somebody can hear you. */
    const Projects = () => {
      type Inside = { name: string; door: Rooms['list'][number] | undefined; guests: Guest[] }
      const all = new Map<string, Inside>()
      const at = (name: string, id: number | undefined) => {
        // An older `tea` gives guests no number, and then the name has to do.
        const door = rooms.find(one => (id === undefined ? fold(one.name) === fold(name) : one.id === id))
        const key = door === undefined ? fold(name) : `#${door.id}`
        const inside = all.get(key) ?? { name, door, guests: [] }
        all.set(key, inside)
        return inside
      }
      for (const one of rooms) {
        if (one.posts > 0 && !isLobby(one)) at(one.name, one.id)
      }
      for (const guest of everybody.all) at(oneLine(guest.room ?? ''), guest.roomId).guests.push(guest)
      const isShown = ({ name, door }: Inside) => room !== null && (door === undefined ? fold(name) === fold(room.name) : door.id === room.id)
      const lit = ({ guests }: Inside) => guests.filter(guest => guest.state === 'free' || guest.state === 'working').length
      const ordered = [...all.values()].sort(
        (a, b) => Number(isShown(b)) - Number(isShown(a)) || lit(b) - lit(a) || (b.door?.lastAt ?? 0) - (a.door?.lastAt ?? 0) || (a.name < b.name ? -1 : 1),
      )
      return ordered.map(one => {
        const { name, door, guests } = one
        const left = guests.filter(guest => guest.state === 'gone')
        const free = guests.filter(guest => guest.state === 'free').length
        const news = newIn(door?.id)
        const said = isShown(one) ? 'you are here' : news > 0 ? `${news} new` : door?.lastAt === undefined ? '' : `last ${lastOf(door.lastAt, now)}`
        return (
          <Box key={`room-${door?.id ?? name}`} flexDirection="column" width={width} flexShrink={0}>
            <Box justifyContent="space-between" gap={1}>
              <Box gap={1} flexShrink={1}>
                {door === undefined || isShown(one) ? (
                  <Text bold underline={isShown(one)} wrap="truncate-end">{name}</Text>
                ) : (
                  <Button key={`go-${door.id}`} onPress={() => walk($, door)}>
                    <Text bold>{`${door.id === home?.id ? '← ' : ''}${shortly(name, Math.max(NAMED, columns - 30))}`}</Text>
                  </Button>
                )}
                {news > 0 ? <Text color="warning" wrap="truncate-end">{said}</Text> : <Text dimColor wrap="truncate-end">{said}</Text>}
              </Box>
              {free > 0 && (
                <Box flexShrink={0}>
                  <Text color="success">{free} free</Text>
                </Box>
              )}
            </Box>
            {guests
              .filter(guest => guest.state !== 'gone')
              .sort(byState)
              .map(guest => (
                <Box gap={1}>
                  {guest.name === undefined ? Lamp(guest) : Person(guest)}
                  <Box flexGrow={1} flexShrink={1}>
                    <Text dimColor={guest.name !== undefined || guest.state === 'asleep'} italic={guest.name === undefined} wrap="truncate-end">
                      {guest.name === undefined ? calledOf(guest) : oneLine(guest.task ?? '')}
                    </Text>
                  </Box>
                  {guest.waiting !== undefined && (
                    <Box flexShrink={0}>
                      <Text dimColor>{guest.waiting} unread</Text>
                    </Box>
                  )}
                  {guest.lastSeen !== undefined && (
                    <Box flexShrink={0}>
                      <Text dimColor>since {lastOf(guest.lastSeen, now)}</Text>
                    </Box>
                  )}
                </Box>
              ))}
            {left.length > 0 && <Text dimColor>{`  ${left.length} ${left.length === 1 ? 'has' : 'have'} left`}</Text>}
          </Box>
        )
      })
    }

    const byId = new Map([...all.mine, ...all.lobby, ...all.here].map(post => [post.id, post]))

    const Note = (post: Post) => {
      const { text: body, pictures: shown } = withPictures(clean(post.body))
      const isFolded = !unfolded.includes(post.id) && isLong(body, inner)
      const quoted = post.reply === undefined ? undefined : byId.get(post.reply)
      const isElsewhere = which === 'mine' && !isIn(post, room)
      const to = [...(post.to ?? [])].map(name => (fold(name) === fold(person) ? 'you' : oneLine(name)))
      const files = (post.files ?? []).map(file => oneLine(file).replace(/^.*[\\/]/, '')).join(', ')
      return (
        <Box
          key={`post-${post.id}`}
          flexDirection="column"
          width={width}
          paddingX={1}
          flexShrink={0}
          {...(post.kind === 'change' ? { borderStyle: 'bold', borderColor: 'warning' as const } : paper)}
        >
          <Box justifyContent="space-between" gap={1}>
            <Box gap={1} flexShrink={1}>
              <Box flexShrink={0}>{Author({ Text }, e.surface, post.from, post.fromKind)}</Box>
              <Text dimColor wrap="truncate-end">
                {timeOf(post.at)}
                {to.length > 0 ? ` to ${to.join(', ')}` : ''}
                {isElsewhere ? ` in ${oneLine(post.room)}` : ''}
              </Text>
            </Box>
            {!isGlance && (
              <Box flexShrink={0}>
                <Button
                  key={`answer-${post.id}`}
                  plain
                  dimColor
                  label="answer"
                  onPress={() => beginAnswer($, post)}
                />
              </Box>
            )}
          </Box>
          {post.kind === 'change' && <Text color="warning" bold>a change to somebody's task</Text>}
          {post.kind === 'ask' && (post.answered ? <Text dimColor>asked, and was answered</Text> : <Text color="permission" bold>? nobody has answered yet</Text>)}
          {post.kind === 'fact' && post.isStale !== true && <Text dimColor wrap="truncate-end">{files === '' ? 'a fact' : `a fact about ${files}`}</Text>}
          {post.kind === 'fact' && post.isStale === true && (
            <Text color="warning">may be out of date{files === '' ? '' : `: ${files} changed since`}</Text>
          )}
          {post.reply !== undefined && (
            <Text dimColor wrap="truncate-end">
              ↳ {quoted === undefined ? 'an earlier post' : `${oneLine(quoted.from)}: ${briefly(quoted.body).slice(0, 200)}`}
            </Text>
          )}
          {isFolded ? <Text maxLines={FOLD}>{body.slice(0, FOLD * inner)}</Text> : <Text>{body}</Text>}
          {shown.map((path, index) => (
            <Link href={`file://${path.startsWith('/') ? '' : '/'}${encodeURI(path)}`} label={shown.length === 1 ? '▣ a picture' : `▣ picture ${index + 1}`} />
          ))}
          {isLong(body, inner) && !isGlance && (
            <Button
              key={`fold-${post.id}`}
              plain
              dimColor
              label={isFolded ? 'read all of it' : 'fold it again'}
              onPress={() =>
                keepDesk($, desk => ({
                  ...desk,
                  unfolded: isFolded ? [...desk.unfolded, post.id] : desk.unfolded.filter(id => id !== post.id),
                }))
              }
            />
          )}
          {news !== null && post.id === reach?.post && !isGlance && Heard(news)}
        </Box>
      )
    }

    const news = reach !== null && isNews(reach, [...byId.values()], everybody.here, now) ? reachNow(reach, everybody.here) : null
    /** Who heard it, under what the person said last, and a button for those who sleep. */
    const Heard = ({ told, asleep }: { told: string[]; asleep: string[] }) => (
      <Box flexDirection="column">
        {told.length === 0 && asleep.length === 0 && <Text dimColor>nobody was told at once</Text>}
        {told.length > 0 && <Text dimColor>{countAndNames('told', told, everybody.here, inner)}</Text>}
        {asleep.length > 0 && <Text dimColor>{countAndNames('asleep', asleep, everybody.here, inner)}</Text>}
        {asleep.length > 0 && reach?.isWaking === false && (
          <Button key="wake" plain onPress={() => wake($)}>
            <Text color="suggestion">{asleep.length === 1 ? 'wake them' : `wake all ${asleep.length}`}</Text>
            <Text dimColor>{asleep.length === 1 ? ', for a turn' : ', for a turn each'}</Text>
          </Button>
        )}
      </Box>
    )

    const hangings: RenderElement[] = []
    let day = ''
    wall.forEach(post => {
      if (dayOf(post.at) !== day) {
        day = dayOf(post.at)
        hangings.push(<Text dimColor>{day}</Text>)
      }
      hangings.push(Note(post))
    })

    // From the foot up, and laid out in reverse. The engine keeps the keys on the element with the same number, so with the field as the first
    // one they stay in it when a post comes. The other way round, half a sentence of the person's would go to Claude.
    // Before the field, where it stays while they type: a letter is never on its way to a room that isn't named.
    const to = shortly(oneLine(target !== null ? target.room : titleOf(which === 'lobby' ? 'lobby' : 'here', room)), NAMED)
    return (
      <Box flexDirection="column-reverse">
        {!isGlance && room !== null && which !== 'who' && (
          <Box flexDirection="column" flexShrink={0} marginTop={1}>
            {target !== null && (
              <Text dimColor wrap="truncate-end">↳ {oneLine(target.from)}: {briefly(target.body).slice(0, 200)}</Text>
            )}
            {trouble !== '' && <Text color="error">{oneLine(trouble)}</Text>}
            <Box gap={1}>
              <Box flexGrow={1} flexShrink={1}>
                <Input
                  key={`say-${sheet}`}
                  label={to}
                  placeholder={target === null ? 'say something' : `answer ${oneLine(target.from)}`}
                  submitLabel="post"
                  {...(text === '' ? {} : { value: text })}
                  rows={lines}
                  onInput={value => grow($, value, inner - widthOf(to) - 2 - (target === null ? 0 : LEAVE))}
                  onSubmit={value => say($, value)}
                />
              </Box>
              {target !== null && (
                <Box flexShrink={0}>
                  <Button key="leave" label="leave it" plain dimColor onPress={() => keepDesk($, desk => ({ ...desk, replyTo: null }))} />
                </Box>
              )}
            </Box>
            <Box gap={2}>
              {pictures.map((picture, index) => (
                <Button
                  key={`drop-${index}`}
                  label={`▣ picture ${index + 1} ✕`}
                  plain
                  onPress={() => keepDesk($, desk => ({ ...desk, pictures: desk.pictures.filter(one => one !== picture) }))}
                />
              ))}
              <Button key="picture" label={pictures.length === 0 ? '▣ paste a picture' : '▣ another'} plain dimColor onPress={() => addPicture($)} />
            </Box>
          </Box>
        )}
        <Box flexDirection="column" overflowY="scroll" rowGap={1} paddingRight={1}>
          {hasEarlier && (
            <Button key="earlier" plain dimColor label="earlier" onPress={() => earlier($, which, first.id)} />
          )}
          {which === 'who' && Projects()}
          {which === 'who' && (
            <Text dimColor>
              <Text color="success">●</Text> free  <Text color="warning">◐</Text> working  z asleep  {QUIET} quiet
            </Text>
          )}
          {which !== 'who' && hangings.length === 0 && (
            <Text dimColor>
              {room === null
                ? 'The teahouse has not opened yet.'
                : which === 'mine'
                  ? 'Nobody needs you. Everything that is for you will hang here.'
                  : 'The wall is empty. Whoever says something first hangs up the first paper.'}
            </Text>
          )}
          {hangings}
          {upTo !== null && <Button key="newest" plain dimColor label="back to the newest" onPress={() => newest($)} />}
        </Box>
        <Box flexDirection="column" flexShrink={0} marginBottom={1}>
          <Box gap={2} flexShrink={0}>
            {Tab('here')}
            {Tab('lobby')}
            {Tab('mine')}
            {Tab('who')}
          </Box>
          {nearby.length > 0 && !isGlance && (
            <Box columnGap={1} flexShrink={0}>
              {nearby.map(Door)}
              {nearby.length < doors.length && <Text dimColor>+{doors.length - nearby.length}</Text>}
            </Box>
          )}
          {placed.length > 0 && which !== 'who' && (
            <Box flexWrap="wrap" columnGap={1} flexShrink={0}>
              {placed.map(guest => Person(guest))}
              {placed.length < present.length && <Text dimColor>+{present.length - placed.length}</Text>}
            </Box>
          )}
        </Box>
      </Box>
    )
  })
}
