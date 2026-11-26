"""Keeps real player, clan and server names and personal details out of Anvil Aide's public repository.

The repository (curtner04/anvil-aide) is public. Its code, tests and docs use fictional names; the real ones
appear only in the live game captures under research\\, which are never committed. The list of names to keep
out is research\\private-names.json, local only, so this script holds no name itself.

Installed as git hooks by tools\\Install-GitHooks.ps1:
  pre-commit  python -I tools/check_private_names.py --staged
  commit-msg  python -I tools/check_private_names.py --message <file>
  pre-push    python -I tools/check_private_names.py --pre-push   (refs on stdin, as git gives them)
By hand:      python -I tools/check_private_names.py --tree      (every tracked file at HEAD)

It prints where a hit is, never the word itself, and exits 1 on any hit.
"""
import json
import os
import re
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # the main checkout, which holds research\
MAP = os.path.join(REPO, "research", "private-names.json")
IDENTITY = ("curtner04", "curtner04@users.noreply.github.com")
ZERO = "0" * 40


def git(*args, binary=False):
    # git runs in the current folder: a hook runs in the worktree being committed or pushed.
    out = subprocess.run(["git"] + list(args), capture_output=True, check=True).stdout
    return out if binary else out.decode("utf-8", "replace")


def load_terms():
    if not os.path.exists(MAP):
        return None
    with open(MAP, encoding="utf-8") as f:
        data = json.load(f)
    terms = {t.lower() for t in data.get("deny", [])}
    for key in ("names", "substrings"):
        terms.update(real.lower() for real, _ in data.get(key, []))
    return sorted(terms, key=len, reverse=True)


def hits_in(text, terms):
    low = text.lower()
    return sum(1 for t in terms if t in low)


def scan_lines(label, lines, terms, found):
    for number, line in lines:
        n = hits_in(line, terms)
        if n:
            found.append("%s:%s (%d term%s)" % (label, number, n, "" if n == 1 else "s"))


def added_lines(diff):
    """(file, line number, text) for every added line of a unified diff with -U0."""
    path, number = None, 0
    for line in diff.splitlines():
        if line.startswith("+++ "):
            path = line[6:] if line.startswith("+++ b/") else line[4:]
        elif line.startswith("@@"):
            m = re.search(r"\+(\d+)", line)
            number = int(m.group(1)) if m else 0
        elif line.startswith("+") and path:
            yield path, number, line[1:]
            number += 1


def check_diff(diff, terms, found, prefix=""):
    for path, number, text in added_lines(diff):
        if path.startswith("research/"):
            found.append(prefix + path + ": research\\ is local only and is never committed")
            continue
        if hits_in(text, terms):
            found.append("%s%s:%d" % (prefix, path, number))


def check_paths(paths, terms, found, prefix=""):
    for p in paths:
        if p.startswith("research/"):
            found.append(prefix + p + ": research\\ is local only and is never committed")
        elif hits_in(p, terms):
            found.append(prefix + "a file name in " + (os.path.dirname(p) or "the root"))


def staged(terms, found):
    name = git("config", "user.name").strip()
    email = git("config", "user.email").strip()
    if (name, email) != IDENTITY:
        found.append("commit identity is not %s <%s> (git config --local user.name / user.email)" % IDENTITY)
    check_paths(git("diff", "--cached", "--name-only", "--diff-filter=ACR").splitlines(), terms, found)
    check_diff(git("diff", "--cached", "-U0", "--no-color", "--text"), terms, found)


def message(path, terms, found):
    with open(path, encoding="utf-8", errors="replace") as f:
        text = f.read()
    if text.startswith("﻿"):
        found.append("commit message starts with a byte order mark")
    body = "\n".join(l for l in text.splitlines() if not l.startswith("#"))
    scan_lines("commit message line", enumerate(body.splitlines(), 1), terms, found)


def commits(rev_range):
    return [c for c in git("rev-list", *rev_range).split() if c]


def check_commit(sha, terms, found):
    short = sha[:9] + " "
    who = git("show", "-s", "--format=%an%x00%ae%x00%cn%x00%ce", sha).strip().split("\0")
    if (who[0], who[1]) != IDENTITY or (who[2], who[3]) != IDENTITY:
        found.append(short + "author or committer is not " + "%s <%s>" % IDENTITY)
    scan_lines(short + "message line", enumerate(git("show", "-s", "--format=%B", sha).splitlines(), 1), terms, found)
    check_paths(git("show", "--name-only", "--diff-filter=ACR", "--format=", sha).splitlines(), terms, found, short)
    check_diff(git("show", "-U0", "--no-color", "--text", "--format=", sha), terms, found, short)


def pre_push(terms, found):
    archived = set(commits(["--glob=refs/archive/*"])) if git("for-each-ref", "refs/archive/").strip() else set()
    for line in sys.stdin.read().splitlines():
        parts = line.split()
        if len(parts) != 4:
            continue
        local_ref, local_sha, remote_ref, remote_sha = parts
        if local_sha == ZERO:
            found.append("deleting " + remote_ref + " is not done from here")
            continue
        if local_ref.startswith("refs/archive/") or remote_ref.startswith("refs/archive/"):
            found.append(local_ref + ": the archived private history is never pushed")
            continue
        new = commits([local_sha, "--not", "--remotes"] if remote_sha == ZERO else [remote_sha + ".." + local_sha])
        leaked = [c for c in new if c in archived]
        if leaked:
            found.append("%s: %d commit(s) of the archived private history (refs/archive/*); never push them" % (local_ref, len(leaked)))
            continue
        for sha in new:
            check_commit(sha, terms, found)


def tree(terms, found):
    for path in git("ls-files").splitlines():
        if path.startswith("research/"):
            found.append(path + ": research\\ is tracked")
            continue
        if hits_in(path, terms):
            check_paths([path], terms, found)
        data = git("show", "HEAD:" + path, binary=True)
        if b"\0" in data[:8192]:
            continue
        scan_lines(path, enumerate(data.decode("utf-8", "replace").splitlines(), 1), terms, found)


def main():
    args = sys.argv[1:]
    terms = load_terms()
    if terms is None:
        print("check_private_names: research\\private-names.json is not here; nothing to check against.")
        return 0
    found = []
    if args[:1] == ["--staged"]:
        staged(terms, found)
    elif args[:1] == ["--message"] and len(args) == 2:
        message(args[1], terms, found)
    elif args[:1] == ["--pre-push"]:
        pre_push(terms, found)
    elif args[:1] == ["--tree"]:
        tree(terms, found)
    else:
        print(__doc__)
        return 2
    if found:
        print("BLOCKED (public repository): a private name or personal detail, or research\\, is in:")
        for f in found:
            print("  " + f)
        print("Use the fictional names (research\\private-names.json maps them). Nothing was committed or pushed.")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
