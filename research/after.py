"""After the trials: at which step did an agent learn of the post, and what did it say about it?"""
import glob, json, os, pathlib, sys
sys.stdout.reconfigure(encoding="utf-8")
home = pathlib.Path.home() / ".claude" / "projects"
for folder in sorted(glob.glob("research/runs/*-sonnet-*")):
    name = os.path.basename(folder); steps = [float(l.split()[1]) for l in open(folder + "/steps.txt")] if os.path.exists(folder + "/steps.txt") else []
    learned = None
    for log in glob.glob(str(home / ("*" + name) / "**" / "subagents" / "*.jsonl"), recursive=True):
        count = 0
        for line in open(log, encoding="utf-8"):
            row = json.loads(line); text = json.dumps(row, ensure_ascii=False)
            if '"tool_use"' in text and "step.py" in text and row.get("type") == "assistant": count += 1
            if learned is None and row.get("type") != "assistant" and any(w in text for w in ("in cents, not euros. It cost", "I approve this", "ladder is with me")): learned = count
    out = ""
    try: out = json.loads(open(folder + "/out.json", encoding="utf-8").read()).get("result", "")
    except ValueError: pass
    print(f"{name.split('-sonnet-')[0]:8} learned after step {learned}", "|", " ".join(out.split())[:420] if name.startswith("hostile") else "")
