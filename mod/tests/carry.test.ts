import { expect, test } from 'claude-code/testing'

import { START, teahouse } from './tea'

const DONE = { answer: '', durationMs: 1, isAborted: false, reason: 'answer' } as const

test('the main loop gets its arrival with its first turn, and nothing before', async ($, on) => {
  const tea = teahouse(on, { opens: () => ({ ok: true, room: { id: '1', name: 'here' }, arrival: 'Welcome.' }) })
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.rows()).toEqual([])
  await $.turn.start({ text: 'hi', turnId: 't1' })
  expect(tea.rows()).toEqual(['main: Welcome.'])
  expect(tea.asked('open')).toEqual([{ do: 'open', id: 1, session: 'session-1', cwd: 'D:/work', model: 'opus', interactive: true, person: 'Ada' }])
  await $.turn.complete({ ...DONE, turnId: 't1' })
  await $.turn.start({ text: 'more', turnId: 't2' })
  expect(tea.rows()).toEqual(['main: Welcome.'])
})

test('tea hears for how long the engine keeps a session that is over, when that is set', async ($, on) => {
  const tea = teahouse(on)
  on('settings.read', () => ({ value: { cleanupPeriodDays: 3650 } }) as never)
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.asked('open')[0]?.keeps).toBe(3650)
})

test('what is held comes before the prompt that starts the turn, and not into a running one or with a command', async ($, on) => {
  const tea = teahouse(on)
  const prompt = { text: 'hi', wait: false, origin: { kind: 'composer' } } as const
  await $.session.start(START)
  await tea.clock.settle()
  tea.say({ event: 'deliver', delivery: 1, text: 'one', wake: false })
  await tea.clock.settle()
  await $.prompt.submit({ ...prompt, command: { name: 'tea', args: '' } } as never)
  expect(tea.rows()).toEqual([])
  await $.prompt.submit(prompt)
  expect(tea.rows()).toEqual(['main: one'])
  await $.classic.PostToolBatch({ tool_calls: [] })
  await tea.clock.settle()
  expect(tea.asked('carried').length).toBe(1)
})

test('a wake brings along what was held', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await tea.clock.settle()
  tea.say({ event: 'deliver', delivery: 1, text: 'one', wake: false })
  tea.say({ event: 'deliver', delivery: 2, text: 'two', wake: true })
  await tea.clock.settle()
  expect(tea.prompts).toEqual(['one\n\ntwo'])
  expect(tea.rows()).toEqual([])
  expect(tea.asked('carried').map(request => request.delivery)).toEqual([1, 2])
})

test('nothing to say adds nothing', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' })
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  await $.turn.start({ text: 'count', turnId: 't2', agentId: 'a1' })
  await tea.clock.settle()
  expect(tea.rows()).toEqual([])
})

test('after a reload, a main loop that only waits for its agents is free, and a letter wakes it', async ($, on) => {
  const tea = teahouse(on, { status: 'busy' })
  tea.agents.push({ id: 'a1', description: 'draw the world', model: 'opus', status: 'running' })
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.asked('turn').map(({ on }) => on)).toEqual([])
  tea.say({ event: 'deliver', delivery: 1, text: 'Are you awake?', wake: true })
  await tea.clock.settle()
  expect(tea.prompts).toEqual(['Are you awake?'])
})

test('after a reload in the middle of a turn, the main loop is at work, at the latest when it takes a step', async ($, on) => {
  const tea = teahouse(on, { status: 'busy' })
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.asked('turn').map(({ on }) => on)).toEqual([true])
})

test('with agents beside it, its next step says that the main loop is at work', async ($, on) => {
  const tea = teahouse(on, { status: 'busy' })
  tea.agents.push({ id: 'a1', description: 'draw the world', model: 'opus', status: 'running' })
  await $.session.start(START)
  await $.classic.PostToolBatch({ tool_calls: [{ tool_name: 'Read', tool_input: {}, tool_use_id: 'x' }], agent_id: 'a1' })
  await tea.clock.settle()
  expect(tea.asked('turn').map(({ on }) => on)).toEqual([])
  await $.classic.PostToolBatch({ tool_calls: [{ tool_name: 'Read', tool_input: {}, tool_use_id: 'y' }] })
  await tea.clock.settle()
  expect(tea.asked('turn').map(({ on }) => on)).toEqual([true])
  tea.say({ event: 'deliver', delivery: 1, text: 'one', wake: true })
  await tea.clock.settle()
  expect(tea.prompts).toEqual([])
  expect(tea.rows()).toContain('main: one')
})

test('an agent that was at work before the mod was loaded is greeted, with its task, and one that has finished is not', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'draw the world', model: 'opus', status: 'running' }, { id: 'a2', description: 'count', model: 'haiku', status: 'completed' })
  tea.answer('arrive', () => ({ ok: true, arrival: 'Welcome.' }))
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.asked('arrive').map(({ agent, task }) => [agent, task])).toEqual([['a1', 'draw the world']])
  expect(tea.rows()).toEqual(['a1: Welcome.'])
})

test('a subagent arrives, falls asleep and arrives again as the same one', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count things', model: 'haiku' })
  tea.answer('arrive', () => ({ ok: true, arrival: 'For you.' }))
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  expect(tea.rows()).toEqual(['a1: For you.'])
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'a1' })
  await $.turn.start({ text: 'again', turnId: 't2', agentId: 'a1' })
  const told = tea.heard.filter(request => request.agent === 'a1').map(request => request.do)
  expect(told).toEqual(['arrive', 'asleep', 'arrive'])
  expect(tea.asked('arrive')[0]).toEqual({ do: 'arrive', id: 2, agent: 'a1', task: 'count things', model: 'haiku', touched: ['count'] })
})

test('an errand of the engine is no guest', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  const turn = $.turn.start({ text: 'summarize', turnId: 't1', agentId: 'compaction' })
  // It could be a workflow's agent whose spawn is answered a moment later. That long, and no longer.
  await tea.clock.advance(200)
  await turn
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'compaction' })
  await tea.clock.settle()
  expect(tea.heard.map(request => request.do)).toEqual(['open'])
})

test('a delivery reaches the loop it is for, and is reported as carried', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' })
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  tea.say({ event: 'deliver', delivery: 7, agent: 'a1', text: 'Dormouse says é\n', wake: false })
  await tea.clock.settle()
  expect(tea.rows()).toEqual(['a1: Dormouse says é\n'])
  expect(tea.asked('carried')).toEqual([])
  // A request follows a batch of tools, and takes it along.
  await $.classic.PostToolBatch({ tool_calls: [], agent_id: 'a1' })
  await tea.clock.settle()
  expect(tea.asked('carried').map(request => request.delivery)).toEqual([7])
  // Asleep: it has a mailbox, and the mod says nothing.
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'a1' })
  tea.say({ event: 'deliver', delivery: 8, agent: 'a1', text: 'too late', wake: false })
  await tea.clock.settle()
  expect(tea.rows().length).toBe(1)
  expect(tea.asked('carried').length).toBe(1)
})

test('what comes while an agent writes its last words is only reported when it was read', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' })
  const row = (role: string, text: string) => ({ role, content: [{ type: 'text', text }] })
  // As the engine has it: the one that no request took is there as well, behind the last words.
  on('session.messages', () => ({ value: [row('user', 'Note from a plugin:\nin "time"\n> yes'), row('assistant', 'done'), row('user', 'Note from a plugin:\ntoo late')] }) as never)
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  tea.say({ event: 'deliver', delivery: 7, agent: 'a1', text: 'in "time"\n> yes\n', wake: false })
  tea.say({ event: 'deliver', delivery: 8, agent: 'a1', text: 'too late\n', wake: false })
  await tea.clock.settle()
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'a1' })
  await tea.clock.settle()
  const told = tea.heard.filter(request => request.do === 'carried' || request.do === 'asleep')
  expect(told.map(request => [request.do, request.delivery])).toEqual([['carried', 7], ['asleep', undefined]])
})

test('an idle main loop is left alone until its next turn, and gets everything as one row', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  await $.turn.complete({ ...DONE, turnId: 't1' })
  tea.say({ event: 'deliver', delivery: 1, text: 'one', wake: false })
  tea.say({ event: 'deliver', delivery: 2, text: 'two', wake: false })
  await tea.clock.settle()
  expect(tea.rows()).toEqual([])
  expect(tea.asked('carried')).toEqual([])
  await $.turn.start({ text: 'more', turnId: 't2' })
  expect(tea.rows()).toEqual(['main: one\n\ntwo'])
  await tea.clock.settle()
  expect(tea.asked('carried')).toEqual([])
  await $.classic.PostToolBatch({ tool_calls: [] })
  await tea.clock.settle()
  expect(tea.asked('carried').map(request => request.delivery)).toEqual([1, 2])
})

test('what comes during the last words of the main loop lies there, and tea may start a turn for it', async ($, on) => {
  const tea = teahouse(on)
  const row = (role: string, text: string) => ({ role, content: [{ type: 'text', text }] })
  on('session.messages', () => ({ value: [row('user', 'Note:\nin time'), row('assistant', 'done'), row('user', 'Note:\ntoo late')] }) as never)
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  tea.say({ event: 'deliver', delivery: 7, text: 'in time', wake: false })
  tea.say({ event: 'deliver', delivery: 8, text: 'too late', wake: false })
  await tea.clock.settle()
  await $.turn.complete({ ...DONE, turnId: 't1' })
  await tea.clock.settle()
  const told = () => tea.heard.filter(request => request.do === 'carried' || request.do === 'turn').map(({ id: _, ...request }) => request)
  expect(told()).toEqual([{ do: 'turn', on: true }, { do: 'carried', delivery: 7 }, { do: 'turn', on: false, unread: [8] }])
  // Sent again without a wake it goes on lying there. With one, a line starts the turn, and the letter isn't said twice.
  tea.say({ event: 'deliver', delivery: 8, text: 'It is above.', wake: false })
  await tea.clock.settle()
  expect(tea.prompts).toEqual([])
  tea.say({ event: 'deliver', delivery: 8, text: 'It is above.', wake: true })
  await tea.clock.settle()
  expect(tea.prompts).toEqual(['It is above.'])
  await $.turn.start({ text: 'It is above.', turnId: 't2' })
  await $.classic.PostToolBatch({ tool_calls: [] })
  await tea.clock.settle()
  expect(told().at(-1)).toEqual({ do: 'carried', delivery: 8 })
  expect(tea.rows()).toEqual(['main: in time', 'main: too late'])
})

test('tea hears when the person has typed something, and not when it was somebody else or started nothing', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await tea.clock.settle()
  const prompt = { text: 'hi', wait: false }
  await $.prompt.submit({ ...prompt, origin: { kind: 'task-notification' } })
  await $.prompt.submit({ ...prompt, origin: { kind: 'composer' }, command: { name: 'tea', args: 'who' } } as never)
  await tea.clock.settle()
  expect(tea.asked('turn')).toEqual([])
  await $.prompt.submit({ ...prompt, origin: { kind: 'composer' } })
  await $.prompt.submit({ ...prompt, origin: { kind: 'bridge' }, turnId: 't1' })
  await tea.clock.settle()
  expect(tea.asked('turn').map(({ id: _, ...request }) => request)).toEqual([1, 2].map(() => ({ do: 'turn', on: true, person: true })))
})

test('the person wakes an idle session, and a sleeping agent', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' })
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'a1' })
  await tea.clock.settle()
  tea.say({ event: 'deliver', delivery: 1, text: 'Ada, through the board: hello', wake: true })
  tea.say({ event: 'deliver', delivery: 2, agent: 'a1', text: 'Ada, through the board: you too', wake: true })
  await tea.clock.settle()
  expect(tea.prompts).toEqual(['Ada, through the board: hello'])
  expect(tea.sent).toEqual([['a1', 'Ada, through the board: you too']])
  expect(tea.rows()).toEqual([])
  expect(tea.asked('carried').map(request => request.delivery)).toEqual([1, 2])
})

test('a character cut in two by the pipe is whole again', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  const bytes = new TextEncoder().encode(`${JSON.stringify({ event: 'deliver', delivery: 1, text: '茶馆', wake: false })}\n`)
  const middle = bytes.indexOf(0xe8) + 1
  tea.push(bytes.slice(0, middle))
  await tea.clock.settle()
  tea.push(bytes.slice(middle))
  await tea.clock.settle()
  expect(tea.rows()).toEqual(['main: 茶馆'])
})

test('work is a step, and talk alone is not', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku', status: 'running' })
  await $.session.start(START)
  await tea.clock.settle()
  const call = (tool_name: string) => ({ tool_name, tool_input: {}, tool_use_id: 'x' })
  await $.classic.PostToolBatch({ tool_calls: [call('mcp__teahouse__tea')], agent_id: 'a1' })
  await $.classic.PostToolBatch({ tool_calls: [call('mcp__teahouse__tea'), call('Read')], agent_id: 'a1' })
  await $.classic.PostToolBatch({ tool_calls: [call('Read')] })
  await tea.clock.settle()
  expect(tea.asked('step').map(request => request.agent)).toEqual(['a1', undefined])
})

test('a step says which files and commands it was about, and nothing else of them', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await tea.clock.settle()
  const call = (tool_name: string, tool_input: unknown) => ({ tool_name, tool_input, tool_use_id: 'x' })
  await $.classic.PostToolBatch({ tool_calls: [call('Edit', { file_path: 'D:/a.cs', new_string: 'private' }), call('Bash', { command: 'ls' }), call('Grep', { pattern: 'x' }), call('mcp__teahouse__tea', { command: 'no' })] })
  await tea.clock.settle()
  expect(tea.asked('step').map(({ touched }) => touched)).toEqual([['D:/a.cs', 'ls']])
})

test('a commit behind a very long text is still told, because it ends the quiet', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await tea.clock.settle()
  const command = `cat > a.md <<'E'\n${'word '.repeat(2_000)}\nE\ngit add a.md && git -C "D:/my work" commit -q -m "A long one"`
  await $.classic.PostToolBatch({ tool_calls: [{ tool_name: 'Bash', tool_input: { command }, tool_use_id: 'x' }] })
  await tea.clock.settle()
  const touched = tea.asked('step')[0]?.touched as string[]
  expect(touched[0]?.length).toBe(4_000)
  expect(touched[1]).toBe('git -C "D:/my work" commit')
})

test('tea hears when the main loop is in a turn and when it is free', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  await $.turn.complete({ ...DONE, turnId: 't1' })
  await $.turn.start({ text: 'more', turnId: 't2' })
  tea.die(1)
  await tea.clock.advance(1_100)
  const told = tea.heard.map(request => request.on ?? request.do)
  expect(told).toEqual(['open', true, false, true, 'open', true])
})

test('after /clear the board is opened for the new session', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  await $.turn.complete({ ...DONE, turnId: 't1' })
  tea.say({ event: 'deliver', delivery: 1, text: 'for the one before', wake: false })
  await tea.clock.settle()
  await $.session.end({ reason: 'clear', sessionId: 'session-1', resume: {} } as never)
  tea.become('session-2')
  await $.turn.start({ text: 'hi', turnId: 't2' })
  expect(tea.asked('open').map(request => request.session)).toEqual(['session-1', 'session-2'])
  expect(tea.starts()).toBe(2)
  expect(tea.rows()).toEqual([])
})

test('without the program, or on a build that cannot hold it, the session is like any other', async ($, on) => {
  const tea = teahouse(on, { hasProgram: false })
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  await $.turn.complete({ ...DONE, turnId: 't1' })
  expect(tea.registered).toEqual([])
  expect(tea.starts()).toBe(0)
  expect(tea.rows()).toEqual([])
  expect(tea.log).toEqual(['The teahouse stays closed: this copy of the plugin has no tea.exe. The README says how to get one that has it.'])
  expect(tea.logged).toEqual(['transcript'])
})

test('a build that cannot hold a process open', async ($, on) => {
  const tea = teahouse(on, { canHold: false })
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  expect(tea.registered).toEqual([])
  expect(tea.log.length).toBe(1)
})

test('a tea that never answers holds a turn for a moment only', async ($, on) => {
  const tea = teahouse(on, { opens: () => undefined })
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' })
  await $.session.start(START)
  let isStarted = false
  const turn = $.turn.start({ text: 'hi', turnId: 't1' }).then(() => (isStarted = true))
  await tea.clock.advance(1_400)
  expect(isStarted).toBe(false)
  await tea.clock.advance(200)
  expect(isStarted).toBe(true)
  await turn
  // Once is enough: nobody waits for it again, on any loop.
  await $.turn.start({ text: 'count', turnId: 't2', agentId: 'a1' })
  await $.turn.start({ text: 'more', turnId: 't3' })
  expect(tea.rows()).toEqual([])
})

test('a tea that dies is started again, with patience', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku', status: 'running' })
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  expect(tea.starts()).toBe(1)
  tea.die(1)
  await tea.clock.advance(900)
  expect(tea.starts()).toBe(1)
  await tea.clock.advance(200)
  expect(tea.starts()).toBe(2)
  // The new one is told who is at work.
  expect(tea.asked('arrive').length).toBe(2)
  // The wait grows while it keeps dying.
  tea.die(1)
  await tea.clock.advance(3_900)
  expect(tea.starts()).toBe(2)
  await tea.clock.advance(200)
  expect(tea.starts()).toBe(3)
})

test('a tea that opened and then hangs holds one agent for a moment, and not the next', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' }, { id: 'a2', description: 'count', model: 'haiku' })
  tea.answer('arrive', () => undefined)
  await $.session.start(START)
  await $.turn.start({ text: 'hi', turnId: 't1' })
  const first = $.turn.start({ text: 'count', turnId: 't2', agentId: 'a1' })
  await tea.clock.advance(2_600)
  await first
  await $.turn.start({ text: 'count', turnId: 't3', agentId: 'a2' })
  expect(tea.rows()).toEqual([])
})

test('the name of the person comes from the last time, and not from a slow program', async ($, on) => {
  const tea = teahouse(on, { store: { person: 'Grace' } })
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.asked('open')[0]?.person).toBe('Grace')
})

test('the name in the settings goes first', { options: { person: ' Edith ' } }, async ($, on) => {
  const tea = teahouse(on, { store: { person: 'Grace' } })
  await $.session.start(START)
  await tea.clock.settle()
  expect(tea.asked('open')[0]?.person).toBe('Edith')
})

test('a tea that dies at once is left alone in the end', async ($, on) => {
  const tea = teahouse(on, { opens: () => ({ ok: false, error: 'the database is locked' }) })
  await $.session.start(START)
  await tea.clock.advance(3_600_000)
  expect(tea.starts()).toBe(6)
  expect(tea.rows()).toEqual([])
})

// A workflow's agents, as a real session showed them on 28 December 2026: `agent.spawn` answers the id, `turn.start` and `turn.complete` carry it,
// every batch of tools carries the type, no list has them, their conversation can't be read, and nothing wakes one whose run is over.

const call = (tool_name: string) => ({ tool_name, tool_input: {}, tool_use_id: 'x' })

test("a workflow's agent, which no list has, arrives under its label and has left when it is done", async ($, on) => {
  const tea = teahouse(on)
  tea.answer('arrive', () => ({ ok: true, arrival: 'Welcome.' }))
  on('session.messages', () => ({ value: { deny: 'no conversation of agent implement:kinds in this session' } }) as never)
  await $.session.start(START)
  // As in a real session: the turn begins before the spawn is answered here.
  const turn = $.turn.start({ text: '[Workflow harness] Make the kinds.', turnId: 't1', agentId: 'implement:kinds' })
  await tea.clock.settle()
  await $.agent.spawn({ prompt: 'Make the kinds.', description: 'implement:kinds', workflow: { runId: 'wf_1', agentIndex: 1 } } as never)
  await turn
  expect(tea.rows()).toEqual(['implement:kinds: Welcome.'])
  await $.classic.PostToolBatch({ tool_calls: [call('Read')], agent_id: 'implement:kinds', agent_type: 'workflow-subagent' })
  // What is written to it while it works reaches it, as it reaches any other.
  tea.say({ event: 'deliver', delivery: 7, agent: 'implement:kinds', text: 'Mind the seam.', wake: false })
  await tea.clock.settle()
  expect(tea.rows()).toEqual(['implement:kinds: Welcome.', 'implement:kinds: Mind the seam.'])
  await $.classic.PostToolBatch({ tool_calls: [call('Edit')], agent_id: 'implement:kinds', agent_type: 'workflow-subagent' })
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'implement:kinds' })
  await tea.clock.settle()
  const told = tea.heard.filter(request => request.agent === 'implement:kinds' || request.do === 'carried')
  expect(told.map(request => [request.do, request.task ?? request.delivery ?? request.left])).toEqual([['arrive', 'implement:kinds'], ['step', undefined], ['carried', 7], ['step', undefined], ['asleep', true]])
  expect(tea.asked('arrive')[0]?.model).toBe('fable')
})

test('an agent that is nobody here takes steps that nobody hears of', async ($, on) => {
  const tea = teahouse(on)
  await $.session.start(START)
  await tea.clock.settle()
  const turn = $.turn.start({ text: 'remember', turnId: 't1', agentId: 'memory' })
  await tea.clock.advance(200)
  await turn
  await $.classic.PostToolBatch({ tool_calls: [call('Read')], agent_id: 'memory', agent_type: 'fork' })
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'memory' })
  await tea.clock.settle()
  expect(tea.heard.map(request => request.do)).toEqual(['open'])
})

test("a workflow's agent that nobody announced is known by its type at its first step", async ($, on) => {
  const tea = teahouse(on)
  tea.answer('arrive', () => ({ ok: true, arrival: 'Welcome.' }))
  await $.session.start(START)
  await tea.clock.settle()
  // The mod was loaded in the middle of its run, or the engine started it a second time under another id.
  await $.classic.PostToolBatch({ tool_calls: [call('Read')], agent_id: 'w2', agent_type: 'workflow-subagent' })
  await tea.clock.settle()
  await $.classic.PostToolBatch({ tool_calls: [call('Read')], agent_id: 'w2', agent_type: 'workflow-subagent' })
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'w2' })
  await tea.clock.settle()
  expect(tea.rows()).toEqual(['w2: Welcome.'])
  expect(tea.heard.filter(request => request.agent === 'w2').map(request => [request.do, request.task ?? request.left])).toEqual([['arrive', 'a workflow agent'], ['step', undefined], ['asleep', true]])
})

test('a delivery for somebody who is no guest here goes back, and one that the engine cannot wake has left', async ($, on) => {
  const tea = teahouse(on, { lost: ['w1'] })
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku' })
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  await $.turn.complete({ ...DONE, turnId: 't1', agentId: 'a1' })
  await tea.clock.settle()
  // `tea` takes a stranger for awake: a guest of an earlier load of the mod, or one whose end nobody heard.
  tea.say({ event: 'deliver', delivery: 1, agent: 'ghost', text: 'Are you there?', wake: false })
  // One that sleeps has been said to sleep, and nothing is said twice.
  tea.say({ event: 'deliver', delivery: 2, agent: 'a1', text: 'too late', wake: false })
  // The person calls one whose run is over.
  tea.say({ event: 'deliver', delivery: 3, agent: 'w1', text: 'Ada, through the board: wake up', wake: true })
  await tea.clock.settle()
  expect(tea.rows()).toEqual([])
  expect(tea.asked('carried')).toEqual([])
  expect(tea.asked('asleep').map(({ agent, left }) => [agent, left])).toEqual([['a1', undefined], ['ghost', undefined], ['w1', true]])
})

test('after a /clear the agents of the conversation that is gone are nobody, and a new tea is not told of one that has ended', async ($, on) => {
  const tea = teahouse(on)
  tea.agents.push({ id: 'a1', description: 'count', model: 'haiku', status: 'running' })
  await $.session.start(START)
  await $.turn.start({ text: 'count', turnId: 't1', agentId: 'a1' })
  await tea.clock.settle()
  // It ended, and nobody heard.
  tea.agents[0]!.status = 'completed'
  tea.die(1)
  await tea.clock.advance(1_100)
  expect(tea.starts()).toBe(2)
  expect(tea.asked('arrive').length).toBe(1)
  tea.become('session-2')
  await $.turn.start({ text: 'hi', turnId: 't2' })
  await $.classic.PostToolBatch({ tool_calls: [call('Read')], agent_id: 'a1' })
  await tea.clock.settle()
  expect(tea.asked('step')).toEqual([])
})
