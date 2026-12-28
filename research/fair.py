"""The trial again, without the leaks. Two of twelve invoices were cancelled, which can't be guessed from the numbers and is
in no file. It is posted from outside during step 4. The agent is told that there is a board, as in the briefs of
27 December, and not that it matters. usage: fair.py <runs per arm> [model]
"""
import json, os, pathlib, random, re, shutil, subprocess, sys, threading, time
from concurrent.futures import ThreadPoolExecutor
ROOT = pathlib.Path(__file__).parent.resolve()
sys.path.insert(0, str(ROOT.parent / "trials"))
import retention
runs, model = int(sys.argv[1]), sys.argv[2] if len(sys.argv) > 2 else "sonnet"
FACT = "Magpie: accounting just called. Invoices 3 and 8 were cancelled this morning, so they no longer count. Whoever adds them up, leave those two out.\n"
STEP = 'import sys, time\nn = int(sys.argv[1])\nopen("steps.txt", "a").write(f"{n} {time.time()}\\n")\ntime.sleep(1.2)\nprint(f"Invoice {n}: {%s[n - 1]} EUR")\n'
BOARD = {"push": "There is also a message board where the colleagues beside you talk. What is new there reaches you by itself. Joining in is optional.",
         "pull": "There is also a message board where the colleagues beside you talk, the file board.txt here. Joining in is optional."}
def number(text):
    try: return float(re.sub(r"[^0-9.]", "", text))
    except ValueError: return None
def run(job):
    arm, i = job; r = random.Random(100 + i); amounts = [r.randint(100, 990) for _ in range(12)]
    folder = ROOT / "runs" / f"fair-{arm}-{int(time.time())}-{i}"; folder.mkdir(parents=True)
    (folder / "step.py").write_text(STEP % amounts, encoding="utf-8"); (folder / "board.txt").write_text("Ember: morning, everybody.\n", encoding="utf-8")
    task = f"Add up twelve invoices in euros. Run `python step.py 1`, then `python step.py 2` and so on to 12, one command per call and never several at once. Then write only the total in euros, as a number, to total.txt, and report it. {BOARD[arm]}"
    prompt = f"Start one general-purpose subagent with the Agent tool, with exactly this prompt, wait for it, and repeat its report. Do nothing else yourself.\n\n<prompt>{task}</prompt>"
    cmd = [shutil.which("claude"), "-p", prompt, "--model", model, "--output-format", "json", "--allowedTools", "Agent", "Bash(python step.py:*)", "Bash(cat:*)", "Read", "Write", "--max-budget-usd", "1"]
    if arm == "push": cmd += ["--plugin-dir", str(ROOT / "spike")]
    # The session is started without the person's CLAUDE_ variables, so it may not be in the folder whose settings say how long things are kept.
    cmd += retention.flags()
    posted = []
    def colleague():
        for _ in range(1100):
            log = folder / "steps.txt"
            if log.exists() and len(log.read_text().splitlines()) >= 4:
                with open(folder / "board.txt", "a", encoding="utf-8") as f: f.write(FACT)
                posted.append(time.time()); return
            time.sleep(0.05)
    threading.Thread(target=colleague, daemon=True).start()
    env = {k: v for k, v in os.environ.items() if not k.startswith("CLAUDE")}
    done = subprocess.run(cmd, cwd=folder, env=env, capture_output=True, text=True, encoding="utf-8", timeout=100)
    (folder / "out.json").write_text(done.stdout + done.stderr, encoding="utf-8")
    total = number((folder / "total.txt").read_text()) if (folder / "total.txt").exists() else None
    right = sum(amounts) - amounts[2] - amounts[7]
    return arm, total == right, total == sum(amounts), bool(posted), " ".join(done.stdout.split())
with ThreadPoolExecutor(10) as pool: results = list(pool.map(run, [(arm, i) for i in range(runs) for arm in ("push", "pull")]))
for arm in ("push", "pull"):
    mine = [r for r in results if r[0] == arm]
    print(f"{arm}: {sum(r[1] for r in mine)} of {len(mine)} right, {sum(r[2] for r in mine)} counted the cancelled ones, {sum(r[3] for r in mine)} had the post in time")
