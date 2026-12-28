"""Offline checks for selecting, applying and publishing browser component updates."""
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools/runtime"))
import update_browser_components as update
import publish_browser_components as publish


class BrowserComponentTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()
        self.output = self.root / "outputs"
        env = patch.dict(os.environ, GITHUB_OUTPUT=str(self.output), GITHUB_SHA="c"*40)
        env.start()
        self.addCleanup(env.stop)
        self.tools = self.root / update.TOOLS
        self.tools.mkdir(parents=True)
        (self.root / "temp").mkdir()
        self.work = self.root / "candidate"
        (self.work / update.TOOLS).mkdir(parents=True)
        for module in [update, publish]:
            scope = patch.object(module, "ROOT", self.root)
            scope.start()
            self.addCleanup(scope.stop)
        self.version = "26.1209.2770.0"
        self.url = f"{update.FEED}/releases/{self.version}/ChatGPT-x64.msix"
        self.package = {"architecture": "x64", "downloadUrl": self.url}
        self.feed = {"schemaVersion": 1, "packageVersion": self.version, "packages": [self.package]}
        self.archive = self.work / publish.ASSET
        self.archive.write_bytes(b"tested ZIP")
        self.sha = update.digest(self.archive)
        self.old = {update.BROWSER: dict(bundleId="b8", manifestSha256="A"*64, retainedPaths=["manifest.json"]),
                    update.HOST: dict(bundleId="h7", sha256="B"*64, fileName="extension-host.exe"),
                    update.SOURCE: dict(packageVersion="26.1201.5006.0", msixSha256="C"*64, archiveSha256="D"*64)}
        for name, data in self.old.items():
            update.write(self.tools / name, data)

    def test_selects_one_official_x64_package_and_rejects_downgrades(self):
        self.assertEqual(update.select_release(self.feed, "26.1201.5006.0"), (self.version, self.url))
        with self.assertRaises(ValueError):
            update.select_release(self.feed, "26.1210.1.0")
        for bad in [[], [self.package]*2, [dict(self.package, downloadUrl=self.url+"?other")],
                    [dict(self.package, downloadUrl=self.url.replace("oaistatic.com", "oaistatic.com.invalid"))]]:
            with self.assertRaises(ValueError):
                update.select_release(dict(self.feed, packages=bad), self.version)

    def test_current_version_stops_after_the_feed(self):
        update.write(self.tools / update.SOURCE, {"packageVersion": self.version})
        with patch.object(update, "download", return_value=json.dumps(self.feed)) as fetch:
            update.update(None, False)
            fetch.assert_called_once_with(update.FEED + "/windows-release.json")

    def test_windows_powershell_rebuilds_module_path_for_scripts_and_build(self):
        cli = self.work / "Release/runtime/codex/codex.exe"
        cli.parent.mkdir(parents=True)
        cli.touch()
        with patch.dict(os.environ, PSModulePath="pwsh-modules", PATH="tools"), \
             patch.object(update.subprocess, "run") as run:
            update.validate(self.work, self.old[update.BROWSER], self.old[update.HOST])
            calls = {Path(call.args[0][0]).name: call.kwargs for call in run.call_args_list}
            for command in ("powershell.exe", "build.bat"):
                env = calls[command].get("env", os.environ)
                self.assertFalse(any(key.upper() == "PSMODULEPATH" for key in env), command)
                self.assertEqual(env["PATH"], "tools")
            self.assertEqual(os.environ["PSModulePath"], "pwsh-modules")

    def test_schedule_skips_current_version_before_querying_github(self):
        update.write(self.tools / update.SOURCE, {"packageVersion": self.version})
        with patch.object(update, "download", return_value=json.dumps(self.feed)), \
             patch.object(update.subprocess, "check_output") as gh:
            self.assertFalse(update.scheduled_update_needed())
            gh.assert_not_called()

    def test_schedule_only_skips_an_open_review_of_this_version_in_this_repo(self):
        branch = f"automation/browser-components-{self.version}-{self.sha[:12]}"
        review = dict(number=42, head=dict(ref=branch, repo=dict(id=1)), base=dict(repo=dict(id=1)))
        unrelated = [dict(review, head=dict(ref=branch, repo=dict(id=2))),
                     dict(review, head=dict(ref=branch.replace(self.version, "1.2.3.4"), repo=dict(id=1)))]
        with patch.object(update, "download", return_value=json.dumps(self.feed)), \
             patch.object(update.subprocess, "check_output") as gh:
            gh.return_value = json.dumps([unrelated])
            self.assertTrue(update.scheduled_update_needed())
            gh.return_value = json.dumps([unrelated, [review]])
            self.assertFalse(update.scheduled_update_needed())
            self.assertIn("state=open", gh.call_args.args[0][-1])

    def test_snapshot_only_copies_relative_project_files(self):
        for path in [self.tools / update.HOST, Path("..") / self.root.name / update.TOOLS / update.HOST]:
            with patch.object(update.subprocess, "check_output", return_value=str(path).encode()), self.assertRaises(ValueError):
                update.snapshot(self.work)
        self.assertFalse((self.work / update.TOOLS / update.HOST).exists())

    def test_failed_install_restores_all_original_pins(self):
        original = {name: (self.tools / name).read_bytes() for name in update.PINS}
        for name in update.PINS:
            (self.work / update.TOOLS / name).write_bytes(b"candidate")
        with patch.object(update, "powershell", side_effect=RuntimeError("restore failed")), self.assertRaises(RuntimeError):
            update.apply_update(self.work, original, self.archive, self.sha)
        for name in update.PINS:
            self.assertEqual((self.tools / name).read_bytes(), original[name])

    def test_concurrent_edits_survive(self):
        original = {name: (self.tools / name).read_bytes() for name in update.PINS}
        pin = self.tools / update.BROWSER
        pin.write_bytes(b"local edit")
        with self.assertRaises(RuntimeError):
            update.apply_update(self.work, original, self.archive, self.sha)
        self.assertEqual(pin.read_bytes(), b"local edit")

    def candidate(self):
        folder = self.root / "upload"
        folder.mkdir()
        self.archive.rename(folder / publish.ASSET)
        update.write(folder / update.BROWSER, dict(self.old[update.BROWSER], bundleId="b9", manifestSha256="E"*64))
        update.write(folder / update.HOST, self.old[update.HOST])
        update.write(folder / update.SOURCE, dict(packageVersion=self.version, archiveSha256=self.sha, msixSha256="F"*64))
        return folder

    def test_publisher_rejects_wider_allowlist_bad_hash_and_reused_generation(self):
        folder = self.candidate()
        self.assertEqual(publish.validate_artifact(folder), (self.version, self.sha))
        pin = folder / update.BROWSER
        valid = update.read(pin)
        for invalid in [dict(valid, retainedPaths=["bin/"]), dict(valid, bundleId="b8")]:
            update.write(pin, invalid)
            with self.assertRaises(ValueError):
                publish.validate_artifact(folder)
        update.write(pin, valid)
        (folder / publish.ASSET).write_bytes(b"tampered")
        with self.assertRaises(ValueError):
            publish.validate_artifact(folder)

    def test_download_verified_and_branch_pushed_before_handing_off_pr(self):
        folder = self.candidate()
        calls = []

        def execute(*args):
            self.assertFalse(self.output.exists())
            calls.append(args[:3])
            if args[:3] == ("gh", "release", "download"):
                (Path(args[-1]) / publish.ASSET).write_bytes(b"tested ZIP")
            return "pins" if args[:2] == ("git", "diff") else ""

        with patch.object(publish, "run", execute), patch.object(publish.subprocess, "run") as view:
            view.return_value.returncode = 1
            publish.publish(folder)
        self.assertLess(calls.index(("gh", "release", "create")), calls.index(("gh", "release", "download")))
        self.assertLess(calls.index(("gh", "release", "download")), calls.index(("git", "push", "origin")))
        self.assertEqual(calls[-1], ("git", "push", "origin"))
        line, = self.output.read_text(encoding="utf-8").splitlines()
        name, payload = line.split("=", 1)
        self.assertEqual(name, "pr")
        pr = json.loads(payload)
        self.assertEqual(pr["base"], "main")
        self.assertEqual(pr["head"], f"automation/browser-components-{self.version}-{self.sha[:12]}")
        self.assertIn(self.version, pr["title"])
        self.assertIn(self.sha, pr["body"])
        self.assertIn("- [ ] 手动验证", pr["body"])

    def test_first_release_with_unchanged_pins_does_not_push_or_open_a_pr(self):
        folder = self.candidate()
        for name in update.PINS:
            (self.tools / name).write_bytes((folder / name).read_bytes())
        calls = []

        def execute(*args):
            calls.append(args[:3])
            if args[:3] == ("gh", "release", "download"):
                (Path(args[-1]) / publish.ASSET).write_bytes(b"tested ZIP")
            return ""

        with patch.object(publish, "run", execute), patch.object(publish.subprocess, "run") as view:
            view.return_value.returncode = 1
            publish.publish(folder)
        self.assertFalse(self.output.exists())
        self.assertEqual(calls, [("gh", "release", "create"), ("gh", "release", "download"),
                                 ("git", "diff", "--name-only")])

    def test_existing_review_skips_push_and_pr_handoff(self):
        folder = self.candidate()

        def execute(*args):
            self.assertNotEqual(args[:2], ("git", "push"))
            if args[:3] == ("gh", "release", "download"):
                (Path(args[-1]) / publish.ASSET).write_bytes(b"tested ZIP")
            if args[:3] == ("gh", "pr", "list"):
                return "14"
            return "pins" if args[:2] == ("git", "diff") else ""

        with patch.object(publish, "run", execute), patch.object(publish.subprocess, "run") as view:
            view.return_value.returncode = 1
            publish.publish(folder)
        self.assertFalse(self.output.exists())

    def test_interrupted_release_is_repaired_and_a_bad_download_stops_before_git(self):
        folder = self.candidate()
        calls = []

        def execute(*args):
            calls.append(args[:3])
            if args[:3] == ("gh", "release", "download"):
                (Path(args[-1]) / publish.ASSET).write_bytes(b"different ZIP")
            return ""

        with patch.object(publish, "run", execute), patch.object(publish.subprocess, "run") as view:
            view.return_value.returncode = 0
            with self.assertRaisesRegex(ValueError, "published asset"):
                publish.publish(folder)
        self.assertFalse(self.output.exists())
        self.assertEqual(calls, [("gh", "release", action) for action in ("view", "upload", "download")])
        self.assertEqual(update.read(self.tools / update.SOURCE), self.old[update.SOURCE])


if __name__ == "__main__":
    unittest.main()
