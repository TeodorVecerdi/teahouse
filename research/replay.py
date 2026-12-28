"""What would each agent of the evening have been handed, under three rules? Characters / 4 stands for tokens."""
import datetime as dt, glob, json, re, sys
sys.argv = ["", *sys.argv[1:]]; src = open("research/latency.py", encoding="utf-8").read().split("waits, never")[0]; exec(src)
size = lambda ps: sum(len(p[2]) + len(p[1]) + 14 for p in ps) // 4
first = lambda text: len(text.split("\n")[0][:160]) // 4 + 6
print(f"{'agent':10} everything     named in full, rest as one line     named only")
tot = [0, 0, 0]
for n, a in sorted(agents.items()):
    while_there = [p for p in posts if a["start"] <= p[0] <= a["steps"][-1] and p[1] != n]
    named = [p for p in while_there if re.search(rf"\b{n}\b", p[2])]; rest = [p for p in while_there if p not in named]
    row = [size(while_there), size(named) + sum(first(p[2]) for p in rest), size(named)]; tot = [x + y for x, y in zip(tot, row)]
    print(f"{n:10} {len(while_there):3} posts {row[0]:5}      {len(named):3} + {len(rest):2} lines {row[1]:5}      {row[2]:5}")
print(f"all agents together: {tot[0]} / {tot[1]} / {tot[2]} tokens, once each")
