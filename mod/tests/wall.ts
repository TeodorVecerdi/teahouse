import type { On } from 'claude-code'

import type { Guest, Page, Post, Room } from '../types'
import { teahouse } from './tea'

/** The evening of the tests. The clock of the kit starts long before it, so every post counts as said after the last look. */
export const EVENING = new Date(2026, 11, 27, 19, 0).getTime()

let last = 0
export const post = (from: string, body: string, more: Partial<Post> = {}): Post => {
  const id = more.id ?? ++last
  return { id, at: EVENING + id * 60_000, room: 'here', roomId: 1, from, fromKind: 'agent', kind: 'say', body, ...more }
}

export const guest = (name: string | undefined, state: Guest['state'], more: Partial<Guest> = {}): Guest => ({ ...(name === undefined ? {} : { name }), state, room: 'here', kind: 'agent', ...more })

const LOBBY = 2

/** Porter's teahouse with walls and guests, and a surface that opens panes. */
export function house(on: On, given: { posts?: Post[]; guests?: Guest[]; all?: Guest[]; rooms?: Room[]; store?: Record<string, unknown> } = {}) {
  // Before the kit's own store, which answers and asks nobody further.
  const stored: unknown[] = []
  on('store.set', { key: 'seen' }, (_, e, next) => (stored.push(e.value), next(e)))
  const tea = teahouse(on, { ...(given.store === undefined ? {} : { store: given.store }), opens: () => ({ ok: true, room: { id: 1, name: 'here' }, arrival: '' }) })
  const writes: string[] = []
  const focused: string[] = []
  let guests = given.guests ?? []
  const posts = [...(given.posts ?? [])]
  const rooms: Room[] = given.rooms ?? [{ id: 1, name: 'here' }, { id: LOBBY, name: 'lobby' }]
  const isOf = (room: unknown, one: { room?: string; roomId?: number }) => (one.roomId === undefined ? one.room === rooms.find(({ id }) => `#${id}` === room)?.name || (one.room === 'here' && room === '#1') : `#${one.roomId}` === room)

  tea.answer('read', request => {
    const before = Number(request.before ?? Infinity)
    const some = posts.filter(one => (request.room === 'lobby' ? one.room === 'lobby' : request.room !== undefined ? isOf(request.room, one) : one.kind === 'change' || one.to?.includes('Ada')))
    return { ok: true, posts: some.filter(one => one.id < before).slice(-Number(request.count)) }
  })
  // As feature/second-rooms has it: everybody, those of one room, those in the rooms of this session, or those beside the main loop.
  tea.answer('who', request => {
    const all = [...guests, ...(given.all ?? [])]
    const mine = new Set(all.filter(one => one.agent !== undefined).map(one => one.room))
    const some = request.room === 'session' ? all.filter(one => mine.has(one.room)) : request.room !== undefined ? all.filter(one => isOf(request.room, one)) : request.all === true ? all : guests
    return { ok: true, guests: some }
  })
  // A room where nobody has written comes without the last three.
  tea.answer('rooms', () => ({
    ok: true,
    rooms: rooms.map(one => {
      const hung = posts.filter(post => isOf(`#${one.id}`, post))
      return { private: false, ...one, ...(hung.length === 0 ? {} : { posts: hung.length, last: hung.at(-1)?.id, lastAt: hung.at(-1)?.at }) }
    }),
  }))
  on('ui.panes', () => ({ value: [] }))
  on('ui.open', () => ({ value: { isPlaced: true } }))
  on('ui.close', () => ({ value: undefined }) as never)
  on('ui.scroll', () => ({}))
  on('ui.focus', { plugin: '*' }, (_, e) => (focused.push(String(e.element)), {}))
  on('ui.notify', () => ({ value: { isSent: true, channel: 'client' } }) as never)
  // Every write draws somebody again, so this counts the drawings that somebody asked for.
  on('state.set', (_, e, next) => (writes.push(e.key), next(e)))

  return {
    ...tea,
    writes,
    stored,
    focused,
    move: (to: Guest[]) => (guests = to),
    say: (one: Post) => {
      if (!posts.some(({ id }) => id === one.id)) posts.push(one)
      tea.say({ event: 'posted', post: one })
    },
    /** Written somewhere from where nobody tells us. */
    whisper: (one: Post) => void posts.push(one),
    /** An answer that comes later than its question. */
    answered: (answer: object) => tea.say(answer),
    event: (event: string, fields: object = {}) => tea.say({ event, ...fields }),
  }
}

export const PANE = (bodyColumns = 40, bodyRows = 40) =>
  ({
    plugin: 'teahouse',
    component: 'Pane',
    requestId: 'teahouse',
    props: { title: 'Teahouse', isFocused: false, bodyColumns, placement: 'dock', scroll: { offset: 0, bodyRows }, view: {} },
  }) as const

export const BAND = {
  plugin: 'teahouse',
  component: 'AbovePrompt',
  props: { hasSurvey: false, isCollapsed: false, isWorking: false, maxRows: 10, bodyColumns: 80, scroll: { offset: 0, bodyRows: 9 }, view: {} },
} as const

export const tab = (page: Page) => ({ key: `to-${page}` })

export const SURFACES = ['terminal', 'desktop', 'vscode', 'mobile'] as const

/** All the words of a drawing, in the order of the tree. */
export const wordsOf = (node: unknown): string => {
  if (typeof node === 'string' || typeof node === 'number') return String(node)
  if (Array.isArray(node)) return node.map(wordsOf).join('')
  if (typeof node !== 'object' || node === null) return ''
  const { props, children, label } = node as { props?: Record<string, unknown>; children?: unknown; label?: unknown }
  return wordsOf(children ?? props?.children ?? props?.label ?? label ?? '') + '\n'
}
