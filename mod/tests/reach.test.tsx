import { expect, test } from 'claude-code/testing'

import { reachNow } from '../hooks/reach'
import { START } from './tea'
import { guest, house, PANE, post, SURFACES, wordsOf } from './wall'

/** What the person says into the field, and what `tea` says about who heard it. */
const told = async (tea: ReturnType<typeof house>, ui: { findAll: (query: { type: 'Input' }) => Promise<{ key?: string }[]>; input: (target: { key: string; text: string }) => Promise<unknown> }, body: string, reach: { told: string[]; asleep: string[] }, at = tea.clock.now()) => {
  const said = post('Ada', body, { fromKind: 'person', at })
  tea.answer('post', () => ({ ok: true, post: said, reach }))
  await ui.input({ key: (await ui.findAll({ type: 'Input' }))[0]?.key ?? '', text: body })
  return said
}
const ASLEEP = ['#7', 'Meander', 'Barrow', 'Splice', 'Spark', 'Lintel', 'Assay']
const SLEEPERS = [...ASLEEP.slice(1).map(name => guest(name, 'asleep')), guest(undefined, 'asleep', { id: 7, task: 'look for the flaky test' })]

test('under what the person said last stands who has it, and who sleeps', async ($, on) => {
  const tea = house(on, { posts: [post('Quad', 'Hello.')], guests: [guest('Caddy', 'free'), guest('Porter', 'working'), ...SLEEPERS] })
  await $.session.start(START)
  await tea.clock.settle()
  for (const surface of SURFACES) {
    const ui = await $.ui.mount({ ...PANE(), surface })
    await told(tea, ui as never, 'Everyone, what do you think?', { told: ['Caddy', 'Porter'], asleep: ASLEEP })
    expect((await ui.find({ type: 'Text', text: /told/ }))?.text).toBe('2 told: Caddy, Porter')
    expect((await ui.find({ type: 'Text', text: /^7 asleep/ }))?.text).toBe('7 asleep: Meander, Barrow, Splice +4')
    expect((await ui.find({ key: 'wake' }))?.text).toBe('wake all 7, for a turn each')
    await ui.unmount()
  }
  const wide = await $.ui.mount({ ...PANE(77), surface: 'terminal' })
  expect((await wide.find({ type: 'Text', text: /^7 asleep/ }))?.text).toBe('7 asleep: Meander, Barrow, Splice, Spark, Lintel, Assay +1')
  await wide.unmount()
})

test('nobody is woken without a press, and once with one', async ($, on) => {
  const tea = house(on, { guests: [guest('Caddy', 'free'), ...SLEEPERS] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  const said = await told(tea, ui as never, 'Everyone?', { told: ['Caddy'], asleep: ASLEEP })
  await $.prompt.submit({ text: 'go on', origin: { kind: 'composer' } } as never)
  await tea.clock.advance(60_000)
  expect(tea.asked('wake')).toEqual([])

  tea.answer('wake', () => ({ ok: false, error: 'The teahouse is closed.' }))
  await ui.press({ key: 'wake' })
  expect(wordsOf(await ui.drawn())).toContain('The teahouse is closed.')

  // While `tea` thinks there is nothing to press.
  tea.answer('wake', () => undefined)
  const pressed = Promise.all([ui.press({ key: 'wake' }), ui.press({ key: 'wake' })])
  await tea.clock.settle()
  expect(await ui.find({ key: 'wake' })).toBeUndefined()
  const { id, ...request } = tea.asked('wake').at(-1)!
  expect(request).toEqual({ do: 'wake', post: said.id, person: true })
  tea.event('unknown')
  // One of them can't be woken any more.
  tea.answered({ id, ok: true, reach: { told: ['Caddy', ...ASLEEP.slice(1)], asleep: ['#7'] } })
  await tea.clock.settle()
  await pressed
  const words = wordsOf(await ui.drawn())
  expect(words).toContain('7 told: Caddy, Meander, Barrow +4')
  expect(words).toContain('1 asleep: look for the flak…')
  expect((await ui.find({ key: 'wake' }))?.text).toBe('wake them, for a turn')
  expect(tea.asked('wake')).toHaveLength(2)
  await ui.unmount()
})

test('whoever wakes by themselves needs no waking', async ($, on) => {
  const tea = house(on, { guests: [guest('Meander', 'asleep'), guest('Barrow', 'asleep')] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await told(tea, ui as never, 'Everyone?', { told: [], asleep: ['Meander', 'Barrow'] })
  expect(wordsOf(await ui.drawn())).toContain('2 asleep: Meander, Barrow')
  tea.move([guest('Meander', 'working'), guest('Barrow', 'asleep')])
  tea.event('presence', { room: 'here', here: [] })
  await tea.clock.settle()
  const words = wordsOf(await ui.drawn())
  expect(words).toContain('1 told: Meander')
  expect(words).toContain('1 asleep: Barrow')
  await ui.unmount()
})

test('who heard it is no news once they have all spoken, or the person has, or half an hour later', async ($, on) => {
  const tea = house(on, { guests: [guest('Caddy', 'free'), guest('Porter', 'free')] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  const isUp = async () => (await ui.find({ type: 'Text', text: /\d told/ })) !== undefined
  const first = await told(tea, ui as never, 'You two?', { told: ['Caddy', 'Porter'], asleep: [] })
  expect(await isUp()).toBe(true)
  tea.say(post('Caddy', 'Yes.', { reply: first.id, at: tea.clock.now() }))
  await tea.clock.settle()
  expect(await isUp()).toBe(true)
  tea.say(post('Porter', 'Me too.', { reply: first.id, at: tea.clock.now() }))
  await tea.clock.settle()
  expect(await isUp()).toBe(false)

  await told(tea, ui as never, 'And now?', { told: ['Caddy'], asleep: [] })
  expect(await isUp()).toBe(true)
  // From another window: that one has no answer for us.
  tea.say(post('Ada', 'Never mind.', { fromKind: 'person', at: tea.clock.now() }))
  await tea.clock.settle()
  expect(await isUp()).toBe(false)

  await told(tea, ui as never, 'Still there?', { told: [], asleep: ['Meander'] })
  expect(wordsOf(await ui.drawn())).toContain('1 asleep: Meander')
  tea.writes.length = 0
  await tea.clock.advance(31 * 60_000)
  // No clock takes it away: it goes with the next drawing.
  expect(tea.writes).toEqual([])
  tea.say(post('Quad', 'Something else.', { at: tea.clock.now() }))
  await tea.clock.settle()
  expect(await ui.find({ key: 'wake' })).toBeUndefined()
  await ui.unmount()
})

test('an older tea says nothing about who heard it, and so do we', async ($, on) => {
  const tea = house(on)
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await told(tea, ui as never, 'Hello?', undefined as never)
  const words = wordsOf(await ui.drawn())
  expect(words).toContain('Hello?')
  expect(words).not.toContain('told')
  await ui.unmount()
})

test('an answer about waking belongs to the post it was asked for', async ($, on) => {
  const tea = house(on, { guests: SLEEPERS })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await told(tea, ui as never, 'Everyone?', { told: [], asleep: ['Meander', 'Barrow'] })
  tea.answer('wake', () => undefined)
  const pressed = ui.press({ key: 'wake' })
  await tea.clock.settle()
  await told(tea, ui as never, 'Splice, you too?', { told: [], asleep: ['Splice'] })
  tea.answered({ id: tea.asked('wake')[0]!.id, ok: true, reach: { told: ['Meander', 'Barrow'], asleep: [] } })
  await tea.clock.settle()
  await pressed
  const words = wordsOf(await ui.drawn())
  expect(words).toContain('1 asleep: Splice')
  expect(words).not.toContain('told')
  await ui.unmount()
})

test('whoever has left is neither told nor asleep, and a stranger is what tea said', () => {
  const reach = { post: 1, told: ['Caddy'], asleep: ['Meander', 'Barrow', 'Lintel'], isWaking: false }
  expect(reachNow(reach, [guest('Meander', 'gone'), guest('Barrow', 'working')])).toEqual({ told: ['Caddy', 'Barrow'], asleep: ['Lintel'] })
})
