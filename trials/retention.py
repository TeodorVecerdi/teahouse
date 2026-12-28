"""For how many days Claude Code keeps what a session leaves behind on this machine, and how the sessions that are started from here are told.

    python trials/retention.py      the days, where they are from, and what to add to a `claude` command of your own

When a session starts, Claude Code deletes transcripts that are older than `cleanupPeriodDays`: 30 days, unless a settings file says otherwise. The
trials start theirs with `--setting-sources project`, which leaves the person's own settings unread. The documentation doesn't say what such a
session sweeps with. Tried on Claude Code 2.1.358 (research/sweep.py, in folders of its own): it sweeps nothing at all, and with days in `--settings`
it sweeps by those. So every session that anything in this repository starts is given the days of the machine it runs on, in `--settings`: what
it clears away is then what the person's own sessions would, whatever a later Claude Code does with a session that isn't told. Where those days
can't be had, it is given ten years: a trial must never be what deletes somebody's history. This file is the one place that knows any of it.
"""
import json, os, pathlib, sys

KEY = "cleanupPeriodDays"
# What Claude Code's documentation names for keeping things long. Nothing on a machine is older than that.
KEEP = 3650


def home():
    """Where the sessions that are started here keep their things. They get none of the person's CLAUDE_ variables, so it is the usual folder, whatever CLAUDE_CONFIG_DIR says."""
    return pathlib.Path.home() / ".claude"


def managed():
    """The files of an organization, which stand above everybody's own."""
    folder = {"win32": pathlib.Path(os.environ.get("ProgramFiles", "C:/Program Files")) / "ClaudeCode", "darwin": pathlib.Path("/Library/Application Support/ClaudeCode")}.get(sys.platform, pathlib.Path("/etc/claude-code"))
    return [folder / "managed-settings.json", *sorted((folder / "managed-settings.d").glob("*.json"))]


def said(path):
    """What one settings file says: (days, None), (None, why not), or (None, None) when it isn't there."""
    path = pathlib.Path(path)
    if not path.exists():
        return None, None
    try:
        settings = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as problem:
        return None, f"{path} can't be read ({type(problem).__name__})"
    if not isinstance(settings, dict) or KEY not in settings:
        return None, f"{path} doesn't say"
    value = settings[KEY]
    if isinstance(value, bool) or not isinstance(value, int) or value < 1:
        return None, f"{path} has {value!r}, which is no number of days"
    return value, None


def days(user=None, policies=None):
    """The days of this machine, and a sentence that says where they are from.

    As Claude Code takes them: what an organization deploys goes before the person's own file. Of several such files the longest counts here, because
    they stand above whatever is passed to a session anyway. What the registry, a profile or a server holds isn't read, for the same reason.
    Without a number that can be relied on, everything is kept: no file, a file that can't be read, one that doesn't say, or one that says something
    else than a whole number of days. Claude Code's own 30 days are never assumed.
    """
    user = pathlib.Path(user) if user is not None else home() / "settings.json"
    found = [(value, path) for path in (managed() if policies is None else policies) for value, _ in [said(path)] if value is not None]
    if found:
        value, path = max(found, key=lambda one: one[0])
        return value, f"{value} days, from {path}"
    value, problem = said(user)
    if value is not None:
        return value, f"{value} days, from {user}"
    return KEEP, f"{KEEP} days, which keeps everything: {problem or f'there is no {user}'}"


def settings(more=None, **where):
    """What goes behind `--settings`: the days, and whatever else a session needs there. There can be one such flag only."""
    return json.dumps({**(more or {}), KEY: days(**where)[0]})


def flags(more=None, **where):
    """For the command line of every session that is started from this repository."""
    return ["--settings", settings(more, **where)]


if __name__ == "__main__":
    print(days()[1])
    print("For a session of your own that leaves your settings out, add:")
    print(f"  --settings '{settings()}'")
