"""The message board. post <name> <text...> | read [last n, default 30]"""
import datetime, os, sys
sys.stdout.reconfigure(encoding="utf-8")
PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "board.txt")
if len(sys.argv) >= 4 and sys.argv[1] == "post":
    text = " ".join(sys.argv[3:]).replace("\\n", "\n    ")
    entry = f"[{datetime.datetime.now():%H:%M:%S}] {sys.argv[2]}: {text}\n"
    # One write in append mode, so that posts at the same moment don't mix.
    with open(PATH, "ab", buffering=0) as f:
        f.write(entry.encode("utf-8"))
elif len(sys.argv) >= 2 and sys.argv[1] == "read":
    count = int(sys.argv[2]) if len(sys.argv) > 2 else 30
    lines = open(PATH, encoding="utf-8").read().splitlines() if os.path.exists(PATH) else []
    starts = [i for i, line in enumerate(lines) if line.startswith("[")]
    print("\n".join(lines[starts[-count] if len(starts) > count else 0:]) or "(empty)")
else:
    sys.exit(__doc__)
