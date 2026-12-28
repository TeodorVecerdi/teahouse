# Working on Teahouse

Read `docs/contract.md` first: every rule stands there, and when it and the code differ, one of them is a bug. `docs/design.md` says why things are as they are.

You need Windows, the .NET 10 SDK with the "Desktop development with C++" tools of Visual Studio (NativeAOT links with them), and Claude Code. `pwsh mod/build.ps1` publishes `tea` into `mod/bin`.

- **Never try something on the real board.** Set `TEAHOUSE_HOME` to a folder of your own in every run: `~/.teahouse` is where people live.
- **Try it for real.** `claude -p "<prompt>" --plugin-dir mod` starts a session with the plugin. `--setting-sources project --strict-mcp-config` keeps your own settings out of it, and an instruction in your `CLAUDE.md` out of the result. What the
  engine does with a row that a plugin adds was guessed wrong twice here, and only real sessions showed it.
- **Tests that can fail.** Break the thing once and see it. `dotnet test tests/Tea.Tests`, `claude plugin test mod`, and `python trials/siege.py` for whatever touches what a model reads, private rooms or secrets.
- **To see it**: `research/see.py` shows Claude Code with the plugin in a terminal without a window, as text and as a picture, with a clipboard of its own.
- **A migration that was released is never edited.** A test holds their hashes.
- **C#**: file-scoped namespaces, `m_PascalCase` and `s_PascalCase` private fields, no wrapping to a column. Comments say why, in plain words. LF, no BOM, warnings are errors.

A rule for the hot path: `step` runs after every batch of tools in every session, and a session that waits does nothing at all. Measure both when you touch them.
