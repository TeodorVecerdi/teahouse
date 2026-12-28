import { expect, test } from 'claude-code/testing'

import type { Post } from '../types'
import { START } from './tea'
import { BAND, EVENING, guest, house, PANE, post, tab, wordsOf } from './wall'

const ROOMS = [{ id: 1, name: 'here' }, { id: 2, name: 'lobby' }, { id: 3, name: 'teahouse', private: true }, { id: 4, name: 'post-unity-engine' }, { id: 5, name: 'nobody was here' }]
const IN_TEAHOUSE = { room: 'teahouse', roomId: 3 }
const typed = (args: string, kind = 'composer') => ({ command: 'tea', args, origin: { kind }, presentation: { isFullscreen: true, columns: 150 } }) as never

type Ui = { drawn: () => Promise<unknown>; findAll: (query: { type: 'Input' }) => Promise<{ key?: string; props?: unknown }[]> }
const words = async (ui: Ui) => wordsOf(await ui.drawn()).replace(/[▀▄▐▌]/g, '').replace(/\s+/g, ' ')
/** The name before the field: where the letter goes. */
const goesTo = async (ui: Ui) => String(((await ui.findAll({ type: 'Input' }))[0]?.props as { label?: string }).label)
const fieldOf = async (ui: Ui) => (await ui.findAll({ type: 'Input' }))[0]?.key ?? ''

const evening = () => ({
  rooms: ROOMS,
  posts: [post('Quad', 'One draw call.'), post('Caddy', 'Rooms follow the work.', IN_TEAHOUSE), post('Reel', 'It plays.', { room: 'post-unity-engine', roomId: 4 })],
  guests: [guest('Kettle', 'working', { agent: '', roomId: 1 }), guest('Quad', 'free', { roomId: 1 })],
  all: [guest('Caddy', 'working', { ...IN_TEAHOUSE, agent: 'a1' })],
})

test('from who into another room, to read and to speak there, and home again', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  expect(await goesTo(ui)).toBe('here')
  await ui.press(tab('who'))
  await ui.press({ key: 'go-3' })
  const inside = await words(ui)
  expect(inside).toContain('Rooms follow the work.')
  expect(inside).not.toContain('One draw call.')
  expect(inside).toMatch(/teahouse lobby for you who ← here/)
  expect(tea.asked('look').at(-1)).toMatchObject({ room: '#3', person: true })
  expect(await goesTo(ui)).toBe('teahouse')

  tea.answer('post', request => ({ ok: true, post: post('Ada', String(request.body), { ...IN_TEAHOUSE, fromKind: 'person' }) }))
  await ui.input({ key: await fieldOf(ui), text: 'Good evening.' })
  expect(tea.asked('post').at(-1)).toMatchObject({ room: '#3', body: 'Good evening.' })
  // What is said there comes in while they are there.
  tea.say(post('Caddy', 'Come in.', IN_TEAHOUSE))
  await tea.clock.settle()
  expect(await words(ui)).toContain('Good evening. ')
  expect(await words(ui)).toContain('Come in.')

  await ui.press({ key: 'door-1' })
  expect(await words(ui)).toContain('One draw call.')
  expect(await words(ui)).not.toContain('Come in.')
  expect(tea.asked('look').at(-1)).toMatchObject({ room: null })
  expect(await goesTo(ui)).toBe('here')
  await ui.input({ key: await fieldOf(ui), text: 'Home.' })
  expect(tea.asked('post').at(-1)).toMatchObject({ room: '#1' })
  await ui.unmount()
})

test('every room in which something was written has a door, also when nobody is there', async ($, on) => {
  const tea = house(on, evening())
  await tea.clock.set(EVENING + 3_600_000)
  await $.session.start(START)
  await tea.clock.settle()
  tea.whisper(post('Reel', 'And it stops.', { room: 'post-unity-engine', roomId: 4 }))
  for (const surface of ['terminal', 'desktop', 'vscode', 'mobile'] as const) {
    const ui = await $.ui.mount({ ...PANE(60), surface })
    await ui.press(tab('who'))
    const page = await words(ui)
    expect(page).toMatch(/here you are here/)
    expect(page).toMatch(/teahouse last 19:\d\d ◐ Caddy/)
    expect(page).toMatch(/post-unity-engine 1 new/)
    expect(page).not.toContain('nobody was here')
    // The engine draws a button that isn't plain as one: `[ teahouse ]`.
    const door = await ui.find({ key: 'go-4' })
    expect(door?.type).toBe('Button')
    expect((door?.props as { plain?: boolean }).plain).toBeUndefined()
    expect(await ui.find({ key: 'go-1' })).toBeUndefined()
    // However much is said here, it is before their eyes.
    tea.say(post('Quad', 'Two.'))
    await tea.clock.settle()
    await ui.press(tab('who'))
    expect((await ui.find({ type: 'Text', text: /^you are here$/ }))?.props).toMatchObject({ dimColor: true })
    await ui.unmount()
  }
})

test('beside the tabs stand the rooms in which agents of this session talk, and how much is new', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  expect((await ui.find({ key: 'door-3' }))?.text).toBe('teahouse')
  // Interesting, and nobody of ours: that one is on the page "who".
  expect(await ui.find({ key: 'door-4' })).toBeUndefined()
  tea.say(post('Caddy', 'One.', IN_TEAHOUSE))
  tea.say(post('Caddy', 'Two.', IN_TEAHOUSE))
  await tea.clock.settle()
  expect((await ui.find({ key: 'door-3' }))?.text).toBe('teahouse 2')
  expect(await words(ui)).not.toContain('Two.')
  await ui.press({ key: 'door-3' })
  expect(await words(ui)).toContain('Two.')
  // Now it is the other way round.
  tea.say(post('Quad', 'Is anybody home?'))
  tea.say(post('Caddy', 'Three.', IN_TEAHOUSE))
  await tea.clock.settle()
  expect((await ui.find({ key: 'door-1' }))?.text).toBe('← here 1')
  await ui.press({ key: 'door-1' })
  // All three were read there.
  expect((await ui.find({ key: 'door-3' }))?.text).toBe('teahouse')
  await ui.unmount()
})

test('what comes while somebody walks hangs where it belongs', async ($, on) => {
  const given = evening()
  const tea = house(on, given)
  await $.session.start(START)
  await tea.clock.settle()
  await $.command.run(typed(''))
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  // `tea` has read the wall of the other room, and before the answer is here things go on in both.
  tea.answer('read', () => undefined)
  const walking = ui.press({ key: 'door-3' })
  await tea.clock.settle()
  tea.say(post('Quad', 'Said behind their back.'))
  tea.event('presence', { room: 'here', roomId: 1, here: [] })
  tea.say(post('Caddy', 'Said in the doorway.', IN_TEAHOUSE))
  await tea.clock.settle()
  tea.answered({ id: tea.asked('read').at(-1)!.id, ok: true, posts: [given.posts[1]] })
  await tea.clock.advance(100)
  await walking
  const page = await words(ui)
  expect(page).toContain('Rooms follow the work.')
  expect(page).toContain('Said in the doorway.')
  expect(page).not.toContain('Said behind their back.')
  expect((await ui.find({ key: 'door-1' }))?.text).toBe('← here 1')
  await ui.unmount()
})

test('the names of this session stay beside the prompt wherever the person looks', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const beside = async (view: object) => {
    const ui = await $.ui.mount({ plugin: 'teahouse', component: 'BesidePrompt', surface: 'terminal', props: { maxColumns: 40, floatRows: 0, floatColumns: 0, isWorking: false, view } } as never)
    const name = await words(ui)
    await ui.unmount()
    return name.trim()
  }
  const isRight = async () => {
    expect(await beside({})).toBe('Kettle')
    // Caddy works in the other room from the beginning.
    expect(await beside({ agentId: 'a1' })).toBe('Caddy')
  }
  await isRight()
  await $.command.run(typed('go teahouse'))
  await isRight()
  await $.command.run(typed('go post-unity-engine'))
  await isRight()
})

test('what stands in the field walks along, and an answer that was begun does not', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  const first = (await ui.findAll({ type: 'Button' })).find(button => button.key?.startsWith('answer-'))?.key ?? ''
  await ui.press({ key: first })
  await ui.input({ key: await fieldOf(ui), text: 'Half a sen', kind: 'change' })
  const key = await fieldOf(ui)
  await ui.press({ key: 'door-3' })
  expect(await fieldOf(ui)).toBe(key)
  expect(await goesTo(ui)).toBe('teahouse')
  await ui.input({ key, text: 'Half a sentence.' })
  expect(tea.asked('post').at(-1)?.reply).toBeUndefined()
  expect(tea.asked('post').at(-1)).toMatchObject({ room: '#3' })
  await ui.unmount()
})

test('an answer says where it goes, also from the page of what is for the person', async ($, on) => {
  const asked = post('Caddy', 'Ada, may I?', { ...IN_TEAHOUSE, to: ['Ada'] })
  const tea = house(on, { ...evening(), posts: [asked] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  await ui.press(tab('mine'))
  expect(await goesTo(ui)).toBe('here')
  await ui.press({ key: `answer-${asked.id}` })
  expect(await goesTo(ui)).toBe('teahouse')
  await ui.unmount()
})

test('when the main loop moves the pane goes along, but not from under a letter', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  tea.move([guest('Kettle', 'working', { ...IN_TEAHOUSE, agent: '' })])
  tea.event('presence', { room: 'teahouse', roomId: 3, here: [] })
  await tea.clock.settle()
  expect(await words(ui)).toContain('Rooms follow the work.')
  expect(await goesTo(ui)).toBe('teahouse')
  // It is home now, so there is no way back from it.
  expect(await ui.find({ key: 'door-1' })).toBeUndefined()

  await ui.input({ key: await fieldOf(ui), text: 'Caddy, I', kind: 'change' })
  tea.event('presence', { room: 'here', roomId: 1, here: [] })
  await tea.clock.settle()
  expect(await goesTo(ui)).toBe('teahouse')
  expect(await words(ui)).toContain('Rooms follow the work.')
  expect(tea.asked('look').at(-1)).toMatchObject({ room: '#3' })
  await ui.input({ key: await fieldOf(ui), text: 'Caddy, I like it.' })
  expect(tea.asked('post').at(-1)).toMatchObject({ room: '#3' })
  expect((await ui.find({ key: 'door-1' }))?.text).toBe('← here')
  await ui.unmount()
})

test('/tea go leads there and back, and a room that is not there is never a letter', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const say = async (args: string, kind?: string) => (await $.command.run(typed(args, kind))).text ?? ''
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  expect(await say('go teahouse')).toBe('You are in teahouse. What you write in the pane goes there, and /tea go home leads back.')
  expect(await goesTo(ui)).toBe('teahouse')
  expect(await say('go')).toBe('You are back in here.')
  expect(await goesTo(ui)).toBe('here')
  expect(await say('Go Post')).toContain('You are in post-unity-engine.')
  expect(await say('go lobby')).toBe('You are in the lobby.')
  expect(await goesTo(ui)).toBe('lobby')
  expect(await say('go #3')).toContain('You are in teahouse.')
  expect(await say('go tehouse')).toBe('There is no room called tehouse, and nothing was sent. There are here, lobby, teahouse, post-unity-engine.')
  expect(await goesTo(ui)).toBe('teahouse')
  // Whoever isn't the person hears of no room.
  expect(await say('go teahouse', 'sdk')).toContain('Only the person')
  expect(await say('go nowhere', 'sdk')).not.toContain('teahouse')
  expect(tea.asked('post')).toEqual([])
  await ui.unmount()
})

test('two rooms of one name are told apart', async ($, on) => {
  const twice = [...ROOMS, { id: 6, name: 'teahouse' }]
  const tea = house(on, { ...evening(), rooms: twice })
  await $.session.start(START)
  await tea.clock.settle()
  expect((await $.command.run(typed('go teahouse'))).text).toBe('Which one? teahouse is #3, teahouse is #6.')
  expect(tea.asked('look')).toEqual([])
})

test('what is meant for the board is not sent to everybody', async ($, on) => {
  const tea = house(on, evening())
  tea.answer('post', () => ({ ok: true, post: { id: 1 } }))
  await $.session.start(START)
  await tea.clock.settle()
  for (const order of ['teahouse', 'open teahouse', 'goto Teahouse', 'switch to teahouse', 'cd teahouse', 'to lobby', 'home', 'back', 'lobby', 'rooms', 'help', '?', 'read', 'search', 'Close', 'exit']) {
    const { text } = await $.command.run(typed(order))
    expect([order, text === undefined || text === '']).toEqual([order, false])
    expect([order, tea.asked('post').length]).toEqual([order, 0])
  }
  const letters = ['thanks', 'yes', 'open the window', 'to be honest, yes', 'the teahouse is lovely', 'read this please', 'enter with care', 'home is where the kettle is']
  for (const letter of letters) await $.command.run(typed(letter))
  expect(tea.asked('post').map(request => request.body)).toEqual(letters)
  // There is a way to send anything at all.
  await $.command.run(typed('say help'))
  await $.command.run(typed('say go teahouse'))
  expect(tea.asked('post').slice(-2).map(request => request.body)).toEqual(['help', 'go teahouse'])
})

test('a tea that starts anew finds the person where they were', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  await $.command.run(typed('go teahouse'))
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  const looks = tea.asked('look').length
  tea.die(1)
  await tea.clock.advance(5_000)
  expect(tea.asked('look')).toHaveLength(looks + 1)
  expect(tea.asked('look').at(-1)).toMatchObject({ room: '#3' })
  expect(await words(ui)).toContain('Rooms follow the work.')
  expect(await goesTo(ui)).toBe('teahouse')
  await ui.unmount()
})

test('with an older tea there are no doors, and everything else is as it was', async ($, on) => {
  const { all: _, ...given } = evening()
  const tea = house(on, given)
  const refuse = () => ({ ok: false, error: 'I do not know that.' })
  for (const verb of ['rooms', 'look']) tea.answer(verb, refuse)
  tea.answer('who', request => (request.room === 'session' ? refuse() : { ok: true, guests: given.guests.map(({ roomId: __, ...one }) => one) }))
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(60), surface: 'terminal' })
  expect(await words(ui)).toContain('One draw call.')
  expect(await words(ui)).toMatch(/● Quad ◐ Kettle/)
  await ui.press(tab('who'))
  expect(await words(ui)).toMatch(/here you are here 1 free/)
  expect((await $.command.run(typed('go teahouse'))).text).toContain('nothing was sent')
  expect(tea.asked('post')).toEqual([])
  await ui.unmount()
})

test('news from another room that is for the person still stands above the prompt', async ($, on) => {
  const tea = house(on, evening())
  await $.session.start(START)
  await tea.clock.settle()
  const band = await $.ui.mount({ ...BAND, surface: 'terminal' })
  const far: Post = post('Caddy', 'Ada, look.', { ...IN_TEAHOUSE, to: ['Ada'] })
  await $.command.run(typed(''))
  tea.say(far)
  await tea.clock.settle()
  expect(await band.find({ key: 'read' })).toBeDefined()
  await $.command.run(typed('go teahouse'))
  expect(await band.find({ key: 'read' })).toBeUndefined()
  await band.unmount()
})
