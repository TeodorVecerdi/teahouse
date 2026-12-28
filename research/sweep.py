"""What a session does to old transcripts when it starts, tried where nothing can be lost: python research/sweep.py

Each case gets a new folder for Claude Code to live in (CLAUDE_CONFIG_DIR), with made-up transcripts in it that are 100, 40 and 10 days old, and
one session with a key that is none, so nothing is sent to a model. Then it is watched which files are still there. A session is only ever
started in such a folder: the script stops before it would start one anywhere else.

On Claude Code 2.1.358, 28 December 2026: a session that leaves the person's settings out (`--setting-sources project`) clears nothing away, and
doesn't even try. With days in `--settings` it does, by those days, six or seven seconds after it starts, whether it reaches a model or not,
and by the dates of the files. One that ends before that clears nothing. trials/retention.py rests on this; run it again when Claude Code changes.
"""
import datetime, json, os, pathlib, shutil, subprocess, sys, tempfile, time, uuid

REAL = (pathlib.Path.home() / ".claude").resolve()
KEY = "sk-ant-" "api03-not-a-key-0000000000000000000000000000000000000000"
DAYS = (100, 40, 10)


def made_up(config, days, now):
    """One transcript as a session leaves it, old by its file and by what stands in it."""
    session, first = str(uuid.uuid4()), str(uuid.uuid4())
    at = datetime.datetime.fromtimestamp(now - days * 86400, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.000Z")
    rows = [{"type": "permission-mode", "mode": "default", "sessionId": session},
            {"parentUuid": None, "isSidechain": False, "type": "user", "message": {"role": "user", "content": "hello"}, "uuid": first, "timestamp": at, "sessionId": session, "cwd": "C:\\made-up", "version": "2.1.358"}]
    path = config / "projects" / f"C--made-up-{days}" / f"{session}.jsonl"
    path.parent.mkdir(parents=True)
    path.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")
    for one in (path, path.parent):
        os.utime(one, (now - days * 86400,) * 2)
    return path


def case(root, name, arguments, prompt=None, hold=0, wait=25):
    """Starts one session in a folder of its own and says which of the made-up transcripts it left."""
    config, work = root / name / "config", root / name / "work"
    config.mkdir(parents=True)
    work.mkdir()
    now = time.time()
    files = {days: made_up(config, days, now) for days in DAYS}
    if arguments.get("own"):
        (config / "settings.json").write_text(json.dumps(arguments["own"]))
    (config / ".claude.json").write_text(json.dumps({"hasCompletedOnboarding": True, "customApiKeyResponses": {"approved": [KEY[-20:]], "rejected": []}, "projects": {work.as_posix(): {"hasTrustDialogAccepted": True}}}))
    passed = dict(arguments.get("settings") or {})
    if hold:
        # A session with no login ends at once. A hook at its start keeps it open, as work would.
        passed["hooks"] = {"SessionStart": [{"hooks": [{"type": "command", "command": f'"{pathlib.Path(sys.executable).as_posix()}" -c "import time; time.sleep({hold})"'}]}]}
    command = [shutil.which("claude"), "-p", *([prompt, "--output-format", "json"] if prompt else ["--input-format", "stream-json", "--output-format", "stream-json", "--verbose"]), "--strict-mcp-config",
               *(["--setting-sources", arguments["sources"]] if arguments.get("sources") else []), *(["--settings", json.dumps(passed)] if passed else [])]
    env = {key: value for key, value in os.environ.items() if not key.upper().startswith(("CLAUDE", "ANTHROPIC"))}
    env |= {"CLAUDE_CONFIG_DIR": str(config), "ANTHROPIC_API_KEY": KEY, "USERPROFILE": str(root / name), "HOME": str(root / name), "DISABLE_AUTOUPDATER": "1", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC": "1"}
    where = pathlib.Path(env["CLAUDE_CONFIG_DIR"]).resolve()
    if where == REAL or REAL in where.parents or where in REAL.parents or root.resolve() not in where.parents:
        sys.exit(f"Not started: {where} is no folder of this test's own.")
    started = time.time()
    session = subprocess.Popen(command, cwd=work, env=env, stdin=subprocess.DEVNULL if prompt else subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    gone, ended = {}, None
    while time.time() - started < wait:
        time.sleep(0.5)
        if ended is None and session.poll() is not None:
            ended = time.time() - started
        for days, path in files.items():
            if days not in gone and not path.exists():
                gone[days] = time.time() - started
    if session.poll() is None:
        session.kill()
    left = ", ".join(f"{days} days {'gone after %.0f s' % gone[days] if days in gone else 'kept'}" for days in DAYS)
    return f"{'swept' if (config / '.last-cleanup').exists() else 'no sweep'}: {left}; the session {'ended after %.0f s' % ended if ended is not None else 'stayed open'}"


if __name__ == "__main__":
    root = pathlib.Path(tempfile.mkdtemp(prefix="teahouse-sweep-"))
    out, short, long = {"sources": "project"}, {"settings": {"cleanupPeriodDays": 20}}, {"settings": {"cleanupPeriodDays": 3650}}
    try:
        for name, said, arguments, more in (
            ("own", "the folder's own settings say 20 days, and they are read", {"own": {"cleanupPeriodDays": 20}}, {}),
            ("out", "settings left out, as the trials start a session", out, {}),
            ("kept", "settings left out, though the folder's own say 3650 days", out | {"own": {"cleanupPeriodDays": 3650}}, {}),
            ("long", "left out, with 3650 days in --settings", out | long, {}),
            ("short", "left out, with 20 days in --settings", out | short, {}),
            ("prompt", "with a prompt and 20 days in --settings, held open for 15 s", out | short, {"prompt": "Say only: ok", "hold": 15}),
            ("held", "with a prompt, held open, and no days", out, {"prompt": "Say only: ok", "hold": 15}),
            ("brief", "with a prompt and 20 days in --settings, ending at once", out | short, {"prompt": "Say only: ok"}),
        ):
            print(f"{said}:\n  {case(root, name, arguments, **more)}", flush=True)
    finally:
        shutil.rmtree(root, ignore_errors=True)
