"""Git に保存する内容をローカルで検査する。値やパスは出力しない。"""
import argparse
from pathlib import PurePosixPath
import re
import subprocess
import sys

# ソースのみを扱う。拡張子を変えたバイナリも後段で検査する。
SUFFIXES = set("""
.c .cpp .h .cs .csproj .sln .xaml .manifest .props .config .json .md .txt
.yml .yaml .ps1 .cmd .py .sh
""".split())
SPECIAL = {".editorconfig", ".gitattributes", ".gitignore", "LICENSE", "src/Mirror.SessionCompat/LICENSE", ".githooks/pre-commit"}
PRIVATE = re.compile(r"(?i)(?:^|/)(?:artifacts|captures|screenshots|recordings|private|logs|bin|obj|\.vs|\.idea|\.vscode)/|(?:^|/)(?:\.env(?:\..*)?|(?:.*\.)?(?:local|secrets|credentials)\.json)$")
RULES = {
    "email": r"[\w.+-]{1,64}@[\w.-]{1,190}\.[a-z]{2,}",
    "user-path": r"(?:[a-z]:[\\/]+users|/(?:home|users))[\\/]+[^/\\\s]+",
    "device-address": r"\b(?:[a-f0-9]{2}[:-]){5}[a-f0-9]{2}\b",
    "device-id": r"\b(?:udid|serialnumber|deviceid)\b[\"']?\s*[:=]\s*[\"'][a-z0-9:-]{8,}[\"']",
    "private-key": r"-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY-----",
    "token": r"\b(?:gh[pousr]_[a-z0-9]{30,}|github_pat_[a-z0-9_]{30,}|(?:AKIA|ASIA)[A-Z0-9]{16})\b",
    "credential": r"(?:https?://[^/\s:@]+:[^/\s@]+@|\b(?:password|passwd|api[_-]?key|access[_-]?token|client[_-]?secret)[\"']?\s*[:=]\s*[\"']?[^\s\"'<>;,]{6,})",
    "media": r"data:(?:image|audio|video)/[^,\s]+;base64,",
}
PATTERNS = {k: re.compile(v, re.I) for k, v in RULES.items()}
LAN = re.compile(r"(?<![\d.])(?:10\.\d{1,3}|192\.168|172\.(?:1[6-9]|2\d|3[01]))(?:\.\d{1,3}){2}(?![\d.])")
# 既存の合成テストで使う IPAddress.Parse の引数だけを除外する。
FIXTURES = {
    "src/Mirror.Desktop/Receiver/LanInterface.cs":
        ["10.20." + tail for tail in ("32.10", "47.254", "33.1", "48.1", "32.0", "47.255")] +
        ["172.20." + tail for tail in ("0.2", "0.3", "1.3")],
    "src/Mirror.Desktop/Receiver/DirectDiscovery.cs": ["192.168." + "10.20"],
}


def git(*args):
    return subprocess.check_output(["git", *args], stderr=subprocess.DEVNULL)


def inspect(text, path=""):
    for ip in FIXTURES.get(path, ()):
        text = text.replace('IPAddress.Parse("' + ip + '")', "")
    if LAN.search(text):
        yield "LAN-address"
    for category, pattern in PATTERNS.items():
        if pattern.search(text):
            yield category


def check_blob(path, mode, oid):
    if mode not in (b"100644", b"100755"):
        yield "link-or-non-file"
        return
    yield from inspect(path)
    if PRIVATE.search(path) or (path not in SPECIAL and PurePosixPath(path).suffix.lower() not in SUFFIXES):
        yield "unexpected-file"
        return
    if int(git("cat-file", "-s", oid)) > 2 * 1024 * 1024:
        yield "oversize"
        return
    data = git("cat-file", "blob", oid)
    try:
        text = data.decode("utf-8-sig")
    except UnicodeError:
        yield "binary-or-non-UTF8"
        return
    if "\0" in text or text.startswith("version https://git-lfs.github.com/spec/"):
        yield "binary-or-LFS"
        return
    yield from inspect(text, path)


def check_email(email):
    return email.lower().endswith((b"@users.noreply.github.com", b"@noreply.github.com"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--identity", action="store_true", help="次のコミットの署名欄を確認")
    parser.add_argument("--history", action="store_true", help="HEAD までの履歴も確認")
    args = parser.parse_args()
    problems = 0
    seen = set()

    def report(location, category):
        nonlocal problems
        problems += 1
        print(f"BLOCK: {location} [{category}]")

    def scan(records, index):
        for record in records.rstrip(b"\0").split(b"\0"):
            if not record:
                continue
            meta, raw_path = record.split(b"\t", 1)
            mode, middle, last = meta.split()
            oid = middle if index else last
            if index and last != b"0":
                report("index", "unmerged")
                continue
            record_key = (mode, oid, raw_path)
            if record_key in seen:
                continue
            seen.add(record_key)
            path = raw_path.decode("utf-8")
            for category in check_blob(path, mode, oid):
                report("blob " + oid[:12].decode("ascii"), category)

    scan(git("ls-files", "--stage", "-z"), True)
    if args.identity:
        for role in ("GIT_AUTHOR_IDENT", "GIT_COMMITTER_IDENT"):
            email = git("var", role).split(b"<")[-1].split(b">")[0]
            if not check_email(email):
                report(role, "review-email")
    if args.history:
        if git("rev-parse", "--is-shallow-repository").strip() != b"false":
            report("history", "shallow-clone")
        else:
            for rev in git("rev-list", "HEAD").decode("ascii").splitlines():
                author, committer, message = git("show", "-s", "--format=%ae%x00%ce%x00%B", rev).split(b"\0", 2)
                # GitHub の Web マージ用アドレスは履歴のコミッター欄だけで許可する。
                github_committer = committer == b"noreply" + b"@github.com"
                if not check_email(author) or not (github_committer or check_email(committer)):
                    report(rev[:12], "review-email")
                for category in inspect(message.decode("utf-8")):
                    report(rev[:12], category)
                scan(git("ls-tree", "-r", "-z", rev), False)
    print(f"Checked {len(seen)} file versions, {problems} findings.")
    return int(bool(problems))


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, UnicodeError, ValueError, subprocess.CalledProcessError):
        sys.exit("BLOCK: privacy check incomplete. Check Git and file encoding.")
