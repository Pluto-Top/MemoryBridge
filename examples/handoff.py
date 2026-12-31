"""Replay the Atlas handoff through three local MCP identities. No model calls."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


def replay(folder):
    # Run a separate copy of the stdio server. Its test database is disposable.
    source = Path(__file__).resolve().parents[1] / "sync"
    for name in ("mcp_server.py", "bridge.py", "rules.py", "core/__init__.py",
                 "core/language_resources.py", "core/secret_patterns.py",
                 "prompts/credentials.json"):
        (folder / name).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source / name, folder / name)
    env = {k: v for k, v in os.environ.items() if not k.startswith(("MB_", "SR_"))}
    env.update(SR_CHECK_ID="a71a500000000001", USERPROFILE=str(folder), HOME=str(folder),
               LOCALAPPDATA=str(folder / "AppData/Local"))

    def call(agent, name, **arguments):
        messages = [
            {"id": 1, "method": "initialize", "params": {
                "protocolVersion": "2024-11-05", "capabilities": {},
                "clientInfo": {"name": "atlas-demo", "version": "1"}}},
            {"method": "notifications/initialized"},
            {"id": 2, "method": "tools/call", "params": {"name": name, "arguments": arguments}},
        ]
        wire = "".join(json.dumps({"jsonrpc": "2.0", **m}) + "\n" for m in messages)
        proc = subprocess.run(
            [sys.executable, "-I", "-B", "-X", "utf8", "mcp_server.py", "--agent", agent],
            cwd=folder, env=env, input=wire, encoding="utf-8", capture_output=True,
            timeout=15, check=True,
        )
        init, reply = map(json.loads, proc.stdout.splitlines())
        if init.get("id") != 1 or reply.get("id") != 2 or "result" not in reply:
            raise RuntimeError("Unexpected MCP response")
        result = reply["result"]
        payload = result["content"][0]["text"]
        if result.get("isError"):
            raise RuntimeError(payload)
        return json.loads(payload)

    def verify(agent, author, expected):
        cards = call(agent, "memory_projects")["checkpoints"]
        if len(cards) != 1 or cards[0]["project"] != "atlas" or cards[0]["who"] != author:
            raise RuntimeError("Unexpected project or author")
        if expected not in cards[0]["summary"]:
            raise RuntimeError("The next step did not survive the handoff")
        print(f"{agent} read {author}'s next step: {expected}")

    task = {"project": "Atlas", "task": "Design the Atlas poster", "status": "in_progress"}
    call("codex", "memory_checkpoint", **task, done="Completed the layout",
         remaining="Choose a palette", unverified="Color proof", next_step="Try indigo and coral")
    verify("antigravity", "Codex", "Try indigo and coral")
    call("antigravity", "memory_checkpoint", **task, done="Completed the layout and palette",
         remaining="Verify print size", unverified="A3 print size", next_step="Check A3 dimensions")
    verify("dsh", "Antigravity", "Check A3 dimensions")
    call("dsh", "memory_checkpoint", **task, done="Reviewed the handoff notes",
         remaining="Verify print size", unverified="A3 print size", next_step="Request a print proof")
    verify("codex", "DeepSeek", "Request a print proof")
    print("Handoff verified. Print size is still unverified.")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="atlas-") as tmp:
        replay(Path(tmp))
