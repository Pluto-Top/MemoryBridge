# Connect a local AI client to MemoryBridge

[Windows download](https://github.com/Pluto-Top/MemoryBridge/releases/tag/v0.5.21) · [Client compatibility](../README.md#client-compatibility) · [中文接入说明](MCP接入说明.md)

The local MCP server gives a client five tools for shared notes and checkpoints. Hooks are a separate option for clients that send prompt or completion events. You can use the personal cabinet without either integration.

## 1. Choose an identity and permissions

Open **Multi-Agent Sharing** in the Windows app. Edit a built-in agent or choose **Add Agent**, select a preset, review its permissions and save. Use a different ID for each client when you want independent permissions.

| Entry | Agent ID |
| --- | --- |
| Built-in identities | `codex`, `antigravity`, `dsh` (DeepSeek Harness) |
| Presets you can add | `copilot`, `claude`, `cursor`, `gemini-cli`, `cline` |
| Other local tools | Register a unique ID such as `reviewer` |

For a reviewer, enable reading only. Allow writing if the client needs to save notes or checkpoints. The `--agent` argument selects a local permission profile. Other software running as the same Windows user may still access local files. A client may send retrieved text to a model provider. Only share text you intend that provider to receive.

## 2. Configure one local stdio server

Use **Copy MCP JSON** in the app to get paths for your installation. Merge the entry into your existing configuration and keep other servers intact. The examples assume you extracted the Windows ZIP to `D:/Apps/MemoryBridge`. Replace that folder with your actual path. For a source checkout, use the full path to a Python 3.11+ interpreter. Keep each command argument separate.

### Codex

For [Codex MCP configuration](https://developers.openai.com/codex/mcp/), use TOML in `%USERPROFILE%\.codex\config.toml`. If the section already exists, edit it in place.

```toml
[mcp_servers.memorybridge]
command = "D:/Apps/MemoryBridge/python/python.exe"
args = ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "codex"]
```

### Copilot CLI and clients that accept mcpServers

Add the `copilot` preset first. [GitHub Copilot CLI](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers) uses `%USERPROFILE%\.copilot\mcp-config.json` for user configuration.

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "copilot"]
    }
  }
}
```

For [Claude Code](https://code.claude.com/docs/en/mcp), [Cursor](https://cursor.com/docs/context/mcp), [Gemini CLI](https://geminicli.com/docs/tools/mcp-server/) or [Cline](https://docs.cline.bot/mcp/configuring-mcp-servers), use the matching preset ID. Check which configuration format your installed client accepts. If the client offers a form, enter the same executable and arguments under **stdio**.

### VS Code

[VS Code workspace configuration](https://code.visualstudio.com/docs/agent-customization/mcp-servers) uses `.vscode/mcp.json` with a `servers` key. Keep machine-specific paths out of commits. For independent permissions, create an agent named `vscode` first.

```json
{
  "servers": {
    "memorybridge": {
      "type": "stdio",
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "vscode"]
    }
  }
}
```

## 3. Verify the connection

Reload the server in the client or restart the client. Ask it to call `memory_status` and report only `agent`, `engine_version`, `can_read` and `can_write`. Confirm the ID and permissions match the desktop app. No new note is needed for this check.

| Tool | Required access | Result |
| --- | --- | --- |
| `memory_status` | Enabled | Agent identity, permissions, activity summary and engine version |
| `memory_search` | Read | Notes matching a query |
| `memory_save` | Write | A short shared note, subject to filtering |
| `memory_checkpoint` | Write | A progress update or completion report for one project |
| `memory_projects` | Read | Project summaries and a separate `checkpoints` array |

Pausing sharing blocks these tools. The `count` field in `memory_projects` counts project summaries. It can be zero while `checkpoints` contains an active task.

## 4. Hand off a task

For an isolated replay, run `python -I -B -X utf8 examples\handoff.py` from the source repository. The [example](../examples/handoff.py) runs temporary copies of the server under three identities. It makes no model calls. The Windows release ZIP does not include the example.

In a connected client, the following tool call writes a real checkpoint. Use a fresh project name if you already have an Atlas project.

```json
{
  "name": "memory_checkpoint",
  "arguments": {
    "project": "Atlas",
    "task": "Design the Atlas poster",
    "done": "Completed the layout",
    "remaining": "Choose a palette",
    "unverified": "Color proof",
    "next_step": "Try indigo and coral",
    "status": "in_progress"
  }
}
```

On the second client, call `memory_projects` with `{}`. Find `atlas` in `checkpoints` and read the summary. Confirm the author and task before continuing. A search by project name alone can miss an active checkpoint. Open **Multi-Agent Sharing** and refresh to see the update in the app.

Save another checkpoint after the next milestone. Preserve the full `task` string. When work is complete, supply a concrete result in `done`, set `status` to `done` and keep any untested claims in `unverified`. Completion converts the checkpoint into a progress note. It does not verify the result.

![Windows test run showing Atlas checkpoints from three local agent IDs](windows-en.gif)

## Optional hooks

MCP tools run when called. Automatic capture depends on events your client actually emits. A sudden shutdown cannot recover unreported edits. Save explicit milestones for important work.

| Handler | Input to the local bridge |
| --- | --- |
| Codex | `codex UserPromptSubmit` with `prompt`, then `codex Stop` with `last_assistant_message`. Provide `hook_event_name` and matching `session_id` and `turn_id`. |
| Antigravity | `antigravity PreInvocation` with `conversationId`, `invocationNum` set to 0 and `lastUserInput`. This event has no final answer. |
| DeepSeek Harness | `dsh prompt` and `dsh answer` with `text` |
| Custom adapter | `agent reviewer prompt` and `agent reviewer answer` with `text` and matching session and turn IDs |

Append the handler arguments after `python -I -B -X utf8 sync/bridge.py`. Pass one JSON object on standard input per invocation. Register custom IDs first. Use the actual Python and script paths for your installation. Review your client's hook permissions and avoid configuring duplicate handlers. See the [event tests](../sync/test_checkpoint.py) for examples.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| No tools listed | Confirm the local client can start Python, the server path still exists and the root key matches the client. A remote-only client cannot directly start this local process. |
| Unknown agent, paused, disabled or read-only | Compare the ID and permissions with the sharing panel. Leave intentional restrictions in place. |
| `task_required` or `task_mismatch` | Read the current checkpoint and confirm which task produced the update. After switching tasks, include its exact full text. Never relabel an old result to force acceptance. |
| `incomplete_completion` | Keep the checkpoint in progress. Put unfinished work in `remaining` or `next_step`. |
| Codex hooks stay silent | Current Codex versions enable hooks by default. Check for `hooks = false` under `[features]` in `%USERPROFILE%\.codex\config.toml` (`codex_hooks` is a deprecated alias). Use [`/hooks`](https://learn.chatgpt.com/docs/hooks) in the CLI to review commands and trust only those you recognize. Cloud-only chats cannot run these local hooks. If a quota error prevents `Stop` from firing, a checkpoint saved earlier with `memory_checkpoint` can help you resume. |
| A note was filtered | Remove private material. Never use credentials or real chat histories as test data. |
