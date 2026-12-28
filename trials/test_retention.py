"""python trials/test_retention.py: that no session started from this repository can run with fewer days than its machine keeps. Starts nothing."""
import json, pathlib, re, subprocess, sys, tempfile, unittest
from unittest import mock

HERE = pathlib.Path(__file__).parent.resolve()
sys.path.insert(0, str(HERE))
import retention


class Days(unittest.TestCase):
    def setUp(self):
        self.folder = pathlib.Path(self.enterContext(tempfile.TemporaryDirectory()))

    def file(self, name, text):
        path = self.folder / name
        path.write_text(text, encoding="utf-8")
        return path

    def test_the_persons_own_number_is_taken(self):
        user = self.file("settings.json", '{"cleanupPeriodDays": 3650, "theme": "dark"}')
        self.assertEqual(retention.days(user, []), (3650, f"3650 days, from {user}"))
        self.assertEqual(retention.days(self.file("short.json", '{"cleanupPeriodDays": 7}'), [])[0], 7, "a short one is theirs too")
        self.assertEqual(retention.days(self.file("bom.json", '\ufeff{"cleanupPeriodDays": 90}'), [])[0], 90)

    def test_without_a_number_everything_is_kept_and_thirty_days_are_never_assumed(self):
        for name, text, why in (("none", None, "there is no"), ("empty.json", "{}", "doesn't say"), ("broken.json", '{"cleanupPeriodDays": 30', "can't be read"), ("list.json", "[30]", "doesn't say"),
                                ("zero.json", '{"cleanupPeriodDays": 0}', "no number of days"), ("text.json", '{"cleanupPeriodDays": "30"}', "no number of days"),
                                ("half.json", '{"cleanupPeriodDays": 2.5}', "no number of days"), ("true.json", '{"cleanupPeriodDays": true}', "no number of days")):
            user = self.folder / name if text is None else self.file(name, text)
            found, said = retention.days(user, [])
            self.assertEqual(found, retention.KEEP, name)
            self.assertIn(why, said, name)
            self.assertIn("keeps everything", said, name)
        self.assertGreaterEqual(retention.KEEP, 3650)

    def test_what_an_organization_deploys_goes_first(self):
        user = self.file("settings.json", '{"cleanupPeriodDays": 3650}')
        policies = [self.file("managed-settings.json", '{"cleanupPeriodDays": 365}'), self.file("more.json", '{"cleanupPeriodDays": 400}'), self.file("other.json", '{"model": "opus"}'), self.folder / "missing.json"]
        self.assertEqual(retention.days(user, policies)[0], 400)
        self.assertEqual(retention.days(user, policies[2:])[0], 3650, "one that says nothing about it decides nothing")

    def test_the_flag_carries_the_days_beside_what_else_a_session_needs(self):
        user = self.file("settings.json", '{"cleanupPeriodDays": 3650}')
        self.assertEqual(retention.flags(user=user, policies=[]), ["--settings", '{"cleanupPeriodDays": 3650}'])
        both = json.loads(retention.flags({"hooks": {"PreToolUse": []}}, user=user, policies=[])[1])
        self.assertEqual(both, {"hooks": {"PreToolUse": []}, "cleanupPeriodDays": 3650})
        self.assertEqual(json.loads(retention.settings({"cleanupPeriodDays": 1}, user=user, policies=[])), {"cleanupPeriodDays": 3650}, "nothing that is handed in makes it shorter")


class Sessions(unittest.TestCase):
    """What each script would start, taken from the script itself. `subprocess` is the pretend one here, so nothing runs."""

    def setUp(self):
        self.enterContext(mock.patch.object(retention, "days", lambda **_: (3650, "3650 days, from a test")))

    def kept(self, command):
        self.assertEqual(command.count("--settings"), 1, command)
        self.assertEqual(json.loads(command[command.index("--settings") + 1])["cleanupPeriodDays"], 3650, command)

    def test_a_trial(self):
        import lib
        for native in (False, True):
            run = lib.Run("retention", "arm", 0, "haiku", dry=True)
            try:
                run.claude(run.folder, "Say ok.", native=native, allow=["Read"])
                command = run.calls[-1]["command"]
                self.kept(command)
                self.assertIn("project", command[command.index("--setting-sources") + 1])
                self.assertEqual("hooks" in json.loads(command[command.index("--settings") + 1]), native, "the guard of the native arm stands in the same flag")
            finally:
                lib.remove(run.folder)

    def test_every_script_that_starts_claude_hands_the_days_on(self):
        starters = [path for folder in ("trials", "research") for path in (HERE.parent / folder).glob("*.py") if re.search(r'which\("claude"\)', path.read_text(encoding="utf-8")) and path.name != "test_retention.py"]
        self.assertEqual(sorted(path.name for path in starters), ["fair.py", "lib.py", "see.py", "sweep.py", "trial.py", "weigh.py"])
        # sweep.py is what tries the days out. It hands on its own, and only ever starts a session in a folder that it made.
        own = next(path for path in starters if path.name == "sweep.py").read_text(encoding="utf-8")
        self.assertIn('"CLAUDE_CONFIG_DIR": str(config)', own)
        self.assertIn("Not started:", own)
        for path in (path for path in starters if path.name != "sweep.py"):
            self.assertTrue(re.search(r"retention\.(flags|days)\(", path.read_text(encoding="utf-8")), f"{path.name} starts a session and doesn't say for how long things are kept")

    def test_the_scripts_that_run_when_they_are_read(self):
        started = []

        def pretend(command, *_, **__):
            started.append([str(part) for part in command])
            return subprocess.CompletedProcess(command, 0, '{"usage": {"input_tokens": 1}, "result": "ok"}', "")

        folder = pathlib.Path(self.enterContext(tempfile.TemporaryDirectory()))
        (folder / "bin").mkdir()
        (folder / "bin" / "tea.exe").write_bytes(b"")
        import runpy
        for script, arguments in (("trials/weigh.py", [str(folder)]), ("research/trial.py", ["push", "1", "haiku"]), ("research/fair.py", ["1", "haiku"])):
            with mock.patch.object(subprocess, "run", pretend), mock.patch.object(sys, "argv", [script, *arguments]), mock.patch("builtins.print"), mock.patch.object(pathlib.Path, "mkdir"), mock.patch.object(pathlib.Path, "write_text"):
                try:
                    runpy.run_path(str(HERE.parent / script), run_name="__main__")
                except SystemExit:
                    pass
        sessions = [command for command in started if "-p" in command]
        self.assertGreaterEqual(len(sessions), 5, "two for the weight, one for the trial, two for the fair one")
        for command in sessions:
            self.kept(command)


if __name__ == "__main__":
    unittest.main()
