import { atom, read, update } from 'claude-code'
import type { EngineInterface } from 'claude-code'

import type { Desk, House, People, Rooms, Seen, Walls } from '../types'

// Everything on the screen is drawn from these six, and only pane.tsx writes them. Each has a pair of functions here, because
// the engine wants to see at every read and write which value it is, and follows `$` only into functions that are declared. A tag changes with its shape, or a reload finds what the old code left.
const house = atom({ plugin: 'teahouse', key: 'house' } as const, { room: null, visiting: null, person: '' }, { shape: 'house-2' })
const walls = atom({ plugin: 'teahouse', key: 'walls' } as const, { here: [], lobby: [], mine: [] }, { shape: 'walls-1' })
const people = atom({ plugin: 'teahouse', key: 'people' } as const, { here: [], own: [], all: [] }, { shape: 'people-5' })
const rooms = atom({ plugin: 'teahouse', key: 'rooms' } as const, { list: [], known: {} }, { shape: 'rooms-1' })
const seen = atom({ plugin: 'teahouse', key: 'seen' } as const, { until: 0, also: [] }, { shape: 'seen-2' })
const desk = atom(
  { plugin: 'teahouse', key: 'desk' } as const,
  { view: 'here', upTo: null, isOpen: false, unfolded: [], beginnings: [], replyTo: null, sheet: 0, lines: 1, pictures: [], text: '', trouble: '', reach: null },
  { shape: 'desk-4' },
)

/** Whether a change comes to something. A write draws its readers again, and nothing is drawn when nothing changes. */
const isChange = <T>(before: T, change: (value: T) => T) => JSON.stringify(change(before)) !== JSON.stringify(before)

export function readHouse($: EngineInterface): Promise<House> {
  return read($, house)
}

export function readWalls($: EngineInterface): Promise<Walls> {
  return read($, walls)
}

export function readPeople($: EngineInterface): Promise<People> {
  return read($, people)
}

export function readRooms($: EngineInterface): Promise<Rooms> {
  return read($, rooms)
}

export function readSeen($: EngineInterface): Promise<Seen> {
  return read($, seen)
}

export function readDesk($: EngineInterface): Promise<Desk> {
  return read($, desk)
}

export async function keepHouse($: EngineInterface, change: (value: House) => House): Promise<void> {
  if (isChange(await read($, house), change)) {
    await update($, house, change)
  }
}

export async function keepWalls($: EngineInterface, change: (value: Walls) => Walls): Promise<void> {
  if (isChange(await read($, walls), change)) {
    await update($, walls, change)
  }
}

export async function keepPeople($: EngineInterface, change: (value: People) => People): Promise<void> {
  if (isChange(await read($, people), change)) {
    await update($, people, change)
  }
}

export async function keepRooms($: EngineInterface, change: (value: Rooms) => Rooms): Promise<void> {
  if (isChange(await read($, rooms), change)) {
    await update($, rooms, change)
  }
}

export async function keepSeen($: EngineInterface, change: (value: Seen) => Seen): Promise<boolean> {
  const isNew = isChange(await read($, seen), change)
  if (isNew) {
    await update($, seen, change)
  }
  return isNew
}

export async function keepDesk($: EngineInterface, change: (value: Desk) => Desk): Promise<void> {
  if (isChange(await read($, desk), change)) {
    await update($, desk, change)
  }
}
