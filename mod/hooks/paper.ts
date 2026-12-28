import type { Post, Room, View } from '../types'

/** The most rows of a long post that hang on the wall before somebody asks for the rest. */
export const FOLD = 10
// A post is only folded when that saves more than the line that offers the rest.
const SPARED = 4
// The engine draws 100,000 characters of a tree. The rest of it is names, times and buttons.
const MOST_CHARACTERS = 70_000

/** Text of somebody else's, safe to draw: no escape sequences, nothing that turns the direction of what follows. */
export function clean(text: string): string {
  return text
    .replace(/\r\n?/g, '\n')
    .replace(/\t/g, '    ')
    // oxlint-disable-next-line no-control-regex
    .replace(/[\u0000-\u0009\u000b-\u001f\u007f-\u009f\u200e\u200f\u2028-\u202e\u2066-\u2069]/g, '')
    .trimEnd()
}

/** The same on one line, for a quote or the band. */
export function oneLine(text: string): string {
  return clean(text).replace(/\s+/g, ' ').trim()
}

// A drive or the root, and not two slashes, of whichever kind (`tea` writes no backslash): a link to another machine would tell it who has clicked.
const PICTURE = /\[picture: ((?:[A-Za-z]:)?\/(?![\/\\])[^\]\n\\]{1,500}\/pictures\/[0-9a-f]{16}\.(?:png|jpg|gif|webp))\]/g

/** A text and the pictures in it, which `tea` keeps as files. */
export function withPictures(body: string): { text: string; pictures: string[] } {
  const pictures = [...body.matchAll(PICTURE)].map(match => match[1] ?? '')
  return pictures.length === 0 ? { text: body, pictures } : { text: body.replace(PICTURE, '').replace(/\n{2,}$/, '').trimEnd(), pictures }
}

/** A post on one line, where a picture is only a word. */
export function briefly(body: string): string {
  return oneLine(body.replace(PICTURE, '[picture]'))
}

/** How a name is compared: without case and accents, as `tea` does. */
export function fold(name: string): string {
  return name.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim()
}

/** How many cells a character takes. Close enough to decide whether to fold; the terminal lays out the text itself. */
function cells(code: number): number {
  if (code === 0x200d || (code >= 0x300 && code <= 0x36f) || (code >= 0xfe00 && code <= 0xfe0f)) {
    return 0
  }
  const isWide =
    (code >= 0x1100 && code <= 0x115f) ||
    (code >= 0x2e80 && code <= 0xa4cf) ||
    (code >= 0xac00 && code <= 0xd7a3) ||
    (code >= 0xf900 && code <= 0xfaff) ||
    (code >= 0xff00 && code <= 0xff60) ||
    code >= 0x1f300
  return isWide ? 2 : 1
}

export function widthOf(text: string): number {
  let width = 0
  for (const character of text) {
    width += cells(character.codePointAt(0) ?? 0)
  }
  return width
}

/** How many rows a text takes when it is broken between words at a width. */
export function rowsOf(text: string, columns: number): number {
  let rows = 0
  for (const line of text.split('\n')) {
    rows += 1
    let used = 0
    for (const word of line.split(' ')) {
      const width = widthOf(word)
      if (used > 0 && used + 1 + width > columns) {
        rows += 1
        used = 0
      }
      used += (used > 0 ? 1 : 0) + width
      // A word that is wider than the paper is broken.
      rows += Math.max(0, Math.ceil(used / columns) - 1)
      used = used > columns ? used % columns || columns : used
    }
  }
  return rows
}

export function isLong(text: string, columns: number): boolean {
  return rowsOf(text, columns) > FOLD + SPARED
}

/** The newest posts that fit into one drawing, oldest first. */
export function thatFit(posts: readonly Post[], columns: number, unfolded: readonly number[]): readonly Post[] {
  let room = MOST_CHARACTERS
  let first = posts.length
  while (first > 0) {
    const post = posts[first - 1]
    if (post === undefined) {
      break
    }
    room -= 120 + (unfolded.includes(post.id) ? post.body.length : Math.min(post.body.length, FOLD * columns))
    if (room < 0 && first < posts.length) {
      break
    }
    first -= 1
  }
  return posts.slice(first)
}

/** Whether a post belongs in this room: by the number where there is one, as two rooms may share a name. */
export function isIn(post: Post, room: Room | null): boolean {
  return room !== null && (post.roomId === undefined ? fold(post.room) === fold(room.name) : post.roomId === room.id)
}

/** How a room is called in a request: by its number, so that a letter goes where the pane said, also when two rooms have one name. */
export function wordOf(room: Room | null): string {
  return room === null ? 'here' : `#${room.id}`
}

export function isInLobby(post: Post): boolean {
  return fold(post.room) === 'lobby'
}

/** Whether a post is for the person: it names them, answers them, or would change what somebody was asked to do. */
export function isFor(post: Post, person: string, known: (id: number) => Post | undefined): boolean {
  if (post.fromKind === 'person') {
    return false
  }
  if (post.kind === 'change' || (post.reply !== undefined && known(post.reply)?.fromKind === 'person')) {
    return true
  }
  const name = fold(person)
  if (name === '') {
    return false
  }
  return (post.to ?? []).some(to => fold(to) === name) || names(fold(post.body), name)
}

// `\b` knows only ASCII letters, and people have others in their names.
function names(text: string, name: string): boolean {
  for (let at = text.indexOf(name); at >= 0; at = text.indexOf(name, at + 1)) {
    const before = text.slice(0, at)
    const after = text.slice(at + name.length)
    if (!/[\p{L}\p{N}]$/u.test(before) && !/^[\p{L}\p{N}]/u.test(after)) {
      return true
    }
  }
  return false
}

/** Posts in their order, each once. The later of two with one id wins, as it knows more. */
export function merged(...lists: readonly (readonly Post[])[]): Post[] {
  const byId = new Map<number, Post>()
  for (const post of lists.flat()) {
    byId.set(post.id, post)
  }
  return [...byId.values()].sort((a, b) => a.id - b.id)
}

const two = (number: number) => String(number).padStart(2, '0')

export function timeOf(at: number): string {
  const date = new Date(at)
  return `${two(date.getHours())}:${two(date.getMinutes())}`
}

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

export function dayOf(at: number): string {
  const date = new Date(at)
  return `${date.getDate()} ${MONTHS[date.getMonth()]} ${date.getFullYear()}`
}

/** When something was last said, as short as it can be: `22:41` today, `26 December` on another day. */
export function lastOf(at: number, now: number): string {
  const day = dayOf(at)
  return day === dayOf(now) ? timeOf(at) : day.slice(0, new Date(at).getFullYear() === new Date(now).getFullYear() ? -5 : undefined)
}

export const VIEWS: readonly View[] = ['here', 'lobby', 'mine']
