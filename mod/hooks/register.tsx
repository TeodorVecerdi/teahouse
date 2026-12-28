import type { Register } from 'claude-code'

import { announce, beforeMain, begin, beginAgent, beginMain, endAgent, endMain, mainWorks, MAX_TOUCHED, personSpoke, step, works } from './carry'
import { isPerson, registerCommand, serveCommand } from './command'
import { drawTeahouse, prompted } from './pane'
import { hold, stop, tell } from './serve'
import { registerTool, serveTool, TOOL } from './tool'

/** The file or the command of a tool call. A fact on the board may be about it, and a commit ends the quiet of whoever asked for it. */
function touchedBy(input: unknown): string[] {
  const { file_path, notebook_path, command } = (input ?? {}) as { [name: string]: unknown }
  const one = file_path ?? notebook_path ?? command
  if (typeof one !== 'string') return []
  if (one.length <= MAX_TOUCHED) return [one]
  // The commit often stands behind a long text that a command writes first.
  const commit = /\bgit\b[^\n;&|]{0,200}\bcommit\b/.exec(one.slice(MAX_TOUCHED - 200))
  return [one.slice(0, MAX_TOUCHED), ...(commit === null ? [] : [commit[0]])]
}

export const register: Register = (on, options) => {
  /** Without `tea` there is no tool, no command and no row: a session like any other. */
  let isHere = false

  drawTeahouse(on)
  serveCommand(on)
  serveTool(on)

  on('session.start', async ($, e, next) => {
    isHere = await hold($)
    if (!isHere) return next(e)
    await Promise.all([registerTool($), registerCommand($)])
    await begin($, { isInteractive: e.isInteractive, person: String(options.person ?? '') })
    return next(e)
  })

  on('prompt.submit', async ($, e, next) => {
    // One that is typed into a running turn starts none, and a command may not start one either.
    if (isHere && e.turnId === undefined && e.command === undefined) await beforeMain($)
    const entered = await next(e)
    if (isPerson(e.origin)) {
      const isInTurn = entered.drop === undefined && (e.turnId !== undefined || e.command === undefined)
      if (isHere && isInTurn) personSpoke($)
      await prompted($)
    }
    return entered
  })

  on('agent.spawn', async ($, e, next) => {
    const started = await next(e)
    if (isHere && e.workflow !== undefined && started.deny === undefined && started.agentId !== undefined) announce(started.agentId, e.description, started.model)
    return started
  })

  on('turn.start', async ($, e, next) => {
    if (isHere) await (e.agentId === undefined ? beginMain($) : beginAgent($, e.agentId, e.text))
    return next(e)
  })

  on('turn.complete', async ($, e, next) => {
    if (e.agentId === undefined) await endMain($)
    else await endAgent($, e.agentId)
    return next(e)
  })

  on('classic.PostToolBatch', ($, e, next) => {
    // Talk is not work: two who only thank each other must not count as busy.
    if (isHere && e.agent_id === undefined) mainWorks($)
    if (isHere) step($, e.agent_id)
    const work = e.tool_calls.filter(call => call.tool_name !== TOOL)
    const touched = work.flatMap(call => touchedBy(call.tool_input)).slice(0, 16)
    // Only of a guest: the engine's own errands take steps too, and would stand on the board as somebody at work whose end nobody hears.
    if (isHere && work.length > 0 && (e.agent_id === undefined || works($, e.agent_id, e.agent_type))) tell($, { do: 'step', ...(e.agent_id === undefined ? {} : { agent: e.agent_id }), ...(touched.length === 0 ? {} : { touched }) })
    return next(e)
  })

  on('session.end', async ($, e, next) => {
    await endMain($)
    // After a /clear or a /resume the process goes on, and the next turn opens the board for the new session.
    if (isHere && e.reason !== 'clear' && e.reason !== 'resume') await stop($)
    return next(e)
  })
}
