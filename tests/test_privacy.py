"""合成データだけで Git インデックス、履歴、出力の伏せ字を確認する。"""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

CHECK = Path(__file__).resolve().parents[1] / "scripts" / "check_privacy.py"


class PrivacyTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
        for role in ("GIT_AUTHOR", "GIT_COMMITTER"):
            self.env[role + "_NAME"] = "Synthetic"
            self.env[role + "_EMAIL"] = "synthetic" + "@users.noreply.github.com"
        self.git("init", "-q")
        self.git("config", "core.hooksPath", "disabled-hooks")

    def git(self, *args):
        subprocess.run(["git", *args], cwd=self.root, env=self.env, check=True, capture_output=True)

    def check(self, *args, blocked=False):
        result = subprocess.run([sys.executable, "-I", str(CHECK), *args], cwd=self.root,
                                env=self.env, capture_output=True, text=True)
        self.assertEqual(result.returncode, int(blocked))
        self.assertNotIn("PRIVATE_SAMPLE", result.stdout + result.stderr)
        return result.stdout

    def test_index(self):
        path = self.root / "PRIVATE_SAMPLE.md"
        path.write_text("PRIVATE_SAMPLE" + "@example.invalid", encoding="utf-8")
        self.git("add", ".")
        path.write_text("safe", encoding="utf-8")
        self.assertIn("email", self.check(blocked=True))
        self.git("add", ".")
        self.check("--identity")

    def test_forced_files(self):
        for name in ("PRIVATE_SAMPLE.png", "capture.pcapng", ".env", "secrets.json"):
            (self.root / name).write_bytes(b"test")
        (self.root / "fake.cs").write_bytes(b"abc\0def")
        self.git("add", "-f", ".")
        result = self.check(blocked=True)
        self.assertEqual(result.count("unexpected-file"), 4)
        self.assertIn("binary", result)

    def test_content(self):
        values = ["C:" + r"\Users" + r"\PRIVATE_SAMPLE\a", "192.168." + "99.12",
                  "ab:cd:ef:" + "12:34:56", "ghp_" + "a" * 36,
                  "-----BEGIN " + "PRIVATE KEY-----", "password" + "=PRIVATE_SAMPLE"]
        (self.root / "source.txt").write_text("\n".join(values), encoding="utf-8")
        self.git("add", ".")
        result = self.check(blocked=True)
        for rule in ("user-path", "LAN-address", "device-address", "token", "private-key", "credential"):
            self.assertIn(rule, result)

    def test_github_merge_committer(self):
        self.env["GIT_COMMITTER_EMAIL"] = "noreply" + "@github.com"
        self.git("commit", "--allow-empty", "-qm", "Synthetic merge")
        self.check("--history")
        # GitHub の履歴用アドレスを手元のコミット設定には使わせない。
        self.assertIn("review-email", self.check("--identity", blocked=True))

    def test_github_merge_private_author(self):
        self.env["GIT_AUTHOR_EMAIL"] = "PRIVATE_SAMPLE" + "@example.invalid"
        self.env["GIT_COMMITTER_EMAIL"] = "noreply" + "@github.com"
        self.git("commit", "--allow-empty", "-qm", "Synthetic merge")
        self.assertIn("review-email", self.check("--history", blocked=True))

    def test_github_merge_address_outside_committer(self):
        address = "noreply" + "@github.com"
        self.env["GIT_AUTHOR_EMAIL"] = address
        self.git("commit", "--allow-empty", "-qm", address)
        result = self.check("--history", blocked=True)
        self.assertIn("[review-email]", result)
        self.assertIn("[email]", result)
        self.assertNotIn(address, result)

    def test_github_merge_lookalikes(self):
        for address in ("PRIVATE_SAMPLE" + "@github.com", "PRIVATE_SAMPLE" + "noreply" + "@github.com",
                        "noreply" + "@github.com.example.invalid"):
            self.env["GIT_COMMITTER_EMAIL"] = address
            self.git("commit", "--allow-empty", "-qm", "Synthetic lookalike")
        self.assertEqual(self.check("--history", blocked=True).count("review-email"), 3)

    def test_history(self):
        self.env["GIT_AUTHOR_EMAIL"] = "PRIVATE_SAMPLE" + "@example.invalid"
        self.assertIn("review-email", self.check("--identity", blocked=True))
        path = self.root / "PRIVATE_SAMPLE.log"
        path.write_bytes(b"test")
        self.git("add", "-f", ".")
        self.git("commit", "-qm", "synthetic")
        self.git("rm", "-q", path.name)
        self.git("commit", "-qm", "removed")
        self.check()
        result = self.check("--history", blocked=True)
        self.assertIn("review-email", result)
        self.assertIn("unexpected-file", result)


if __name__ == "__main__":
    unittest.main()
