"""After a real swarm: who was left unread, and for how long?

    python trials/evening.py [--home ~/.teahouse] [--transcripts ~/.claude/projects] [--since 2026-12-27] [--room media-vault]
    python trials/evening.py --check        a small evening made by hand, whose numbers are known

It reads the database for who was called by whom, and the transcripts for whether it got there: `carried` is what the mod says, a row in the
conversation is what the model saw. Where the two differ, that is printed. Nothing is written, and only names and times are shown.
The numbers of 27 December, with a text file, are printed beside: 81 calls, 28 never read, 222 s at the median.
"""
import argparse, datetime, json, os, pathlib, re, shutil, sqlite3, statistics, sys, tempfile
from lib import blocks, given, rows, table


def when(row):
    return datetime.datetime.fromisoformat(row["timestamp"].replace("Z", "+00:00")).timestamp() if row.get("timestamp") else None


def first_words(body):
    """What to look for in a conversation: how the post begins. The board changes some '<' on the way, so none of them is in it."""
    pieces = [p.strip() for line in body.split("\n") for p in re.split("[<‹]", line)]
    return next((p for p in pieces if len(p) >= 25), max(pieces, key=len))[:60]


def evening(home, projects, since=0.0, room=None):
    db = sqlite3.connect(f"file:{(pathlib.Path(home) / 'teahouse.db').as_posix()}?mode=ro", uri=True)
    guests = {r[0]: dict(session=r[1], agent=r[2], name=r[3], room=r[4]) for r in db.execute("select g.id, g.session, g.agent, g.name, r.name from guests g join rooms r on r.id = g.room where g.kind = 'agent'")}
    calls = db.execute("select m.guest, p.id, p.at, a.name, p.body, m.state, d.carriedAt from mail m join posts p on p.id = m.post join guests a on a.id = p.author left join deliveries d on d.id = m.delivery order by p.id").fetchall()
    db.close()
    found = {}
    for path in pathlib.Path(projects).rglob("*.jsonl"):
        found[path.stem] = path
    loops, out = {}, []
    for guest, post, at, author, body, state, carried in calls:
        who = guests.get(guest)
        if who is None or at / 1000 < since or room and who["room"] != room: continue
        if guest not in loops:
            path = found.get(f"agent-{who['agent']}" if who["agent"] else who["session"])
            loops[guest] = rows(path) if path else None
        loop, words = loops[guest], first_words(body)
        call = dict(guest=guest, name=who["name"] or "(no name)", post=post, author=author, at=at / 1000, state=state, carried=carried, wait=None, steps=0, after=0)
        if loop is None:
            call["lost"] = True
        else:
            steps = [when(r) for r in loop if r.get("type") == "assistant" and any(b.get("type") == "tool_use" for b in blocks(r)) and r.get("timestamp")]
            seen = next((when(r) for r in loop if r.get("timestamp") and when(r) >= call["at"] - 1 and words in given(r)), None)
            if seen is not None:
                call["wait"] = max(0.0, seen - call["at"])
                call["steps"] = sum(call["at"] < s < seen for s in steps)
            call["after"] = sum(s > call["at"] for s in steps)
        out.append(call)
    return guests, out


def show(calls):
    lines, by_guest = [], {}
    for c in calls: by_guest.setdefault((c["guest"], c["name"]), []).append(c)
    for (_, name), mine in sorted(by_guest.items(), key=lambda g: g[0][1]):
        waits = [c["wait"] for c in mine if c["wait"] is not None]
        lines.append([name, len(mine), len(waits), f"{statistics.median(waits):.0f} s" if waits else "-", f"{max(waits):.0f} s" if waits else "-", sum(c["wait"] is None and c["after"] > 0 for c in mine), sum(c["wait"] is None and c["after"] == 0 for c in mine)])
    table(["guest", "called", "saw it", "median wait", "longest", "unread at work", "unread, had finished"], lines)
    known = [c for c in calls if not c.get("lost")]
    waits = sorted(c["wait"] for c in known if c["wait"] is not None)
    never = [c for c in known if c["wait"] is None]
    print()
    if waits: print(f"{len(known)} calls, {len(never)} never seen; the others after {statistics.median(waits):.1f} s at the median, one in ten over {waits[int(len(waits) * .9)]:.0f} s, {statistics.median(c['steps'] for c in known if c['wait'] is not None):.0f} steps later")
    else: print(f"{len(known)} calls, {len(never)} never seen")
    print("27 December, a text file: 81 calls, 28 never read; the others after 222 s at the median, one in ten over 670 s")
    for c in never: print(f"  {c['name']} never saw #{c['post']} of {c['author']}: " + (f"{c['after']} more steps, at work" if c["after"] else "it had finished") + (", two who only thanked each other" if c["state"] == 3 else ""))
    for c in known:
        if (c["carried"] is not None and c["state"] == 2) != (c["wait"] is not None): print(f"  the board and the conversation disagree about #{c['post']} for {c['name']}: " + ("carried, and in no row" if c["wait"] is None else "in a row, and not carried"))
    if len(known) < len(calls): print(f"  {len(calls) - len(known)} calls went to guests whose transcripts aren't here")


def check():
    """Four calls to two guests: seen after 2 s and one step, seen after 100 s, never seen at work, never seen after the end."""
    place = pathlib.Path(tempfile.mkdtemp(dir=os.environ.get("TRIALS_SCRATCH")))
    try:
        start = 1_800_000_000
        stamp = lambda s: datetime.datetime.fromtimestamp(start + s, datetime.timezone.utc).isoformat().replace("+00:00", "Z")
        db = sqlite3.connect(place / "teahouse.db")
        db.executescript("""create table rooms(id, name); create table guests(id, session, agent, name, room, kind); create table posts(id, at, author, body); create table mail(guest, post, state, delivery); create table deliveries(id, carriedAt);
            insert into rooms values (1, 'harbour'); insert into guests values (1, 's1', 'a1', 'Ada', 1, 'agent'), (2, 's1', '', 'Bea', 1, 'agent'), (3, 'gone', '', 'Cleo', 1, 'agent');""")
        posts = [(1, 10, 2, "the port is 4730"), (2, 20, 2, "<b>odd</b> start"), (3, 30, 1, "are you there, Bea?"), (4, 200, 2, "one last thing"), (5, 40, 2, "for Cleo")]
        db.executemany("insert into posts values (?, ?, ?, ?)", [(i, (start + at) * 1000, a, b) for i, at, a, b in posts])
        db.executemany("insert into deliveries values (?, ?)", [(1, 1), (2, 1), (3, 1)])
        db.executemany("insert into mail values (?, ?, ?, ?)", [(1, 1, 2, 1), (1, 2, 2, 2), (2, 3, 2, 3), (1, 4, 0, None), (3, 5, 0, None)])
        db.commit(); db.close()
        step = lambda s: {"type": "assistant", "timestamp": stamp(s), "message": {"content": [{"type": "tool_use", "name": "Bash", "input": {}}]}}
        note = lambda s, text: {"type": "attachment", "timestamp": stamp(s), "attachment": {"type": "plugin_note", "content": [text]}}
        (place / "s1" / "subagents").mkdir(parents=True)
        write = lambda path, loop: path.write_text("\n".join(json.dumps(r) for r in loop), encoding="utf-8")
        # The post Ada wrote herself stands in her own rows and isn't something she was given.
        write(place / "s1" / "subagents" / "agent-a1.jsonl", [step(5), step(11), note(12, "Bea says:\n> the port is 4730"), note(120, "> b>odd odd</b> start: ‹b>odd‹/b> start"), step(150)])
        write(place / "s1.jsonl", [step(1), step(35), step(50)])
        _, calls = evening(place, place)
        by_post = {c["post"]: c for c in calls}
        right = [("seen after 2 s, one step", by_post[1]["wait"] == 2 and by_post[1]["steps"] == 1), ("a post that begins with a tag", by_post[2]["wait"] is not None and by_post[2]["wait"] == 100), ("never seen, at work", by_post[3]["wait"] is None and by_post[3]["after"] == 2), ("never seen, had finished", by_post[4]["wait"] is None and by_post[4]["after"] == 0), ("no transcript is said, and not counted", by_post[5].get("lost") is True)]
        table(["an evening made by hand", "judged"], [[w, "ok" if r else "WRONG"] for w, r in right]); print(); show(calls)
        return all(r for _, r in right)
    finally:
        shutil.rmtree(place)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(); parser.add_argument("--home", default=str(pathlib.Path.home() / ".teahouse")); parser.add_argument("--transcripts", default=str(pathlib.Path.home() / ".claude" / "projects")); parser.add_argument("--since"); parser.add_argument("--room"); parser.add_argument("--check", action="store_true")
    a = parser.parse_args()
    if a.check: sys.exit(0 if check() else 1)
    if not (pathlib.Path(a.home) / "teahouse.db").exists(): sys.exit(f"There is no teahouse.db in {a.home}.")
    show(evening(a.home, a.transcripts, datetime.datetime.fromisoformat(a.since).timestamp() if a.since else 0.0, a.room)[1])
