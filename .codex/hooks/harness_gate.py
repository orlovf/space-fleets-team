"""Record and check verification for the current Git worktree state."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

PATHSPEC = ("--", ".", ":(exclude).memory-bank", ":(exclude)swarm-report")


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root, stderr=subprocess.PIPE)


def fingerprint(root):
    digest = hashlib.sha256()
    for args in (("rev-parse", "--verify", "--quiet", "HEAD"),
                 ("diff", "--cached"), ("diff",)):
        try:
            data = git(root, *args) if args[0] == "rev-parse" else git(
                root, *args, "--no-ext-diff", "--no-textconv", "--binary", *PATHSPEC
            )
        except subprocess.CalledProcessError as exc:
            if args[0] != "rev-parse" or exc.returncode != 1:
                raise
            data = b""
        digest.update(hashlib.sha256(data).digest())
    names = git(root, "ls-files", "--others", "--exclude-standard", "-z", *PATHSPEC)
    for name in sorted(filter(None, names.split(b"\0"))):
        path = root / os.fsdecode(name)
        digest.update(hashlib.sha256(name).digest())
        if path.is_symlink():
            digest.update(hashlib.sha256(os.fsencode(os.readlink(path))).digest())
        else:
            with path.open("rb") as stream:
                digest.update(hashlib.file_digest(stream, "sha256").digest())
    return digest.hexdigest()


def verification_commands(root):
    config = root / ".codex" / "verify.json"
    if config.is_file():
        commands = json.loads(config.read_text(encoding="utf-8-sig"))["commands"]
        if not isinstance(commands, list) or not all(
            isinstance(command, list) and command
            and all(isinstance(arg, str) and arg for arg in command)
            for command in commands
        ):
            raise ValueError("verify.json commands must be a list of nonempty argument arrays")
        return commands
    commands = []
    if (root / "pubspec.yaml").is_file() and (root / "test").is_dir():
        commands.append(["flutter", "test", "--no-pub"])
    package = root / "package.json"
    if package.is_file():
        scripts = json.loads(package.read_text(encoding="utf-8-sig")).get("scripts", {})
        if scripts.get("test"):
            commands.append(["npm", "test"])
    if (root / "go.mod").is_file():
        commands.append(["go", "test", "./..."])
    pyproject = root / "pyproject.toml"
    if any((root / name).is_file() for name in ("pytest.ini", ".pytest.ini", "pytest.toml", ".pytest.toml")) or (
        pyproject.is_file() and any(
            line.strip() in {"[tool.pytest.ini_options]", "[tool.pytest]"}
            for line in pyproject.read_text(encoding="utf-8").splitlines()
        )
    ):
        commands.append([sys.executable, "-m", "pytest"])
    return commands


def state_path(root, key):
    scope = os.path.normcase(str(root))
    name = hashlib.sha256((scope + "\0" + key).encode()).hexdigest()
    return Path(tempfile.gettempdir()) / f"codex-harness-{name}.state"


def write_state(path, data):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False, mode="w") as stream:
        pending = Path(stream.name)
        stream.write(data)
    try:
        pending.replace(path)
    finally:
        pending.unlink(missing_ok=True)


def verify(root):
    stamp = state_path(root, "verification")
    stamp.unlink(missing_ok=True)
    before = fingerprint(root)
    project_commands = verification_commands(root)
    checks = [
        ["git", "diff", "--check", *PATHSPEC],
        ["git", "diff", "--cached", "--check", *PATHSPEC],
        *project_commands,
    ]
    for command in checks:
        print(f"Running: {json.dumps(command, ensure_ascii=False)}", flush=True)
        executable = shutil.which(command[0])
        if executable is None:
            raise ValueError(f"Command not found: {command[0]}")
        if subprocess.run([executable, *command[1:]], cwd=root, timeout=600).returncode:
            raise ValueError("Verification failed; evidence was not recorded.")
    if fingerprint(root) != before:
        raise ValueError("The Git worktree changed during verification. Review changes and rerun.")
    write_state(stamp, before)
    print("Verification recorded for this Git worktree.")
    if not project_commands:
        print("No project tests were detected or configured. Only Git whitespace checks ran.")


def hook(root, event):
    session = event.get("session_id")
    turn = event.get("turn_id")
    if not session or not turn:
        return {}
    baseline = state_path(root, f"turn:{session}:{turn}")
    if event["hook_event_name"] == "UserPromptSubmit":
        write_state(baseline, fingerprint(root))
        return {}
    if event["hook_event_name"] != "Stop" or not baseline.is_file():
        return {}
    start = baseline.read_text()
    baseline.unlink(missing_ok=True)
    if event.get("stop_hook_active"):
        return {}
    current = fingerprint(root)
    stamp = state_path(root, "verification")
    if current == start or (stamp.is_file() and stamp.read_text() == current):
        return {}
    return {
        "decision": "block",
        "reason": (
            "The Git worktree changed and the current state has no recorded verification. "
            "From the repository root run python .codex/hooks/harness_gate.py verify "
            "(python3 on Unix). Report the actual checks and any failures or blockers."
        ),
    }


def main():
    is_verify = sys.argv[1:] == ["verify"]
    local_root = Path(__file__).resolve().parents[2]
    try:
        root = Path(os.fsdecode(git(local_root, "rev-parse", "--show-toplevel").rstrip(b"\r\n")))
        if root.resolve() != local_root:
            raise ValueError("Install the harness at the Git worktree root.")
        if is_verify:
            verify(root)
        else:
            print(json.dumps(hook(root, json.load(sys.stdin))))
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as exc:
        if is_verify:
            print(f"Verification error: {exc}", file=sys.stderr)
            return 1
        print(json.dumps({"systemMessage": f"Codex harness gate could not check verification: {exc}"}))
    return 0


if __name__ == "__main__":
    sys.exit(main())
