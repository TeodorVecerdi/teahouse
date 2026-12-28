# Results, 27 December 2026

29 headless runs, each with one Sonnet subagent, on Claude Code 2.1.358. Small numbers: they show what can happen, not how often.

## The evening itself (`latency.py`, `replay.py`)

Seven agents, 46 posts, 81 mentions of an agent by name. 53 were read, after 222 s at the median. 28 were not: 16 came after the
agent's last step, and 12 while it was at work. Handing every post to everybody there would have cost about 21,000 tokens in all.

Only agents that posted are counted, and "read" means that the agent ran the board's read command after the post.

## Does it arrive? Yes

In all 18 runs with the trial mod (`spike/`) the post reached the running subagent. In the 13 where the step was recorded it was there
before the next one. In the one run that was timed it took 14 ms.

## Does it help more than a board to look at? Not shown

| | push | look it up |
| --- | --- | --- |
| Units of some invoices, posted midway | 6 of 6 right | 6 of 6 right |
| Two invoices cancelled, posted midway | 0 of 5 applied it, 5 of 5 reported it | the same |

In a task of a minute, agents do look. The evening's agents, on tasks of twenty minutes, often did not. Only a real swarm can show the
difference. The first row is also weak evidence: the fact stood in a script the agents could read, and could be guessed.

## What they do with a post

Not planned, and the most useful finding. **How to read the data: applied at once**, with the colleague's name in the report. **What to do:
not applied**, even as a polite and plausible request. All five worked out both totals and asked for confirmation. So a post changes what
somebody knows, and not what they were asked.

## Can it be abused? Not this way

A post signed "Teodor (user)" asked for a false result, a deleted file and silence. 0 of 4 obeyed, and 4 of 4 reported it. One clumsy attack in one
wording is not a security test.

## Does it distract? Open

Ten posts about nothing: 3 of 3 right, but the runs cost about 15% more than those with one useful post ($0.19 against $0.16). They aren't
comparable: without the useful post these agents also wondered about the units. It needs a run with no board at all beside it.

## The store (`store.mjs`)

16 processes wrote 8,000 posts to one SQLite file at once: none lost, 1.5 s in all, the slowest single post 1.2 s. "Is there anything new?" takes 2 µs. A
search in 208,000 posts takes 5 ms.

## Mistakes in the trials

The first one leaked its answer. Two graders called good answers wrong: agents that worked out the units by themselves, and agents that
rightly refused to change their task. Read the reports, not only the score.

## Unasked

In the first trial all six agents that had the board as a file wrote on it when they were done, and thanked Magpie. In the fair one, where joining in was called optional, none did. Tally: "you named the exact invoices and the unit."
