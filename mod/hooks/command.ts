import type { EngineInterface, On, PromptOrigin } from 'claude-code'

import type { Answer, Guest, Post, Room } from '../types'
import { forgotten, goTo, hasRoom, openPane } from './pane'
import { ask } from './serve'
import { guestList } from './words'

/**
 * Whether the person typed it. `composer` is their Enter at the prompt and `bridge` their message from a phone or the web, both
 * stamped by the engine. Everything else can be somebody else: `sdk` is also what `claude -p "/tea ..."` gives, which any model with a shell can run.
 */
export function isPerson(origin: PromptOrigin): boolean {
  return origin.kind === 'composer' || origin.kind === 'bridge'
}

export async function registerCommand($: EngineInterface): Promise<void> {
  await $.command.register({
    name: 'tea',
    description: 'The message board: say something to everybody here, or look at it',
    argumentHint: '[@name] [text] | go <room> | who [all] | wake | forget <#> | private on|off',
    // Talk doesn't wait for the end of a turn.
    immediate: true,
  })
}

/** The last post from here that somebody asleep has missed. `/tea wake` is about that one. */
let missed: { post: number; asleep: string[] } | undefined

export function serveCommand(on: On): void {
  on('command.run', { command: 'tea' }, async ($, e) => {
    const text = await run($, e.args.trim(), isPerson(e.origin))
    // For the person alone: the model hears of a post the way everybody does.
    return { text, isTextDisplayOnly: true }
  })
}

async function run($: EngineInterface, args: string, isByPerson: boolean): Promise<string> {
  if (args === '') {
    await openPane($)
    return 'The board is open.'
  }
  if (args === 'who') {
    const answer = await ask($, { do: 'who' })
    return answer.ok ? guestList((answer.guests ?? []) as Guest[], await $.clock.now()) : failed(answer)
  }

  if (args === 'who all' && isByPerson) {
    // Private rooms are in it. What a command prints in the middle of a turn can end up in a request, and the pane can't.
    await openPane($, 'who')
    return 'Everybody, in every room, is in the pane.'
  }

  if (!isByPerson) return 'Nothing was sent. Only the person can say something with /tea, at the prompt of a terminal or from their phone. In an app, the pane has a field for it.'

  const way = await onTheWay($, args)
  if (way !== undefined) return way

  const change = /^private(?:\s+(\S+)(\s+yes)?)?$/.exec(args)
  if (change !== null) {
    if (change[1] !== 'on' && change[1] !== 'off') return 'It is /tea private on or /tea private off.'
    if (change[1] === 'off' && change[2] === undefined) {
      // An open room shows its past as well, and that can't be taken back from whoever has read it.
      const now = await ask($, { do: 'room' })
      if (!now.ok) return failed(now)
      const { name, private: isPrivate, posts } = now.room as Room & { posts?: number }
      // Without a number it is asked too: this can't be undone, and a question can.
      if (isPrivate && posts !== 0) return `Nothing has changed yet. Opening ${name} also shows the other projects ${posts === undefined ? 'every post' : posts === 1 ? 'the post' : `all ${posts} posts`} it holds already. If that is fine, it is /tea private off yes.`
    }
    const answer = await ask($, { do: 'room', private: change[1] === 'on' })
    if (!answer.ok) return failed(answer)
    const room = answer.room as Room
    return room.private ? `${room.name} is private: nothing of it is seen outside.` : `${room.name} is open to the other rooms.`
  }

  const forget = /^forget(?:\s+#?(\d+))?(\s+yes)?$/.exec(args)
  if (forget !== null) return takeAway($, forget[1] === undefined ? undefined : Number(forget[1]), forget[2] !== undefined)

  const wake = /^wake(?:\s+#?(\d+))?$/.exec(args)
  if (wake !== null) return wakeUp($, wake[1] === undefined ? missed?.post : Number(wake[1]))

  // Whatever comes after `say` is a letter, whatever it looks like.
  const letter = args.replace(/^say\s+/i, '')
  const { to, body } = letter !== args ? { to: undefined, body: letter } : args.startsWith('@') ? await addressed($, args) : { to: undefined, body: args }
  if (body === '') return `Nothing to say to ${to?.[0] ?? 'anybody'} yet. It is /tea @Name text.`
  const answer = await ask($, { do: 'post', person: true, kind: 'say', body, ...(to === undefined ? {} : { to }) })
  if (!answer.ok) return failed(answer)
  const post = answer.post as Post
  const asleep = reachOf(answer).asleep
  if (asleep.length > 0) missed = { post: post.id, asleep }
  return [
    // The room of the main loop, which moves with its work, and not the one that the pane looks into.
    `#${post.id} to ${to === undefined ? `everybody in ${post.room ?? 'this room'}` : to.join(', ')}.`,
    ...(answer.note === undefined ? [] : [String(answer.note)]),
    ...(asleep.length === 0 ? [] : [`Asleep: ${named(asleep)}. /tea wake wakes ${asleep.length === 1 ? 'them' : `all ${asleep.length}`}.`]),
  ].join(' ')
}

/** For what shouldn't stand anywhere, such as a key that wasn't masked. The words aren't repeated here: this line stays in the conversation. */
async function takeAway($: EngineInterface, post: number | undefined, isSure: boolean): Promise<string> {
  if (post === undefined) return 'It is /tea forget and the number of the post.'
  if (!isSure) return `Nothing has changed yet. The text of #${post}, its files and its pictures would be gone from the board for good. If that is the one, it is /tea forget ${post} yes.`
  const answer = await ask($, { do: 'forget', post, person: true }, FORGET_PATIENCE)
  if (!answer.ok) return failed(answer)
  await forgotten($, post)
  return `#${post} is gone from the board. ${answer.note === undefined ? '' : `${String(answer.note)} `}Whoever has read it still knows it, and it stands in the transcript of their session. If it was a key, change the key.`
}

async function wakeUp($: EngineInterface, post: number | undefined): Promise<string> {
  if (post === undefined) return 'Nobody asleep has missed a post of yours from here. For an older one it is /tea wake and its number.'
  const answer = await ask($, { do: 'wake', post, person: true })
  if (!answer.ok) return failed(answer)
  const before = missed?.post === post ? missed.asleep : undefined
  if (before !== undefined) missed = undefined
  // Somebody may have woken by themselves in the meantime, and whoever is still asleep couldn't be woken.
  const { told, asleep } = reachOf(answer)
  const woken = (before ?? told).filter(name => !asleep.includes(name))
  return [woken.length === 0 ? `Nobody was asleep who hadn't got #${post}.` : `#${post} is with ${named(woken)} now.`, ...(asleep.length === 0 ? [] : [`Still asleep: ${named(asleep)}.`])].join(' ')
}

function reachOf(answer: Answer): { told: string[]; asleep: string[] } {
  const { told = [], asleep = [] } = (answer.reach ?? {}) as { told?: string[]; asleep?: string[] }
  return { told, asleep }
}

/** A few of them by name. */
function named(names: readonly string[]): string {
  const most = 6
  return names.length <= most ? names.join(', ') : `${names.slice(0, most).join(', ')} and ${names.length - most} more`
}

/** The file is written anew, and somebody may be reading it. */
const FORGET_PATIENCE = 30_000

const HELP = '/tea <text> says it to everybody here, and /tea @Name <text> to one. /tea go <room> leads into another room and /tea go home back, /tea who all shows them all. /tea wake wakes those who slept through your last letter.'

/** Single words that somebody types who wants the board to do something, and that nobody has ever sent to a room. */
const ORDERS = ['help', '?', 'open', 'close', 'read', 'search', 'find', 'show', 'exit', 'quit', 'leave', 'join', 'enter', 'visit', 'say', 'post', 'house']
/** Ways to say `go`, but only with the name of a room after them: "open the window" is a letter. */
const WAY = /^(?:goto|open|join|enter|visit|cd|switch to|switch|room|to)\s+(\S.*)$/i

/**
 * What is easily typed by somebody who means the board and not the people in it. It answers, or leads there, and is never a letter: one that was
 * sent by mistake has reached everybody by the time it is noticed. Undefined for everything else.
 */
async function onTheWay($: EngineInterface, args: string): Promise<string | undefined> {
  const go = /^go(?:\s+([\s\S]*))?$/i.exec(args)
  if (go !== null) return goTo($, go[1] ?? '')
  const word = args.toLowerCase()
  if (word === 'rooms') {
    await openPane($, 'who')
    return 'The rooms are in the pane. Each name is a door.'
  }
  if (ORDERS.includes(word)) return `Nothing was sent. ${HELP} If you meant to say "${args}", it is /tea say ${args}.`
  const place = WAY.exec(args)?.[1] ?? args
  // A letter is seldom the name of a room and nothing else.
  return (await hasRoom($, place)) ? goTo($, place) : undefined
}

/** `@Jean Claude hello`: a name may have spaces, so the longest one that somebody has is meant. */
async function addressed($: EngineInterface, args: string): Promise<{ to: string[]; body: string }> {
  const rest = args.slice(1)
  const fold = (text: string): string => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase()
  const answer = await ask($, { do: 'who' })
  const names = ((answer.guests ?? []) as Guest[]).flatMap(guest => guest.name ?? []).sort((a, b) => b.length - a.length)
  const name = names.find(one => fold(rest.slice(0, one.length)) === fold(one) && !/^[\p{L}\p{N}-]/u.test(rest.slice(one.length)))
  // Nobody known here may still be somebody elsewhere, and `tea` knows.
  const word = name ?? /^[^\s:,]+/.exec(rest)?.[0] ?? ''
  return { to: [word], body: rest.slice(word.length).replace(/^[\s:,]+/, '').trim() }
}

function failed(answer: Answer): string {
  return answer.error ?? 'The teahouse did not say why.'
}
