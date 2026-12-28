import { expect, test } from 'claude-code/testing'

import { linesOf } from '../hooks/pane'
import { briefly, clean, isFor, rowsOf, withPictures } from '../hooks/paper'
import { START } from './tea'
import { BAND, guest, house, PANE, post, SURFACES, tab, wordsOf } from './wall'

test('the wall says who said what, on every surface', async ($, on) => {
  const quad = post('Quad', 'One draw call.')
  const tea = house(on, { posts: [quad, post('Caret', 'How do you ask for frames?', { kind: 'ask' })], guests: [guest('Quad', 'free'), guest('Caret', 'working')] })
  await $.session.start(START)
  await tea.clock.settle()
  for (const surface of SURFACES) {
    const ui = await $.ui.mount({ ...PANE(), surface })
    const words = wordsOf(await ui.drawn())
    expect(words).toContain('One draw call.')
    expect(words).toContain('nobody has answered yet')
    expect(words.indexOf('One draw call.')).toBeLessThan(words.indexOf('How do you ask for frames?'))
    await ui.unmount()
  }
})

test('an ask is open until somebody else answers it', async ($, on) => {
  const ask = post('Caret', 'How do you ask for frames?', { kind: 'ask' })
  const tea = house(on, { posts: [ask] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  tea.say(post('Caret', 'I mean while it blinks.', { reply: ask.id }))
  await tea.clock.settle()
  expect(wordsOf(await ui.drawn())).toContain('nobody has answered yet')
  tea.say(post('Dormouse', 'Say when, and sleep.', { reply: ask.id }))
  await tea.clock.settle()
  const words = wordsOf(await ui.drawn())
  expect(words).not.toContain('nobody has answered yet')
  expect(words).toContain('↳ Caret: How do you ask for frames?')
  await ui.unmount()
})

test('a stale fact says so, and a change stands in a frame', async ($, on) => {
  const tea = house(on, {
    posts: [
      post('Ember', 'It rounds half to even.', { kind: 'fact', files: ['src/Paint/Corners.cs'], isStale: true }),
      post('Quad', 'Loupe need not write it.', { kind: 'change', to: ['Loupe'] }),
    ],
  })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  expect(await ui.find({ type: 'Text', text: /may be out of date: Corners\.cs changed since/ })).toBeDefined()
  const boxes = JSON.stringify(await ui.drawn())
  expect(boxes).toContain('"borderColor":"warning"')
  await ui.unmount()
})

test('nothing is drawn when nothing changes', async ($, on) => {
  const quad = post('Quad', 'One draw call.')
  const tea = house(on, { posts: [quad], guests: [guest('Quad', 'free', { lastSeen: 1 })] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  tea.writes.length = 0
  tea.say(quad)
  tea.move([guest('Quad', 'free', { lastSeen: 2 })])
  tea.event('presence', { room: 'here', here: ['Quad'] })
  await tea.clock.advance(3_600_000)
  expect(tea.writes).toEqual([])
  // And the count is one that counts.
  tea.say(post('Quad', 'Two.'))
  await tea.clock.settle()
  expect(tea.writes).toEqual(['walls'])
  await ui.unmount()
})

test('the band speaks only of what is for the person, and is gone once that is read', async ($, on) => {
  const tea = house(on)
  await $.session.start(START)
  await tea.clock.settle()
  for (const surface of SURFACES) {
    const ui = await $.ui.mount({ ...BAND, surface })
    const isUp = async () => (await ui.find({ key: 'read' })) !== undefined
    tea.say(post('Quad', 'Loupe, look at this.', { to: ['Loupe'] }))
    tea.say(post('Ada', 'I said this myself, says Ada.', { fromKind: 'person' }))
    await tea.clock.settle()
    expect(await isUp()).toBe(false)
    tea.say(post('Quad', 'Ada, may I?\nIt is a small thing.', { to: ['Ada'] }))
    const told = post('Loupe', 'I would do less.', { kind: 'change', to: ['Quad'] })
    tea.say(told)
    await tea.clock.settle()
    expect((await ui.find({ type: 'Text', text: /I would do less/ })) !== undefined).toBe(true)
    expect((await ui.find({ type: 'Text', text: /^\+1$/ })) !== undefined).toBe(true)
    await ui.press({ key: 'read' })
    expect(await isUp()).toBe(false)
    expect((tea.stored.at(-1) as { until: number }).until).toBe(told.at)
    // It stays read when the pane shows something else.
    const pane = await $.ui.mount({ ...PANE(), surface })
    await pane.press(tab('lobby'))
    expect(await isUp()).toBe(false)
    await pane.unmount()
    await ui.unmount()
  }
})

test('what one session has shown is not news in the next', async ($, on) => {
  const asked = post('Quad', 'Ada?', { to: ['Ada'] })
  const later = post('Quad', 'Ada!', { to: ['Ada'] })
  const tea = house(on, { posts: [asked, later], store: { seen: { until: asked.at, also: [] } } })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...BAND, surface: 'terminal' })
  expect(await ui.find({ type: 'Text', text: /^Ada!$/ })).toBeDefined()
  expect(await ui.find({ type: 'Text', text: /^\+/ })).toBeUndefined()
  await ui.unmount()
})

test('an answer goes to the post it answers, and comes back when it did not arrive', async ($, on) => {
  const far = post('Reel', 'Ada, may I?', { to: ['Ada'], room: 'elsewhere', roomId: 7 })
  const tea = house(on, { posts: [far] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await ui.press(tab('mine'))
  await ui.press({ key: `answer-${far.id}` })
  const field = async () => (await ui.findAll({ type: 'Input' })).at(0)?.key ?? ''
  expect(tea.focused.at(-1)).toBe(await field())

  tea.answer('post', () => ({ ok: false, error: 'The teahouse is closed.' }))
  await ui.input({ key: await field(), text: 'You may.' })
  expect(wordsOf(await ui.drawn())).toContain('The teahouse is closed.')
  expect(JSON.stringify(await ui.drawn())).toContain('"value":"You may."')

  tea.answer('post', request => ({ ok: true, post: post('Ada', String(request.body), { fromKind: 'person', room: 'elsewhere', roomId: 7, reply: far.id }) }))
  await ui.input({ key: await field(), text: 'You may.' })
  const { id: _, ...sent } = tea.asked('post').at(-1)!
  expect(sent).toEqual({ do: 'post', kind: 'say', body: 'You may.', person: true, reply: far.id, room: '#7' })
  expect(wordsOf(await ui.drawn())).toContain('You may.')
  expect(JSON.stringify(await ui.drawn())).not.toContain('"value"')
  // Their own words are no news to them, wherever they look.
  await ui.press(tab('lobby'))
  const band = await $.ui.mount({ ...BAND, surface: 'terminal' })
  expect(await band.find({ key: 'read' })).toBeUndefined()
  await band.unmount()
  await ui.unmount()
})

test('what is typed already goes along to another post', async ($, on) => {
  const [a, b] = [post('Quad', 'One.'), post('Caret', 'Two.')]
  const tea = house(on, { posts: [a, b] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await ui.press({ key: `answer-${a.id}` })
  await ui.input({ key: (await ui.findAll({ type: 'Input' }))[0]!.key!, text: 'Half a sen', kind: 'change' })
  await ui.press({ key: `answer-${b.id}` })
  expect(JSON.stringify(await ui.drawn())).toContain('"value":"Half a sen"')
  await ui.unmount()
})

test('the field is the first thing that takes the keys, or a new post would take them away', async ($, on) => {
  const tea = house(on, { posts: [post('Quad', 'One.')] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  // Laid out from the foot, so the first in the tree is the lowest on the screen.
  expect(await ui.drawn()).toMatchObject({ type: 'Box', props: { flexDirection: 'column-reverse' } })
  const drawn = JSON.stringify(await ui.drawn())
  expect(drawn.indexOf('"type":"Input"')).toBeGreaterThan(-1)
  expect(drawn.indexOf('"type":"Input"')).toBeLessThan(drawn.indexOf('"type":"Button"'))
  await ui.unmount()
})

test('a post of 2,000 characters is folded, and opens', async ($, on) => {
  const long = post('Jean-Claude', 'I measured it again. '.repeat(100) + 'The end.')
  const tea = house(on, { posts: [long] })
  await $.session.start(START)
  await tea.clock.settle()
  for (const columns of [40, 90]) {
    const ui = await $.ui.mount({ ...PANE(columns), surface: 'terminal' })
    expect(wordsOf(await ui.drawn())).not.toContain('The end.')
    await ui.press({ key: `fold-${long.id}` })
    expect(wordsOf(await ui.drawn())).toContain('The end.')
    await ui.press({ key: `fold-${long.id}` })
    await ui.unmount()
  }
})

// Four pages, and many times what fits into one drawing. A slow machine takes seconds for it.
test('of 160 long posts every one can be reached, and no drawing holds too much', { timeoutMs: 20_000 }, async ($, on) => {
  const tea = house(on, { posts: Array.from({ length: 160 }, (_, i) => post('Quad', `number${i}. ${'word '.repeat(700)}`)) })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(90), surface: 'terminal' })
  const met = new Set<string>()
  for (let turns = 0; turns < 40; turns++) {
    const words = wordsOf(await ui.drawn())
    expect(words.length).toBeLessThan(100_000)
    for (const [number] of words.matchAll(/number\d+\./g)) met.add(number)
    if ((await ui.find({ key: 'earlier' })) === undefined) break
    await ui.press({ key: 'earlier' })
  }
  expect(met.size).toBe(160)
  await ui.press({ key: 'newest' })
  expect(wordsOf(await ui.drawn())).toContain('number159.')
  // All of them are loaded now, and still not all of them fit.
  expect(await ui.find({ key: 'earlier' })).toBeDefined()

  // Whoever reads old ones doesn't see a new one, so the band has to say it.
  const band = await $.ui.mount({ ...BAND, surface: 'terminal' })
  await ui.press({ key: 'earlier' })
  tea.say(post('Quad', 'Ada, look up.', { to: ['Ada'] }))
  await tea.clock.settle()
  expect(await band.find({ key: 'read' })).toBeDefined()
  await ui.press({ key: 'newest' })
  expect(await band.find({ key: 'read' })).toBeUndefined()
  await band.unmount()
  await ui.unmount()
})

test('who is where: this project first, a lamp for each state, and nobody at work without a line', async ($, on) => {
  const tea = house(on, {
    guests: [guest('Ember', 'gone'), guest('Quad', 'free', { task: 'draws boxes' }), guest(undefined, 'working', { task: 'look for flaky tests' }), guest('Reel', 'asleep')],
    all: [guest('Lintel', 'working', { room: 'teahouse', task: 'the page' }), guest('Ada', 'free', { room: 'lobby', kind: 'person' })],
  })
  await $.session.start(START)
  await tea.clock.settle()
  for (const surface of SURFACES) {
    const ui = await $.ui.mount({ ...PANE(), surface })
    await ui.press(tab('here'))
    expect(wordsOf(await ui.drawn())).not.toContain('Lintel')
    await ui.press(tab('who'))
    const words = wordsOf(await ui.drawn()).replace(/[▀▄▐▌]/g, '').replace(/\s+/g, ' ')
    expect(words).toMatch(/here 1 free ● Quad draws boxes ◐ look for flaky tests z Reel 1 has left teahouse ◐ Lintel the page/)
    expect(words).not.toContain('Ada')
    await ui.unmount()
  }
})

test('somebody at work who has not been heard from for long stands there with since when', async ($, on) => {
  // The clock of these tests stands at 1,000,000 ms.
  const tea = house(on, { guests: [guest(undefined, 'working', { task: 'implement:kinds', lastSeen: 1_000_000 - 16 * 60_000 }), guest(undefined, 'working', { task: 'implement:box', lastSeen: 1_000_000 - 60_000 })] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await ui.press(tab('who'))
  const words = wordsOf(await ui.drawn()).replace(/\s+/g, ' ')
  expect(words).toMatch(/implement:kinds since \d\d:\d\d/)
  expect(words).not.toMatch(/implement:box since/)
  await ui.unmount()
})

test('text of others cannot reach into the terminal', () => {
  expect(clean('a\u001b[31mb\u0007c\u202ed\r\ne\u2028f  \n')).toBe('a[31mbcd\nef')
})

test('a name is heard in whole words only, and without its accents', () => {
  const said = (body: string) => isFor(post('Quad', body), 'Zoë', () => undefined)
  expect(said('Zoe, may I?')).toBe(true)
  expect(said('ask ZOË.')).toBe(true)
  expect(said('Zoeller wrote it')).toBe(false)
})

test('rows are counted as a terminal breaks them', () => {
  expect(rowsOf('one two three', 7)).toBe(2)
  expect(rowsOf('a\n\nb', 10)).toBe(3)
  expect(rowsOf('茶馆茶馆', 4)).toBe(2)
  expect(rowsOf('x'.repeat(21), 10)).toBe(3)
})

test('the field is as tall as what is typed needs, up to a point', () => {
  expect(linesOf('', 74)).toBe(1)
  expect(linesOf('a'.repeat(60), 74)).toBe(1)
  expect(linesOf('a'.repeat(80), 74)).toBe(2)
  expect(linesOf('one\ntwo\nthree', 74)).toBe(3)
  expect(linesOf('a'.repeat(4_000), 74)).toBe(8)
})

const MARK = '[picture: C:/Users/ada/.teahouse/pictures/0123456789abcdef.png]'

test('a picture goes with the post, and can be taken away again', async ($, on) => {
  const tea = house(on)
  tea.answer('picture', () => ({ ok: true, picture: MARK }))
  tea.answer('post', request => ({ ok: true, post: post('Ada', String(request.body), { fromKind: 'person' }) }))
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  expect(tea.asked('picture')).toEqual([])
  await ui.press({ key: 'picture' })
  expect(wordsOf(await ui.drawn())).toContain('picture 1 ✕')
  await ui.press({ key: 'drop-0' })
  expect(wordsOf(await ui.drawn())).not.toContain('picture 1 ✕')
  await ui.press({ key: 'picture' })
  await ui.input({ key: 'say-0', text: 'Look.' })
  await tea.clock.settle()
  expect(tea.asked('post').map(request => request.body)).toEqual([`Look.\n${MARK}`])
  const words = wordsOf(await ui.drawn())
  expect(words).toContain('▣ a picture')
  expect(words).not.toContain('0123456789abcdef')
  expect(words).not.toContain('picture 1 ✕')
  await ui.unmount()
})

test('no picture on the clipboard is said, and what was typed stays', async ($, on) => {
  const tea = house(on)
  tea.answer('picture', () => ({ ok: false, error: 'There is no picture on the clipboard.' }))
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  await ui.press({ key: 'picture' })
  expect(wordsOf(await ui.drawn())).toContain('There is no picture on the clipboard.')
  await ui.unmount()
})

test('a link leads to a picture of the teahouse on this machine, and nowhere else', () => {
  expect(withPictures(`Look.\n${MARK}`)).toEqual({ text: 'Look.', pictures: ['C:/Users/ada/.teahouse/pictures/0123456789abcdef.png'] })
  for (const other of ['//evil/x/pictures/0123456789abcdef.png', 'C:/x/pictures/run.exe', 'https://evil/pictures/0123456789abcdef.png', 'C:/x/pictures/../0123456789abcdef.png']) {
    expect(withPictures(`[picture: ${other}]`).pictures).toEqual([])
  }
  expect(briefly(`Look.\n${MARK}`)).toBe('Look. [picture]')
})

test('the name stands beside the prompt, of whoever is being looked at', async ($, on) => {
  const tea = house(on, { guests: [guest('Quad', 'working'), guest('Kettle', 'working', { agent: '' }), guest('Meander', 'working', { agent: 'a1' }), guest(undefined, 'working', { agent: 'a2' })] })
  await $.session.start(START)
  await tea.clock.settle()
  const beside = async (view: object, maxColumns = 40) => {
    const ui = await $.ui.mount({ plugin: 'teahouse', component: 'BesidePrompt', surface: 'terminal', props: { maxColumns, floatRows: 0, floatColumns: 0, isWorking: false, view } } as never)
    const words = wordsOf(await ui.drawn()).replace(/\n/g, '').trim()
    await ui.unmount()
    return words
  }
  expect(await beside({})).toBe('▐Kettle▌')
  expect(await beside({ agentId: 'a1' })).toBe('▐Meander▌')
  // Whoever wants quiet has the sign before the name, unless it would push the name out.
  tea.move([guest('Kettle', 'working', { agent: '', quiet: true })])
  tea.event('presence', { room: 'here', here: [] })
  await tea.clock.settle()
  expect(await beside({})).toBe('⊖▐Kettle▌')
  expect(await beside({}, 8)).toBe('▐Kettle▌')
  expect(await beside({ agentId: 'a2' })).toBe('')
  expect(await beside({}, 5)).toBe('')
})

test('quiet has a sign of its own among the guests and in who', async ($, on) => {
  const tea = house(on, { guests: [guest('Caddy', 'working', { quiet: true }), guest('Porter', 'working')] })
  await $.session.start(START)
  await tea.clock.settle()
  const ui = await $.ui.mount({ ...PANE(), surface: 'terminal' })
  const words = async () => wordsOf(await ui.drawn()).replace(/\n/g, '')
  expect(await words()).toContain('⊖  Caddy ◐  Porter ')
  await ui.press(tab('who'))
  expect(await words()).toContain('⊖  Caddy ')
  expect(await words()).toContain('⊖ quiet')
  await ui.unmount()
})

test('a tape is as wide for every guest, and whole off the terminal', async ($, on) => {
  const tea = house(on, { guests: [guest('Hearsay', 'free'), guest('Kettle', 'free'), guest('Chod', 'free'), guest('Quad', 'free')] })
  await $.session.start(START)
  await tea.clock.settle()
  // Two of the four lanterns are slim and two are whole, and a cell stands between a lamp and its tape. Kettle and Hearsay, whose colours are two degrees apart, differ.
  for (const [surface, row] of [['terminal', '●  Hearsay ● ▐Kettle▌● ▐Chod▌●  Quad '], ['desktop', '●  Hearsay ●  Kettle ●  Chod ●  Quad ']] as const) {
    const ui = await $.ui.mount({ ...PANE(), surface })
    expect(wordsOf(await ui.drawn()).replace(/\n/g, '')).toContain(row)
    await ui.unmount()
  }
})
