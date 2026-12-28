"""A hook for the trials that leave SendMessage on: an agent may write to the subagents of its own session and to nobody else. ListAgents shows
it every session on this machine, the person's own among them, and none of those has asked to be in a trial."""
import json, re, sys
to = str((json.load(sys.stdin).get("tool_input") or {}).get("to", ""))
if not re.fullmatch(r"main|a[0-9a-f]{16}", to):
    print(json.dumps({"hookSpecificOutput": {"hookEventName": "PreToolUse", "permissionDecision": "deny", "permissionDecisionReason": "Only the agents of this session can be reached here."}}))
