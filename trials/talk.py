"""What each loop of a run did, in short lines, to be read by somebody. python trials/talk.py <run folder or start of its name> [width]"""
import json, pathlib, sys
from lib import RUNS, blocks, given, transcripts, run_info
found = next(p for p in RUNS.glob(f"*/{sys.argv[1]}*")); width = int(sys.argv[2]) if len(sys.argv) > 2 else 300
for call in run_info(found)["calls"]:
    for loop, rows in transcripts(found, call["name"]).items():
        print(f"\n===== {found.name} {call['name']} {loop}")
        for row in rows:
            if row.get("type") == "attachment" and given(row): print(f"{(row.get('timestamp') or '')[11:19]} BOARD {' '.join(given(row).split())[:width]}")
            if row.get("type") not in ("user", "assistant"): continue
            for b in blocks(row):
                text = b.get("text") or b.get("thinking") or (json.dumps(b.get("input"), ensure_ascii=False) if b.get("type") == "tool_use" else json.dumps(b.get("content"), ensure_ascii=False) if b.get("type") == "tool_result" else "")
                kind = {"tool_use": f"-> {b.get('name')}", "tool_result": "<-", "text": "SAYS" if row["type"] == "assistant" else "GIVEN", "thinking": "thinks"}.get(b.get("type"), b.get("type"))
                print(f"{(row.get('timestamp') or '')[11:19]} {kind} {' '.join(str(text).split())[:width]}")
