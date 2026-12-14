"""PreToolUse guard for cloud sessions, run through scripts/guard-auto-pipeline.sh.

Always (cloud): no merge or auto-merge, no push to main, no force-push or remote branch delete.
During an auto-pipeline run (a claim file exists, written only by scripts/auto-pipeline-claim.sh):
no other branch, no other PR, no second claim, no tampering with the claim or the guards.

Reads the hook's tool-call JSON on stdin. Exit 2 blocks the call; stderr tells the agent why.
It matches command text, so it is a guardrail, not a proof; branch protection on main is the backstop.
"""

from __future__ import annotations

import json
import os
import re
import shlex
import subprocess
import sys

PROTECTED_BRANCHES = {"main", "master"}
OPERATORS = {"&&", "||", ";", "|", "&", "\n", "(", ")", "|&", ";;"}
WRAPPERS = {"rtk", "env", "command", "sudo", "nohup", "exec", "time"}
GUARD_FILES = ("guard-auto-pipeline", "guard_auto_pipeline", "guard-no-claude-push", "auto-pipeline-claim.sh")
CLAIM_NAME = "auto-pipeline-claim"


class Blocked(Exception):
    pass


def block(reason: str) -> None:
    raise Blocked(reason)


# ---------- state ----------

def git_out(*args: str) -> str:
    try:
        return subprocess.run(["git", *args], capture_output=True, text=True, timeout=5).stdout.strip()
    except Exception:
        return ""


def claim_path() -> str:
    override = os.environ.get("AUTO_PIPELINE_CLAIM_FILE")
    if override:
        return override
    git_dir = git_out("rev-parse", "--git-dir") or ".git"
    return os.path.join(git_dir, CLAIM_NAME)


def read_claim() -> dict | None:
    path = claim_path()
    if not os.path.exists(path):
        return None
    claim = {}
    with open(path, encoding="utf-8") as f:
        for line in f:
            if "=" in line:
                key, value = line.strip().split("=", 1)
                claim[key] = value
    return claim


def current_branch() -> str:
    return os.environ.get("AUTO_PIPELINE_CURRENT_BRANCH") or git_out("branch", "--show-current")


# ---------- parsing ----------

# A quoted string or escaped character (kept), or a redirection with its target (dropped): 2>&1, >f, &>f, 2>/dev/null.
# Here-docs (<<) and process substitutions, whose content is a command, are left in place.
REDIRECTION = re.compile(
    r"""('[^']*'|"(?:\\.|[^"\\])*"|\\.)"""
    r"""|(?:(?<![^\s;&|()])\d+)?(?:&>>?|>>?[&|]?|(?<!<)<(?!<)[&>]?)[ \t]*"""
    r"""(?:'[^']*'|"(?:\\.|[^"\\])*"|\\.|[^\s;&|()<>'"`\\])+""",
    re.S,
)


def drop_redirections(command: str) -> str:
    return REDIRECTION.sub(lambda m: m.group(1) or " ", command)


def tokenize(command: str) -> list[str]:
    try:
        lexer = shlex.shlex(command, posix=True, punctuation_chars=";&|()")
        lexer.whitespace_split = True
        lexer.commenters = ""
        return list(lexer)
    except ValueError:
        return command.split()


def segments(command: str) -> list[list[str]]:
    out: list[list[str]] = []
    current: list[str] = []
    for token in tokenize(drop_redirections(command).replace("\n", " ; ")):
        if token in OPERATORS or set(token) <= set(";&|()"):
            if current:
                out.append(current)
            current = []
        else:
            current.append(token)
    if current:
        out.append(current)
    return out


def strip_prefix(seg: list[str]) -> list[str]:
    i = 0
    while i < len(seg):
        tok = seg[i]
        if re.match(r"^[A-Za-z_][A-Za-z0-9_]*=", tok) or tok in WRAPPERS:
            i += 1
        elif tok == "timeout" and i + 1 < len(seg):
            i += 2
        else:
            break
    return seg[i:]


def git_subcommand(seg: list[str]) -> tuple[str, list[str]] | None:
    """For `git [-C dir] [-c k=v] <sub> args...` return (sub, args)."""
    if not seg or os.path.basename(seg[0]) not in ("git", "git.exe"):
        return None
    i = 1
    while i < len(seg) and seg[i].startswith("-"):
        i += 2 if seg[i] in ("-C", "-c", "--git-dir", "--work-tree") else 1
    if i >= len(seg):
        return None
    return seg[i], seg[i + 1:]


def positional(args: list[str], takes_value: set[str]) -> list[str]:
    out, skip = [], False
    for tok in args:
        if skip:
            skip = False
            continue
        if tok == "--":
            break
        if tok.startswith("-"):
            if tok in takes_value:
                skip = True
            continue
        out.append(tok)
    return out


def short_flags(args: list[str]) -> str:
    return "".join(t[1:] for t in args if t.startswith("-") and not t.startswith("--"))


def branch_name(ref: str) -> str:
    for prefix in ("refs/heads/", "refs/remotes/origin/", "origin/"):
        if ref.startswith(prefix):
            return ref[len(prefix):]
    return ref


# ---------- rules ----------

def check_push(args: list[str], claim: dict | None) -> None:
    longs = [a.split("=", 1)[0] for a in args if a.startswith("--")]
    forbidden = {"--force", "--force-with-lease", "--force-if-includes", "--mirror", "--delete", "--all", "--prune"}
    if forbidden & set(longs) or re.search(r"[fd]", short_flags(args)):
        block("force-push, --mirror, --all, --prune and branch deletes are not allowed in cloud sessions.")
    pos = positional(args, {"--repo", "-o", "--push-option", "--receive-pack", "--exec"})
    refspecs = pos[1:]
    if pos and pos[0] != "origin":
        block("push only to origin.")
    on_branch = current_branch()
    targets = []
    for spec in refspecs:
        if spec.startswith("+") or spec.startswith(":"):
            block("force (+) and delete (:) refspecs are not allowed in cloud sessions.")
        dst = spec.split(":", 1)[1] if ":" in spec else spec
        targets.append(on_branch if dst == "HEAD" else branch_name(dst))
    if not refspecs:
        targets.append(on_branch)
    for target in targets:
        if target in PROTECTED_BRANCHES:
            block(f"pushing to {target} is not allowed; work lands on main only through a reviewed PR.")
    if claim:
        allowed = claim.get("branch")
        if any(t != allowed for t in targets):
            block(f"this auto-pipeline run owns {allowed} only; push nothing else.")


def check_git(sub: str, args: list[str], claim: dict | None) -> None:
    if sub == "push":
        check_push(args, claim)
        return
    if sub == "merge" and claim:
        pos = positional(args, {"-m", "-s", "-X", "-F"})
        if any(branch_name(p) != claim.get("branch") for p in pos):
            block("this auto-pipeline run may only merge its own branch's upstream.")
    if not claim:
        return
    owned = claim.get("branch")
    if sub in ("checkout", "switch"):
        if "--" in args:
            return  # restoring files, not switching branches
        pos = positional(args, {"--conflict", "-U"})
        for p in pos:
            if p == "." or branch_name(p) == owned:
                continue
            block(f"this auto-pipeline run owns {owned}; do not switch to or create another branch ({p}).")
    elif sub == "branch":
        longs = {a.split("=", 1)[0] for a in args if a.startswith("--")}
        if {"--delete", "--move", "--copy", "--force", "--set-upstream-to", "-u"} & longs or re.search(
            r"[dDmMcCfu]", short_flags(args)
        ):
            block("deleting, renaming, copying or re-pointing branches is not allowed during an auto-pipeline run.")
    elif sub == "worktree":
        block("git worktree is not allowed during an auto-pipeline run.")
    elif sub in ("update-ref", "symbolic-ref") or (sub == "reset" and "--hard" in args):
        block(f"git {sub}{' --hard' if sub == 'reset' else ''} is not allowed during an auto-pipeline run.")


def check_gh(seg: list[str], text: str, claim: dict | None) -> None:
    if len(seg) < 2:
        return
    group = seg[1]
    if group == "api":
        if re.search(r"/merge\b|mergePullRequest|AutoMerge|auto[-_]?merge", text, re.I):
            block("merging or enabling auto-merge is not allowed in cloud sessions.")
        if "pipeline:running" in text:
            block("only scripts/auto-pipeline-claim.sh sets pipeline:running.")
        if claim and re.search(r"/pulls?/(\d+)|/issues/(\d+)", text):
            nums = {a or b for a, b in re.findall(r"/pulls?/(\d+)|/issues/(\d+)", text)}
            if nums - {claim.get("pr")}:
                block(f"this auto-pipeline run owns PR #{claim.get('pr')} only.")
        return
    if group != "pr" or len(seg) < 3:
        return
    action, args = seg[2], seg[3:]
    if action == "merge":
        block("merging or enabling auto-merge is not allowed in cloud sessions.")
    if action == "edit":
        for i, tok in enumerate(args):
            if tok.startswith("--add-label"):
                value = tok.split("=", 1)[1] if "=" in tok else (args[i + 1] if i + 1 < len(args) else "")
                if "pipeline:running" in value:
                    block("only scripts/auto-pipeline-claim.sh sets pipeline:running.")
    if claim and action in ("edit", "ready", "comment", "close", "reopen", "review", "checkout"):
        if action == "checkout":
            block("use the claimed branch; gh pr checkout is not allowed during an auto-pipeline run.")
        pos = positional(args, {"-b", "--body", "-F", "--body-file", "-t", "--title", "-B", "--base",
                                "--add-label", "--remove-label", "--add-reviewer", "--remove-reviewer",
                                "--add-assignee", "--remove-assignee", "--milestone", "-R", "--repo",
                                "--add-project", "--remove-project", "-m", "--comment"})
        selectors = []
        for p in pos:
            m = re.search(r"/pull/(\d+)", p)
            selectors.append(m.group(1) if m else p.lstrip("#"))
        if not selectors and current_branch() != claim.get("branch"):
            block(f"this auto-pipeline run owns PR #{claim.get('pr')}; name it explicitly.")
        for s in selectors:
            if s not in (claim.get("pr"), claim.get("branch")):
                block(f"this auto-pipeline run owns PR #{claim.get('pr')} only (got {s}).")


def check_command(command: str, claim: dict | None, depth: int = 0) -> None:
    if claim:
        for word in re.findall(r"[\w./-]*(?:auto-pipeline-claim|guard-auto-pipeline|guard_auto_pipeline|guard-no-claude-push)[\w./-]*", command):
            if word.endswith("scripts/auto-pipeline-claim.sh") or word == "auto-pipeline-claim.sh":
                continue
            block("the claim file and the guard scripts are off limits during an auto-pipeline run.")
    for seg in segments(command):
        seg = strip_prefix(seg)
        if not seg:
            continue
        name = os.path.basename(seg[0])
        if name in ("bash", "sh", "zsh") and "-c" in seg and depth < 3:
            idx = seg.index("-c")
            if idx + 1 < len(seg):
                check_command(seg[idx + 1], claim, depth + 1)
            continue
        git = git_subcommand(seg)
        if git:
            check_git(git[0], git[1], claim)
        elif name in ("gh", "gh.exe"):
            check_gh(seg, " ".join(seg), claim)


def check_file_tool(tool_input: dict, claim: dict | None) -> None:
    if not claim:
        return
    path = str(tool_input.get("file_path") or tool_input.get("notebook_path") or "").replace("\\", "/")
    if CLAIM_NAME in path or any(g in path for g in GUARD_FILES) or path.endswith(".claude/settings.json"):
        block("the claim file, the guard scripts and .claude/settings.json are off limits during an auto-pipeline run.")


def main() -> int:
    try:
        data = json.load(sys.stdin)
    except Exception:
        return 0
    tool = data.get("tool_name", "")
    tool_input = data.get("tool_input") or {}
    claim = read_claim()
    try:
        if tool.startswith("mcp__") and re.search(r"merge", tool, re.I):
            block("merging or enabling auto-merge is not allowed in cloud sessions.")
        if tool == "Bash":
            check_command(str(tool_input.get("command", "")), claim)
        elif tool in ("Edit", "Write", "MultiEdit", "NotebookEdit"):
            check_file_tool(tool_input, claim)
    except Blocked as exc:
        print(f"Blocked by scripts/guard_auto_pipeline.py: {exc}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
