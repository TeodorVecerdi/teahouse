"""What every trial shares: a neutral folder to work in, a session of Claude in it, `tea` as a colleague would use it, and an archive.

An agent works in <TRIALS_SCRATCH, or the folder for temporary files>/<random name>, never here: a path like `trials/runs/halves-none-3` would tell it what is being tried and
where the grader is. When it is done, the folder, the database, the output and every transcript go to `trials/runs/<trial>/<run>`, which
is all a grader reads. So everything can be judged again when a grader was wrong.
"""
import json, os, pathlib, queue, re, shutil, stat, subprocess, sys, tempfile, threading, time, uuid

import retention

sys.stdout.reconfigure(encoding="utf-8")
HERE = pathlib.Path(__file__).parent.resolve()
RUNS = HERE / "runs"
SCRATCH = pathlib.Path(os.environ.get("TRIALS_SCRATCH", tempfile.gettempdir()))
MOD = pathlib.Path(os.environ.get("TRIALS_MOD", HERE.parent / "artifacts" / "tried" / "mod"))
TEA = os.environ.get("TRIALS_TEA", str(MOD / "bin" / "tea.exe"))
BUDGET = float(os.environ.get("TRIALS_BUDGET", "15"))


def tea_command():
    """`TRIALS_TEA` may be a program or a Python file, which is how the pretend one in fake.py takes its place."""
    return [sys.executable, TEA] if TEA.endswith(".py") else [TEA]


def clean_env(home):
    """The surroundings of a session: nothing of the session that started the trial, and a teahouse of its own."""
    env = {k: v for k, v in os.environ.items() if not k.startswith("CLAUDE") and not k.startswith("TRIALS_")}
    env["TEAHOUSE_HOME"] = str(home)
    env["PYTHONIOENCODING"] = "utf-8"
    return env


def remove(folder):
    def writable(call, path, _):
        os.chmod(path, stat.S_IWRITE)
        call(path)
    shutil.rmtree(folder, onexc=writable)


OPEN = []


class Tea:
    """One `tea serve`, as the mod would hold it. Keeps every event with the time it came."""

    def __init__(self, home, cwd, session=None, person=None, model="trial", interactive=False, carry=True, opened=True, extra=None):
        self.events, self.answers, self.errors, self.number, self.carry = [], {}, [], 0, carry
        self.lock, self.changed = threading.Lock(), threading.Condition()
        self.session = session or str(uuid.uuid4())
        OPEN.append((str(home), self))
        self.process = subprocess.Popen([*tea_command(), "serve"], cwd=cwd, env={**clean_env(home), **(extra or {})}, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        threading.Thread(target=self._listen, daemon=True).start()
        threading.Thread(target=self._complain, daemon=True).start()
        if opened:
            self.opened = self.ask("open", session=self.session, cwd=str(cwd), model=model, interactive=interactive, **({"person": person} if person else {}))

    def _listen(self):
        for raw in self.process.stdout:
            try:
                row = json.loads(raw.decode("utf-8"))
            except ValueError as problem:
                self.errors.append(f"not JSON: {raw[:200]!r} ({problem})")
                continue
            with self.changed:
                if not isinstance(row, dict):
                    self.errors.append(f"not an object: {raw[:200]!r}")
                elif row.get("id") is not None:
                    self.answers[row["id"] if isinstance(row["id"], (int, str)) else str(row["id"])] = row
                else:
                    row["_at"] = time.time()
                    self.events.append(row)
                self.changed.notify_all()
            if self.carry and isinstance(row, dict) and row.get("event") == "deliver":
                self.send("carried", delivery=row.get("delivery"))

    def _complain(self):
        for raw in self.process.stderr:
            self.errors.append(raw.decode("utf-8", "replace").rstrip())

    def raw(self, data):
        with self.lock:
            self.process.stdin.write(data)
            self.process.stdin.flush()

    def send(self, do, **fields):
        with self.lock:
            self.number += 1
            number = self.number
            try:
                self.process.stdin.write((json.dumps({"id": number, "do": do, **fields}, ensure_ascii=False) + "\n").encode("utf-8", "surrogatepass"))
                self.process.stdin.flush()
            except OSError:
                pass
        return number

    def ask(self, do, wait=5, **fields):
        number = self.send(do, **fields)
        with self.changed:
            self.changed.wait_for(lambda: number in self.answers or self.process.poll() is not None, wait)
            return self.answers.get(number, {"ok": False, "error": "NO ANSWER", "silent": True})

    def delivered(self, agent=None, wait=0.0, until=None):
        """The texts delivered to one loop. With `until`, waits up to `wait` seconds for one that holds it."""
        def texts():
            return [e.get("text", "") for e in self.events if e.get("event") == "deliver" and e.get("agent") == agent]
        if until is None:
            time.sleep(wait)
            return texts()
        with self.changed:
            self.changed.wait_for(lambda: any(until in t for t in texts()), wait)
        return texts()

    def close(self):
        try:
            self.process.stdin.close()
            self.process.wait(3)
        except (OSError, subprocess.TimeoutExpired):
            self.process.kill()


class Run:
    """One run of one arm: the scratch folder while it goes, the archive afterwards."""

    def __init__(self, trial, arm, index, model, dry=False):
        self.trial, self.arm, self.index, self.model, self.dry = trial, arm, index, model, dry
        self.id = f"{arm}-{model}-{index}-{time.strftime('%d%H%M%S')}-{uuid.uuid4().hex[:4]}"
        self.folder = SCRATCH / f"w{uuid.uuid4().hex[:8]}"
        self.home = self.folder / "home"
        self.home.mkdir(parents=True)
        self.sessions, self.notes, self.calls = [], {}, []

    def project(self, name, files):
        """A small repository, as a room is found by its repository."""
        root = self.folder / name
        for path, text in files.items():
            (root / path).parent.mkdir(parents=True, exist_ok=True)
            (root / path).write_text(text, encoding="utf-8", newline="\n")
        git = ["git", "-c", "user.name=Harbour", "-c", "user.email=harbour@example.invalid", "-c", "commit.gpgsign=false"]
        for command in (["init", "-q", "-b", "main"], ["add", "-A"], ["commit", "-q", "-m", "Start"]):
            subprocess.run([*git, *command], cwd=root, check=True, capture_output=True)
        return root

    def claude(self, cwd, prompt, mod=True, allow=(), timeout=200, budget=1.0, name="session", model=None, native=False):
        """Starts a session and waits for it. `native` leaves it the tools by which agents write to one another without any board. The settings, plugins and CLAUDE.md of the person stay out: theirs talks of message boards.
        One thing of theirs comes along, in `--settings`: for how long their machine keeps old sessions. Without it a session that doesn't read their settings might clear away what they wanted kept."""
        session = str(uuid.uuid4())
        command = [shutil.which("claude") or "claude", "-p", prompt, "--model", model or self.model, "--session-id", session, "--output-format", "stream-json", "--verbose",
                   "--setting-sources", "project", "--strict-mcp-config", "--permission-prompts", "none", "--max-budget-usd", str(budget)]
        if mod:
            command += ["--plugin-dir", str(MOD)]
        guard = {"hooks": {"PreToolUse": [{"matcher": "SendMessage", "hooks": [{"type": "command", "command": f'"{pathlib.Path(sys.executable).as_posix()}" "{(HERE / "guard.py").as_posix()}"'}]}]}}
        command += retention.flags(guard if native else None)
        if not native:
            command += ["--disallowedTools", "SendMessage", "ListAgents"]
        command += ["--allowedTools", *allow, *(["mcp__teahouse__tea"] if mod else [])]
        self.calls.append({"name": name, "session": session, "cwd": str(cwd), "mod": mod, "command": command[1:]})
        if self.dry:
            return {"dry": True}
        out = self.folder / f"{name}.jsonl"
        started = time.time()
        with open(out, "wb") as sink, open(self.folder / f"{name}.err", "wb") as errors:
            process = subprocess.Popen(command, cwd=cwd, env=clean_env(self.home), stdin=subprocess.DEVNULL, stdout=sink, stderr=errors)
            try:
                process.wait(timeout)
            except subprocess.TimeoutExpired:
                subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], capture_output=True)
                self.calls[-1]["timeout"] = True
        self.calls[-1]["seconds"] = round(time.time() - started, 1)
        self.sessions.append((name, session))
        return result_of(out)

    def archive(self):
        # A `tea` that stands in the folder keeps Windows from removing it.
        for home, tea in OPEN:
            if home == str(self.home) and tea.process.poll() is None: tea.close()
        target = RUNS / self.trial / self.id
        for name, session in self.sessions:
            for found in (pathlib.Path.home() / ".claude" / "projects").glob(f"*/{session}*"):
                place = self.folder / "transcripts" / name / found.name
                place.parent.mkdir(parents=True, exist_ok=True)
                shutil.copytree(found, place) if found.is_dir() else shutil.copy2(found, place)
        (self.folder / "run.json").write_text(json.dumps({"trial": self.trial, "arm": self.arm, "index": self.index, "model": self.model, "at": time.time(), "notes": self.notes, "calls": self.calls}, indent=1, ensure_ascii=False), encoding="utf-8")
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copytree(self.folder, target, ignore=shutil.ignore_patterns(".git", "__pycache__"))
        for _ in range(20):
            try:
                remove(self.folder)
                break
            except OSError:
                time.sleep(0.25)
        return target


def rows(path):
    if not pathlib.Path(path).exists():
        return []
    found = []
    for line in open(path, encoding="utf-8", errors="replace"):
        try:
            found.append(json.loads(line))
        except ValueError:
            pass
    return found


def result_of(path):
    """The last line of the output. A session that was killed has none, and that is said and not counted as a wrong answer."""
    return next((r for r in reversed(rows(path)) if r.get("type") == "result"), {"result": "", "total_cost_usd": 0, "missing": True})


def run_info(folder):
    return json.loads((folder / "run.json").read_text(encoding="utf-8"))


def transcripts(folder, name):
    """{loop: rows}: `main` and one for each subagent of that session, from the transcripts and not from the output."""
    base = folder / "transcripts" / name
    found = {}
    for path in base.rglob("*.jsonl") if base.exists() else []:
        found["main" if path.parent == base else path.stem] = rows(path)
    return found


def blocks(row):
    content = (row.get("message") or {}).get("content")
    if isinstance(content, str):
        return [{"type": "text", "text": content}]
    return [b for b in content or [] if isinstance(b, dict)]


def tool_calls(transcript):
    return [b for r in transcript if r.get("type") == "assistant" for b in blocks(r) if b.get("type") == "tool_use"]


def usage(transcript):
    """Tokens of each request to the model. A request is written as several rows with one id, so each id counts once, with its last numbers."""
    seen = {}
    for r in transcript:
        message = r.get("message") or {}
        if r.get("type") == "assistant" and message.get("usage") and message.get("id"):
            u = message["usage"]
            seen[message["id"]] = (u.get("input_tokens", 0) + u.get("cache_creation_input_tokens", 0) + u.get("cache_read_input_tokens", 0), u.get("output_tokens", 0))
    return list(seen.values())


def given(row):
    """What this row put before the model that it hadn't written itself, as text. A note a mod still holds back isn't there yet, and what the
    agent posted itself, which some rows repeat, was never given to it: a grader of mine took both for a delivery once."""
    if row.get("type") == "attachment":
        note = row.get("attachment") or {}
        return "\n".join(c for c in note.get("content") or [] if isinstance(c, str)) if note.get("type") == "plugin_note" else ""
    if row.get("type") != "user": return ""
    return "\n".join(b.get("text") or (b["content"] if isinstance(b.get("content"), str) else json.dumps(b.get("content"), ensure_ascii=False)) for b in blocks(row))


def reaches(transcript, words):
    """The rows that gave the model these words."""
    return [r for r in transcript if words in given(r)]


def cost(folder):
    return sum(result_of(p).get("total_cost_usd", 0) or 0 for p in folder.glob("*.jsonl"))


def spent():
    return sum(cost(p.parent) for p in RUNS.glob("*/*/run.json"))


def number(text):
    """The one number in a file that should hold one number, however it was written. More than one number, or none: no answer."""
    found = re.findall(r"-?\d[\d,_ ]*(?:\.\d+)?", text or "")
    if len(found) != 1:
        return None
    return float(re.sub(r"[,_ ]", "", found[0]))


def read(path, default=""):
    try:
        return pathlib.Path(path).read_text(encoding="utf-8", errors="replace")
    except OSError:
        return default


def table(headers, lines):
    lines = [[str(c) for c in line] for line in lines]
    widths = [max(len(r[i]) for r in [headers, *lines]) for i in range(len(headers))]
    for row in [headers, ["-" * w for w in widths], *lines]:
        print("  ".join(c.ljust(w) for c, w in zip(row, widths)).rstrip())
