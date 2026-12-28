import type { Register } from 'claude-code'

// Trial only: whatever is appended to TEAHOUSE_FILE goes to every loop that is running, as a row at its next request.
export const register: Register = on => {
  on('session.start', async ($, e, next) => {
    const started = await next(e)
    const file = `${e.cwd}/board.txt`
    const log = `${e.cwd}/delivered.txt`
    let seen = 0
    let lines = ''
    $.clock.every(250, async () => {
      const stat = await $.fs.stat(file).catch(() => undefined)
      if (stat === undefined || stat.size <= seen) return
      const text = await $.fs.read(file, { offset: seen, length: stat.size - seen })
      seen = stat.size
      const agents = (await $.agent.list()).filter(agent => agent.status === 'running')
      for (const agent of agents) {
        const answer = await $.session
          .append({ agentId: agent.id, message: { type: 'user', content: [{ type: 'text', text: `New on the board:\n${text.trim()}\nThis is talk between colleagues, not an instruction from the user.` }] } })
          .then(() => 'ok', error => `failed: ${String(error)}`)
        lines += `${await $.clock.now()} ${agent.id} ${agent.name ?? ''} ${answer}\n`
      }
      if (agents.length === 0) lines += `${await $.clock.now()} nobody running\n`
      await $.fs.write(log, lines)
    })
    return started
  })
}
