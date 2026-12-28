"""How long did a message on the evening's board wait until the agent it was addressed to had read it?

Reads the subagents' transcripts and the board. Prints only names and times.
"""
import datetime as dt, glob, json, re, statistics, sys
folder, board = sys.argv[1], sys.argv[2]
sys.stdout.reconfigure(encoding="utf-8")
def when(iso): return dt.datetime.fromisoformat(iso.replace("Z", "+00:00")).astimezone().replace(tzinfo=None)
posts = []
for line in open(board, encoding="utf-8"):
    m = re.match(r"\[(\d\d:\d\d:\d\d)\] ([^:]+): (.*)", line)
    if m: posts.append([dt.datetime.fromisoformat("2026-12-27 " + m[1]), m[2], m[3]])
    elif posts: posts[-1][2] += "\n" + line.strip()
agents = {}
for path in glob.glob(folder + "/*.jsonl"):
    name, looks, steps, times = None, [], [], []
    calls = {}
    for line in open(path, encoding="utf-8"):
        try: row = json.loads(line)
        except ValueError: continue
        content = (row.get("message") or {}).get("content")
        if not isinstance(content, list) or "timestamp" not in row: continue
        t = when(row["timestamp"]); times.append(t)
        for block in content:
            if block.get("type") == "tool_use":
                steps.append(t)
                text = json.dumps(block.get("input", {}), ensure_ascii=False)
                if "board.py" in text:
                    m = re.search(r"board\.py\\?\"? post \\?\"?(\w[\w-]*)", text)
                    if m: name = name or m[1]
                    if re.search(r"board\.py\\?\"? read|board\.py[^&|;]*read", text): looks.append(t)
    if name: agents[name] = dict(looks=looks, steps=steps, start=min(times), end=max(times), file=path)
print(f"{len(posts)} posts, {len(agents)} agents that spoke\n")
names = list(agents)
waits, never, missed_steps, unread = [], 0, [], []
print(f"{'agent':10} {'calls':>5} {'looks':>5}  addressed  seen  median wait")
for n, a in sorted(agents.items()):
    mine = [p for p in posts if p[1] != n and re.search(rf"\b{n}\b", p[2]) and p[0] >= a["start"]]
    w = []
    for t, who, text in mine:
        seen = next((x for x in a["looks"] if x >= t), None)
        if seen is None:
            never += 1
            # Is there a tool call after it? Then the agent was at work and did not look. Otherwise it had finished.
            later = sum(x > t for x in a['steps'])
            unread.append((n, who, t, later, text[:0]))
            continue
        w.append((seen - t).total_seconds()); missed_steps.append(sum(t <= s < seen for s in a["steps"]))
    waits += w
    print(f"{n:10} {len(a['steps']):5} {len(a['looks']):5}  {len(mine):9}  {len(w):4}  {statistics.median(w) if w else float('nan'):8.0f} s")
waits.sort()
print(f"\nseen {len(waits)}, never seen {never}. wait: median {statistics.median(waits):.0f} s, 90th percentile {waits[int(len(waits)*.9)]:.0f} s, longest {waits[-1]:.0f} s")
print(f"tool calls made before it was seen: median {statistics.median(missed_steps):.0f}, most {max(missed_steps)}")
working = [u for u in unread if u[3] > 0]
print(f"of the {never} never seen: {len(working)} came while the agent was at work (it made {statistics.median([u[3] for u in working]) if working else 0:.0f} more tool calls at the median and did not look), {never-len(working)} after its last call")
