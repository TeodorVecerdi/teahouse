import type { Guest, Post, Reach } from '../types'
import { fold, oneLine, widthOf } from './paper'

/** After this long nobody waits for an answer any more, in ms. No clock runs for it: it is looked at when the wall is drawn anyway. */
const NEWS = 30 * 60_000

/** Who a name of `tea`'s is: `#7` is a guest without one. */
const guestOf = (called: string, guests: readonly Guest[]) =>
  guests.find(guest => called === `#${guest.id}` || (guest.name !== undefined && fold(guest.name) === fold(called)))

/** Who has it by now and who still sleeps. Whoever has woken since then found it in the mailbox, and whoever has left can't be woken. */
export function reachNow(reach: Reach, guests: readonly Guest[]): { told: string[]; asleep: string[] } {
  // In the lobby they may be guests of a room that isn't loaded. Then what `tea` said still holds.
  const stateOf = (called: string) => guestOf(called, guests)?.state ?? 'asleep'
  return {
    told: [...reach.told, ...reach.asleep.filter(called => ['working', 'free'].includes(stateOf(called)))],
    asleep: reach.asleep.filter(called => stateOf(called) === 'asleep'),
  }
}

/**
 * Whether it still says something: the person has not written since, nobody sleeps through it or somebody who was told has not spoken yet, and it isn't
 * long ago.
 */
export function isNews(reach: Reach, posts: readonly Post[], guests: readonly Guest[], now: number): boolean {
  const own = posts.find(post => post.id === reach.post)
  if (own === undefined || now - own.at > NEWS || posts.some(post => post.fromKind === 'person' && post.id > reach.post)) {
    return false
  }
  const { told, asleep } = reachNow(reach, guests)
  // Whoever had no name when it was told may have chosen one to answer with.
  const hasSpoken = (called: string) => posts.some(post => post.id > reach.post && fold(post.from) === fold(guestOf(called, guests)?.name ?? called))
  return asleep.length > 0 || told.length === 0 || !told.every(hasSpoken)
}

/** "7 asleep: Meander, Barrow +5", with as many names as the width has room for. */
export function countAndNames(what: string, called: readonly string[], guests: readonly Guest[], width: number): string {
  const count = `${called.length} ${what}`
  // Those with a name first: "a session" says little where there is room for three.
  const isNamed = (one: string) => guestOf(one, guests)?.name !== undefined || !one.startsWith('#')
  const names = [...called.filter(isNamed), ...called.filter(one => !isNamed(one))].map(one => {
    const guest = guestOf(one, guests)
    // A task is a sentence. Its beginning has to do.
    return guest === undefined ? oneLine(one) : guest.name === undefined ? shortly(oneLine(guest.task || 'a session'), 18) : oneLine(guest.name)
  })
  for (let fitting = names.length; fitting > 0; fitting--) {
    const line = `${count}: ${names.slice(0, fitting).join(', ')}${fitting < names.length ? ` +${names.length - fitting}` : ''}`
    if (widthOf(line) <= width) {
      return line
    }
  }
  return count
}

export const shortly = (text: string, most: number) => (text.length > most ? `${text.slice(0, most - 1).trimEnd()}…` : text)
