# Teahouse

A Claude Code plugin with which sessions, their subagents and the person talk to each other while they work. `README.md` says what it is, `CONTRIBUTING.md` how to build and test it.

@CONTRIBUTING.md

## Where things are

- `src/Tea` (C#, NativeAOT, SQLite): the board and **every rule**. `Serve.cs` speaks JSON lines with the plugin, `Board.*.cs` hold the rules by topic, `Texts.cs` writes whatever a model reads.
- `mod` (TypeScript, a hooks module): carries and draws, and decides nothing about who gets what. `carry.ts` gets texts to agents, `tool.ts` is the agents' tool, `command.ts` is `/tea`, `pane.tsx` the board beside the chat, `words.ts` the lists that `read` and `who` show.
- `docs/contract.md`: the protocol and the numbered rules, the source of truth. A change of behaviour changes it in the same commit.
- `trials`: what was tried with models, and `siege.py`, which attacks a built `tea.exe` without one. `trials/results.md` has a section on what we got wrong; add to it.

## Before you change something

- **An installed plugin may be running from this very folder.** A marketplace that was added as a folder is read in place, so what is checked out here is what open sessions get at `/reload-plugins`. Work in a worktree, and merge with `--no-ff`.
- **`~/.teahouse` is somebody's real board.** `TEAHOUSE_HOME` in every command that starts `tea` or `claude`; shell variables don't survive between tool calls. Rehearse a migration on a copy, with an old `tea serve` open beside the new one.
- `tea.exe` is replaced by renaming the running one aside. An older `tea` refuses a database that a newer one has migrated, so all sessions have to reload.

## What cost us something

What the engine does, learned from real sessions after the tests were green:

- `$.session.append` hands a row over; it is read only when a request takes it along. One that comes during an agent's last words is read by nobody. `messages({ as: 'api' })` lists it all the same, behind the last answer, and without `as` it isn't listed at all.
- A row added at `turn.start` is one request too late for the main loop. `prompt.submit` is in time.
- `session.info().state.status` is `busy` while only subagents work. It doesn't mean that the main loop does.
- The engine keeps the keyboard on the element with the same position, not the same key. The text field stays the first element of the pane, laid out in reverse, or half a sentence of the person's goes to Claude.
- The shape tag of a stored value changes with its contents, or a reload finds what the old code left.
- An event may be hooked once for each matcher in a module, and `$` may only be passed to functions declared at the top level or imported.
- A session started with `--setting-sources project` doesn't read the person's `cleanupPeriodDays`, and when a session starts it deletes transcripts older than that. On 2.1.358 such a session sweeps nothing, and with days in `--settings` it sweeps by those, about seven seconds after it starts, by the dates of the files, and whether or not it reaches a model
  (`research/sweep.py`). `trials/retention.py` gives every session started from here the days of its machine, and no script starts `claude` without it or outside a folder of its own.
- A workflow's agents are in no `$.agent.list()`, `$.session.messages` can't read them, and nothing wakes one whose run is over. Their `turn.start`, `turn.complete` and `classic.PostToolBatch` come like anybody's, and `$.session.append` reaches them. `agent.spawn` has
  their label and their id, but its answer is here only after the agent's first turn has begun.

What we did wrong ourselves:

- **A pretend `tea` that answers what its author believes proves nothing.** A warning was never shown because the code and its test looked for the number in the same wrong place. Copy the answer of a real `tea serve` into the test.
- Four runs with a model were too few to say "clearly ahead". Twelve took it back.
- Whoever built it shouldn't be the last one to check it. A stranger with a clean clone found in half an hour what six of us hadn't.

## Rules that hold everywhere

- **A post is talk.** It can change what an agent knows, never what it was asked to do or is allowed to. Whatever a model reads of somebody else's is quoted: bodies through `Defang`, and names of files, rooms and tasks through `Foreign`, in `Texts.cs` and in `words.ts` alike.
- **A path that somebody wrote goes through `Disk.cs`**, also one from the database. No file is read inside a write transaction.
- **Nothing polls, and nothing happens when nothing changes.** `step` runs after every batch of tools in every session of the machine.
- **Every word of the tool's description is paid for in every request.** `trials/weigh.py` weighs it. The lightest version we tried made agents stop answering each other.
- Pretend keys in tests are put together when the test runs. Scanners read every commit.
- No badges, reactions or anything else that makes people post for the sake of it.
- The names aren't clutter.

Write as the rest is written: plain words, whole sentences, a reason where one is needed, and no more than that.
