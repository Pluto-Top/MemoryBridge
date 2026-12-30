"""Zero-dependency local MCP Server (JSON-RPC 2.0 over stdio) for MemoryBridge.

Usage:
    python -I -B -X utf8 sync/mcp_server.py [--agent <agent_id>]

Supports standard MCP clients such as Claude Desktop, Cursor, Windsurf, Cline,
and Gemini CLI. Enforces the same local-only boundary, privacy filters, pause
state, and per-agent read/write permissions as the hook engine.
"""
import argparse, json, re, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import bridge as b  # installs local_only audit hook
import rules as R

PROTOCOL_VERSION = "2024-11-05"
SERVER_INFO = {"name": "memorybridge", "version": b.ENGINE_VERSION}

TOOLS = [
    {
        "name": "memory_search",
        "description": "Search local shared memories and project progress relevant to a query.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "query": {"type": "string", "description": "Topic, project name, or question."},
                "limit": {"type": "integer", "minimum": 1, "maximum": 10, "default": 3},
            },
            "required": ["query"],
        },
    },
    {
        "name": "memory_save",
        "description": "Save a concise, non-sensitive decision, preference, or project progress note.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "text": {"type": "string", "description": "Short non-sensitive note (2-600 chars)."},
            },
            "required": ["text"],
        },
    },
    {
        "name": "memory_checkpoint",
        "description": "Save a structured mid-task checkpoint (done, remaining, unverified, next_step) without erasing the original task, so another agent can resume immediately if quota runs out or a session stops abruptly.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "project": {"type": "string", "description": "Project name (2-24 chars)."},
                "task": {"type": "string", "description": "After a task switch, supply the full original task text for the work being reported. Do not guess from the project name or reuse another task to retry a rejected report."},
                "done": {"type": "string", "description": "What has been completed so far (non-sensitive). For status='done', use explicit completion phrasing such as '已完成...' / '...了' / 'completed...'."},
                "remaining": {"type": "string", "description": "What still remains to be done. Omit or leave empty when none (placeholders like '无' or 'none' are treated as empty)."},
                "unverified": {"type": "string", "description": "Items not yet verified or tested. Omit or leave empty when none."},
                "next_step": {"type": "string", "description": "Exact next step for the resuming agent. Omit or leave empty when none."},
                "status": {"type": "string", "enum": ["in_progress", "interrupted", "paused", "done"], "default": "in_progress"},
                "reason": {"type": "string", "enum": ["milestone", "quota_exhausted", "rate_limit", "error", "cancelled", "user_pause", ""], "default": "milestone"},
            },
            "required": ["project", "done"],
        },
    },
    {
        "name": "memory_projects",
        "description": "List active projects, latest synced progress summaries, and any mid-task checkpoints (no private data).",
        "inputSchema": {"type": "object", "properties": {}},
    },
    {
        "name": "memory_status",
        "description": "Return this agent's permissions and 24-hour auto-decision counts (no raw previews).",
        "inputSchema": {"type": "object", "properties": {}},
    },
]


def _text_result(payload, is_error=False):
    text = payload if isinstance(payload, str) else json.dumps(payload, ensure_ascii=False, indent=2)
    return {"content": [{"type": "text", "text": text}], "isError": bool(is_error)}


def _call_tool(agent_id, name, args):
    args = args if isinstance(args, dict) else {}
    with b.database() as db:
        ag = b.get_agent(db, agent_id)
        if not ag:
            return _text_result(f"Unknown agent '{agent_id}'. Add it in MemoryBridge → Sharing → Add Agent.", True)
        if b.pause(db):
            return _text_result("MemoryBridge sharing is currently paused.", True)
        if not ag.get("enabled", True):
            return _text_result(f"Agent '{agent_id}' is disabled in MemoryBridge.", True)

        if name == "memory_status":
            receipt = b.status_receipt(db, agent_id, False)
            return _text_result({
                "agent": agent_id,
                "name": ag.get("name", agent_id),
                "enabled": bool(ag.get("enabled", True)),
                "can_read": bool(ag.get("can_read", True)),
                "can_write": bool(ag.get("can_write", True)),
                "receipt": receipt[0]["note"] if receipt else "",
                "engine_version": b.ENGINE_VERSION,
            })

        if name == "memory_search":
            if not ag.get("can_read", True):
                return _text_result(f"Agent '{agent_id}' does not have read permission.", True)
            query = str(args.get("query", "")).strip()
            if not query or R.blocked(query):
                return _text_result("Query is empty or blocked by privacy rules.", True)
            limit = max(1, min(10, int(args.get("limit", 3) or 3)))
            b.auto_sync_projects(db)
            ctx = b.project_context(db, query)
            rows = ctx if ctx else b.recall(db, query, manual=False, limit=limit, desk=False)
            b.stats(db, agent_id, len(rows), False)
            return _text_result({"query": query, "count": len(rows), "items": rows})

        if name == "memory_save":
            if not ag.get("can_write", True):
                return _text_result(f"Agent '{agent_id}' is read-only.", True)
            text = str(args.get("text", "")).strip()
            if not text or len(text) > 600 or R.blocked(text):
                return _text_result("Note is empty, too long (>600 chars), or blocked by privacy rules.", True)
            ok, state, note_id = b.put_detail(db, agent_id, "用户", text)
            if not ok:
                return _text_result("Note was filtered by safety rules.", True)
            b.log_decision(db, agent_id, False, state, "MCP", text, "通过 MCP 工具写入", 80, note_id, False)
            b.stats(db, agent_id, 0, state in ("saved", "updated"))
            return _text_result({"saved": state in ("saved", "updated"), "state": state})

        if name == "memory_checkpoint":
            if not ag.get("can_write", True):
                return _text_result(f"Agent '{agent_id}' is read-only.", True)
            if not b._auto_sync_enabled(db):
                return _text_result("Auto-sync is disabled in MemoryBridge Settings.", True)
            ok, state = b.save_checkpoint(
                db, agent_id, args.get("project", ""),
                task=str(args.get("task", "")),
                done=str(args.get("done", "")),
                remaining=str(args.get("remaining", "")),
                unverified=str(args.get("unverified", "")),
                next_step=str(args.get("next_step", "")),
                status=str(args.get("status", "in_progress")),
                reason=str(args.get("reason", "milestone")),
                preserve_detail=True,
            )
            if not ok:
                hints = {
                    "no_completion_evidence": "For status='done', describe actual completed results using explicit phrasing such as '已完成...' or '...了' (or 'completed...'). Do not report bare plans or unverified work as done.",
                    "incomplete_completion": "Mixed completed and incomplete/waiting statements cannot mark a task as done. Use status='in_progress' and move unfinished items to 'remaining' or 'next_step'.",
                    "empty_completion": "For status='done', 'done' cannot be empty.",
                    "question_completion": "A question cannot mark a task as done.",
                    "task_required": "After a task switch, include the full original task text for the work being reported.",
                    "task_mismatch": "The provided 'task' does not match the active task. Verify attribution first; never attach old results to a new task.",
                    "invalid_project": "Project name must be 2-24 valid non-sensitive characters.",
                    "stale_turn": "Ignored because a newer turn or completed state already exists.",
                    "stale_base": "Ignored because the project state changed concurrently.",
                    "blocked": "One or more fields failed length (2-1800 chars when non-empty) or safety filtering. Omit empty optional fields instead of passing single-character text.",
                }
                hint = hints.get(state, "Ensure project name is valid and fields satisfy MemoryBridge checks.")
                return _text_result(f"Checkpoint rejected ({state}). {hint}", True)
            b.stats(db, agent_id, 0, True)
            return _text_result({"saved": True, "state": state, "project": b._canonical(str(args.get("project", "")).strip())})

        if name == "memory_projects":
            if not ag.get("can_read", True):
                return _text_result(f"Agent '{agent_id}' does not have read permission.", True)
            b.auto_sync_projects(db)
            cps = b.list_checkpoints(db)
            out = []
            seen = set()
            for r in db.execute(
                "select origin, kind, slot, body, created from notes "
                "where (kind='项目' or slot like 'proj|%' or body like '项目交接｜%' or body like '项目交接|%') "
                "order by created desc, id desc limit 20"
            ):
                body = r["body"]
                if R.blocked(body):
                    continue
                key = r["slot"] or R.fold(body[:40])
                if key in seen:
                    continue
                seen.add(key)
                out.append({"source": b.agent_names(db).get(r["origin"], r["origin"]), "slot": r["slot"], "summary": body})
            return _text_result({"count": len(out), "projects": out, "checkpoints": [
                {"project": c["project"], "who": c["who"], "status": c["status"], "reason": c["reason"], "summary": c["summary"]}
                for c in cps
            ]})

        return _text_result(f"Unknown tool: {name}", True)


def handle_message(agent_id, msg):
    if not isinstance(msg, dict):
        return None
    method = msg.get("method")
    mid = msg.get("id")
    params = msg.get("params") or {}

    if method == "notifications/initialized" or mid is None:
        return None
    if method == "initialize":
        return {
            "jsonrpc": "2.0",
            "id": mid,
            "result": {
                "protocolVersion": PROTOCOL_VERSION,
                "capabilities": {"tools": {}},
                "serverInfo": SERVER_INFO,
            },
        }
    if method == "ping":
        return {"jsonrpc": "2.0", "id": mid, "result": {}}
    if method == "tools/list":
        return {"jsonrpc": "2.0", "id": mid, "result": {"tools": TOOLS}}
    if method == "tools/call":
        try:
            res = _call_tool(agent_id, params.get("name", ""), params.get("arguments") or {})
            return {"jsonrpc": "2.0", "id": mid, "result": res}
        except Exception:
            return {"jsonrpc": "2.0", "id": mid, "result": _text_result("Internal error while accessing local store.", True)}
    return {
        "jsonrpc": "2.0",
        "id": mid,
        "error": {"code": -32601, "message": f"Method not found: {method}"},
    }


def main():
    p = argparse.ArgumentParser(description="MemoryBridge local stdio MCP Server")
    p.add_argument("--agent", default="codex", help="Registered agent ID (default: codex)")
    args = p.parse_args()
    agent_id = args.agent.strip().lower()
    if not re.fullmatch(r"[a-z][a-z0-9_-]{1,23}", agent_id):
        raise SystemExit("Invalid agent ID")

    for line in sys.stdin.buffer:
        line = line.strip()
        if not line:
            continue
        if len(line) > 131072:
            continue
        try:
            msg = json.loads(line.decode("utf-8-sig"))
        except Exception:
            continue
        reply = handle_message(agent_id, msg)
        if reply is not None:
            sys.stdout.write(json.dumps(reply, ensure_ascii=False) + "\n")
            sys.stdout.flush()


if __name__ == "__main__":
    main()
