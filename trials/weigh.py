"""What the mod adds to a request when nobody speaks: weigh.py <mod folder> ..., each beside a session without any.

One bare headless session for each, that says only "ok". The number is exact, the same each time, and costs less than a cent with Haiku. The tool's
text and schema are in every request of every session on this machine, so before a word goes into them, weigh it.
"""
import json, os, pathlib, shutil, subprocess, sys, tempfile

import retention

BAR = 0.02
folders = [None, *(pathlib.Path(a).resolve() for a in sys.argv[1:])]
if len(folders) == 1: sys.exit(__doc__)
for folder in folders[1:]:
    # Claude Code says nothing about a folder that isn't there, and the mod would seem to weigh nothing.
    if not (folder / "bin" / "tea.exe").exists(): sys.exit(f"There is no built mod in {folder}: pwsh mod/build.ps1, or sh trials/build.sh <branch>.")


def tokens(mod):
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as place:
        env = {k: v for k, v in os.environ.items() if not k.startswith("CLAUDE")} | {"TEAHOUSE_HOME": str(pathlib.Path(place, "home"))}
        command = [shutil.which("claude"), "-p", "Say only: ok", "--model", "haiku", "--output-format", "json", "--setting-sources", "project", *retention.flags(), "--strict-mcp-config", "--max-budget-usd", "0.3"]
        # Always the same folder to stand in: its path is in the prompt, and would be weighed too.
        work = pathlib.Path(tempfile.gettempdir(), "teahouse-weigh"); work.mkdir(exist_ok=True)
        done = subprocess.run([*command, *(["--plugin-dir", str(mod)] if mod else [])], cwd=work, env=env, stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding="utf-8", timeout=120)
        usage = json.loads(done.stdout)["usage"]
        return usage["input_tokens"] + usage.get("cache_creation_input_tokens", 0) + usage.get("cache_read_input_tokens", 0)


bare = 0
for folder in folders:
    weight = tokens(folder)
    bare = bare or weight
    more = weight - bare
    print(f"{weight:7}" + (f"  +{more}, {more / bare:.2%}{' OVER THE BAR OF 2%' if more > BAR * bare else ''}  {folder}" if folder else "  without the mod"))
