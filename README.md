<div align="center">

# MemoryBridge (记忆之桥)

**A local-first, privacy-guarded desktop memory cabinet & cross-client AI memory bridge for Windows.**

[![Platform](https://img.shields.io/badge/Platform-Windows%20x64-6D28D9?style=flat-square)](#requirements)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)](#requirements)
[![Python](https://img.shields.io/badge/Python-3.11%2B-3776AB?style=flat-square)](#requirements)
[![License: MIT](https://img.shields.io/badge/License-MIT-138457?style=flat-square)](LICENSE)
[![Local First](https://img.shields.io/badge/Privacy-Local--First-0A9278?style=flat-square)](#security--privacy-model)

[English](README.md) · [简体中文](README.zh-CN.md) · [Changelog](CHANGELOG.md) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

</div>

---

![MemoryBridge Desktop UI](docs/MemoryBridge-UI.png)

## Why MemoryBridge?

Switching between multiple AI assistants (such as **Codex**, **Antigravity**, and **DeepSeek**) usually means repeating your design rules, preferences, and project progress over and over—or uploading entire chat logs to third-party cloud memory services.

**MemoryBridge** stores and retrieves information on your Windows device. It has two separate components.

1. **Personal Memory Cabinet (Windows WPF Desktop App)** — A calm, designer-friendly card box to write, confirm, version, compare conflicts, preview/copy safely without mutating originals, and create password-encrypted backups.
2. **Cross-Client Shared Memory Engine (`sync/`)** — An optional local Python service for sharing preferences, decisions and project progress with authorized clients.

> **Before connecting an AI client** — An authorized client receives retrieved text and may send it to its model provider. Review its settings first. Use the personal cabinet on its own to keep cards outside this sharing flow.

> **Standalone by design.** You can use the desktop cabinet completely on its own with zero external AI hooks or companion apps.

---

## Key Features

- **Local processing** — The Python engine uses local files and blocks specific socket operations. Connected clients have their own network and retention policies.
- **Accurate Hybrid Retrieval** — Supports 2-character CJK terms, short technical/design acronyms (`UI`, `PDF`, `300dpi`), version numbers (`0.5.0`), lightweight synonym alignment, IDF-style rarity weighting, recency tie-breaking, weak-hit filtering, and deduplication.
- **Automatic Per-Project Progress Sync** — Detects project progress updates naturally across conversations and overwrites stale progress slots per project without touching separate decision slots (e.g., color palette or typography).
- **Zero-Handoff Changelog Sync** — Reads `CHANGES.md` during `release.py --register` (or `STATUS.md` files configured in `work/MemoryBridge-projects.json`) so other agents immediately see what changed and what passed testing without re-scanning source code.
- **Transparent Decisions & One-Click Recovery** — Inspect why items were saved, updated, or skipped in **Sharing → Auto Decisions**; promote false negatives or forget items cleanly (forgotten previews are redacted automatically). Chat receipt queries return counts and categories only—never raw previews.
- **Mid-Task Checkpoint Relay (`memory_checkpoint`)** — Automatically records active task starts and preserves interrupted progress (`quota_exhausted`, `rate_limit`, `error`, `cancelled`) with safe partial output recovery so another agent can immediately resume from `done / remaining / next_step`.
- **Visual Local Usage & Quotas Card** — Shows 100% real local SQLite size, agent/decision/short-term rule limits, and a 24-hour auto-decision breakdown bar in **Settings** (never scrapes external account billing).
- **Live Bilingual UI (`简体中文 / English`)** — Instant language switching saved locally without translating card contents.
- **Polished Desktop Experience** — Win11 rounded corners, right-click context menus, floating quick-search window (`Ctrl + Shift + K`), one-time onboarding tour, quiet `F1` handbook, clean title bar with **Check Updates** & **Auto-Sync** tucked into **Settings**, and hover-following button rings that never leave sticky focus borders.

---

## Requirements

- **Windows 10 / 11 (x64)**
- **.NET 10 SDK / Desktop Runtime** (for building/running the WPF desktop app & cabinet service)
- **Python 3.11+ (3.12 recommended)** (for the local shared engine and tests)

## Quick Start

```powershell
# 1. Clone the repository
git clone https://github.com/Pluto-Top/MemoryBridge.git
cd MemoryBridge

# 2. Build the cabinet engine and Windows desktop app
.\build.ps1

# 3. Run the desktop app
.\记忆之桥.exe
```

## Verification & Tests

Run the full automated test suite locally (all tests run inside isolated temporary directories and never touch your personal data):

```powershell
# Shared memory engine tests (30 tests)
python -I -B -X utf8 sync\test_bridge.py

# Phase relay & mid-task checkpoint tests (15 + 11 tests)
python -I -B -X utf8 sync\test_phase.py
python -I -B -X utf8 sync\test_checkpoint.py

# MCP server & first-run integration tests (2 + 7 tests)
python -I -B -X utf8 sync\test_mcp.py
python -I -B -X utf8 sync\test_first_run.py

# Version & completion-guard regression suites
python -I -B -X utf8 sync\test_review_0519.py
python -I -B -X utf8 sync\test_review_guards.py

# Local cabinet store tests (16 tests)
python -B -m unittest -v cabinet.tests.test_store

# Desktop UI end-to-end verification (91 checks, Windows)
.\verify-ui.ps1
```

## Optional AI Agent Integration (MCP Server & Hooks)

MemoryBridge works standalone out of the box, and supports **two** zero-dependency ways to connect any AI client:

### Option A — Standard MCP Server (Recommended for Claude Desktop, Cursor, Windsurf, Cline)

Open **MemoryBridge → Sharing → Add Agent**, pick a preset (e.g., `Claude Code`, `Cursor`, `Gemini CLI`, `Cline`), set read/write permissions, and copy the ready-to-paste **MCP JSON config**:

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<path>/sync/mcp_server.py", "--agent", "claude"]
    }
  }
}
```

Exposed local tools (all 5 enforce `local_only`, privacy filters, global pause, and per-agent switches):
- `memory_search` — Find relevant shared notes & latest project progress
- `memory_save` — Explicitly save a concise, non-sensitive note or progress update
- `memory_checkpoint` — Save a mid-task checkpoint (`done`, `remaining`, `unverified`, `next_step`) or explicit completion report
- `memory_projects` — List active projects and their latest synced summaries
- `memory_status` — Inspect agent permissions & 24-hour counts (no raw previews)

Full walkthrough: [docs/MCP接入说明.md](docs/MCP接入说明.md).

### Option B — Generic CLI Hooks

Point compatible local AI clients' pre-invocation / prompt hooks to `sync/bridge.py` using standard JSON stdin/stdout:

```text
python -I -B -X utf8 sync/bridge.py agent <id> <prompt|answer>
```

Supported `<host>` / `<event>` pairs:
- `codex` — `UserPromptSubmit`, `Stop`
- `antigravity` — `PreInvocation`
- `dsh` — `prompt`, `answer`

### Configuration via Environment Variables

No machine-specific paths are hard-coded in the open-source build. Customize locations and display names as needed:

| Variable | Description | Default |
| :--- | :--- | :--- |
| `MB_PYTHON` | Path to Python executable | Auto-detected from `PATH` |
| `MB_HOOK_TOOLS` | Directory containing deployed hook scripts | `%LOCALAPPDATA%\MemoryBridge\Hooks` |
| `MB_PROJECT_ROOT` | Workspace root for local release checks & auto-sync | `%USERPROFILE%\MemoryBridge\workspace` |
| `MB_PILOT_REL` | Relative path (under home) for handoff lookup | `MemoryBridge/workspace` |
| `MB_NAME_CODEX` / `MB_NAME_ANTIGRAVITY` / `MB_NAME_DSH` | Display labels for connected clients | `Codex` / `Antigravity` / `DeepSeek` |

## Security & Privacy Model

- **Storage** — Local files are unencrypted by default. Other processes running as the same Windows user may read them.
- **Filtering** — The engine checks for explicit opt-outs, common credentials and sensitive patterns. Detection has limits. Keep private material out of shared inputs.
- **Local decision history** — Even a skipped message may leave a preview of up to 150 characters. The engine keeps up to 200 decisions and removes entries older than seven days when it opens the database. Clear the decision log separately from saved notes.
- **Two separate stores:** Personal cabinet cards (`%LOCALAPPDATA%\MemoryBridge\Cabinet`) and shared cross-client snippets (`%LOCALAPPDATA%\MemoryBridge\Shared\share.sqlite3`) are isolated. Encrypted backups (`.mbx`) cover the personal cabinet only.
- **Pause and forget** — Pausing stops automatic capture and recall. Forgetting removes the note and redacts its linked preview. Copies already delivered to other clients remain subject to their policies.

See [SECURITY.md](SECURITY.md) for full details and vulnerability reporting.

## Project Structure

```text
MemoryBridge/
├── desktop/          # Windows WPF desktop UI (Cards, Sharing, Settings, Updates, Guide, Tour)
├── cabinet/          # Local cabinet engine (.NET 10) + Python client & store tests
├── sync/             # Local-only cross-client memory engine, rules, deploy & tests
├── docs/             # Architecture specs, design notes, and isolated UI screenshots
├── notices/          # Third-party license notices (Apache-2.0, MIT)
├── .github/          # CI workflow & issue templates
├── build.ps1         # Release build script (cabinet + desktop)
├── verify-ui.ps1     # Automated WPF UI verification runner (91 checks)
└── release.py        # Local release manifest registration & changelog auto-sync
```

## Contributing & License

Contributions are warmly welcome! Please read [CONTRIBUTING.md](CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

Licensed under the [MIT License](LICENSE). Secret-scanning primitives (`sync/core/secret_patterns.py`, `sync/core/language_resources.py`, and `sync/prompts/credentials.json`) are reused under the MIT License from [`scope-recall/scope-recall-hermes`](https://github.com/scope-recall/scope-recall-hermes); see [`sync/LICENSE-ScopeRecall`](sync/LICENSE-ScopeRecall) and [`notices/ThirdParty.txt`](notices/ThirdParty.txt) for full third-party attribution.

## Acknowledgements

Built collaboratively with AI assistants including **Codex**, **Gemini (Antigravity)**, **DeepSeek**, and **GitHub Copilot** — designed, tested, guided, and maintained by the repository owner.
