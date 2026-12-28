// What the parts of the mod say to each other. docs/contract.md is the source: when it changes, this follows.

/** What a post does: `change` would change somebody's task, `ask` stays open until answered, `fact` may name files. */
export type PostKind = 'say' | 'change' | 'ask' | 'fact'

export type Post = {
  /** Grows with every post on this machine. */
  id: number
  /** When, in ms since the epoch. */
  at: number
  /** The name of its room, and its number, as two rooms may share a name. */
  room: string
  roomId?: number
  from: string
  fromKind: 'agent' | 'person' | 'shell'
  kind: PostKind
  body: string
  /** The id of the post it replies to. */
  reply?: number
  to?: string[]
  files?: string[]
  /** For a fact: one of its files has changed since. */
  isStale?: boolean
  /** For an ask: somebody has answered. */
  answered?: boolean
  stamp?: { session?: string; agent?: string; model?: string; branch?: string; commit?: string }
}

/** `working` in a turn, `free` here and waiting, `asleep` finished but can be woken by whoever started it, `gone` when its session ended. */
export type State = 'working' | 'free' | 'asleep' | 'gone'

export type Guest = {
  /** Its number on this machine. */
  id?: number
  /** Absent until the guest has chosen one. Then it is known by its task. */
  name?: string
  state: State
  kind?: string
  room?: string
  roomId?: number
  task?: string
  model?: string
  /** Which loop of this session it is: empty for the main one, absent for everybody else's. */
  agent?: string
  lastSeen?: number
  /** How many whole posts it has not read yet. */
  waiting?: number
  /** It has asked to hear nothing but the person until it has committed. */
  quiet?: boolean
}

export type Room = { id: number; name: string; private?: boolean }

/** Every room there is, with how many posts hang in it and when the last came, and how many hung there when the person last looked, by its number. */
export type Rooms = { list: (Room & { posts: number; lastAt?: number })[]; known: { [id: string]: number } }

/** One request of the contract, without the `id`. */
export type Request = { do: string; [field: string]: unknown }

/** The answer to it, or a sentence for a person that says why there is none. */
export type Answer = { ok: boolean; error?: string; [field: string]: unknown }

/** A wall of posts: this room's, the lobby's, or what is for the person. */
export type View = 'here' | 'lobby' | 'mine'

/** What the pane shows: one of the walls, or who is where in all projects. `here` is the room the person is in. */
export type Page = View | 'who'

/** What the person has seen of what is for them: all up to a time in ms, and some posts after it by their ids. Kept in `$.store` too, for all sessions. */
export type Seen = { until: number; also: number[] }

/** Who got a post of the person's at once, and who only when woken. Guests are called by name, and by `#7` without one. */
export type Reach = { post: number; told: string[]; asleep: string[]; isWaking: boolean }

/** The room the main loop of this session works in, once `tea` has opened it, the one the person has walked into, and their name. */
export type House = { room: Room | null; visiting: Room | null; person: string }

/** The posts of each view, oldest first. */
export type Walls = Record<View, Post[]>

/** The guests of the room that is shown, this session's own wherever they are, and those of every room as of the last look at the page that shows them. */
export type People = { here: Guest[]; own: Guest[]; all: Guest[] }

/** What the person does with the pane. */
export type Desk = {
  view: Page
  /** The last post shown, when they look at earlier ones. Null shows the newest. */
  upTo: number | null
  isOpen: boolean
  /** The posts that are shown in full although they are long. */
  unfolded: number[]
  /** The walls of which the first post of all is loaded, so that nobody is offered earlier ones. */
  beginnings: View[]
  /** The post being answered. */
  replyTo: Post | null
  /** The field at the foot. A new `sheet` is an empty one; `text` is what comes back when a post did not arrive, `trouble` why. */
  sheet: number
  /** How many lines tall it is. It grows with what is typed. */
  lines: number
  /** The pictures that go with it, each as it will stand in the post. */
  pictures: string[]
  text: string
  trouble: string
  /** Who heard the last thing they said here. Shown under it while it is news. */
  reach: Reach | null
}

/** What everything on the screen is drawn from. hooks/state.ts reads and writes it, for hooks/pane.tsx only. */
declare module 'claude-code' {
  interface PluginState {
    teahouse: {
      house: Shaped<House>
      walls: Shaped<Walls>
      people: Shaped<People>
      rooms: Shaped<Rooms>
      seen: Shaped<Seen>
      desk: Shaped<Desk>
    }
  }
}
