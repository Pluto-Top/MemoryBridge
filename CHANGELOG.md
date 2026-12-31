# Changelog

All notable changes to MemoryBridge are documented in this file.

## [0.5.21] - 2027-01-01

- Recognize more spoken Chinese task requests and compound instructions for a single project. A bare version number needs a matching local project and working directory.
- Skip ambiguous multi-project requests and keep unrelated progress out of interrupted tasks.
- Clear the interrupted checkpoint after a successful short resume. Keep a newer concurrent task intact.
- Recognize quota interruptions reported through a stop reason alone.
- Support upgrades from the public 0.5.20 engine. Restart connected clients after updating to reload the engine.

## [0.5.20] - 2026-12-31 (Checkpoint Start Recognition & Demo Polish)

### Fixed
- **Compound Task Phrases Inside Single-Project Scope (`_task_project`)**: Chinese prompts mentioning compound design tasks under one explicit project (e.g. `"继续完成松风展板的排版和配色"`, `"继续完成暮云海报的字体与留白调整"`) are no longer dropped as multi-project statements. Multi-project prompts (`"继续做星河纸舟和冬青画册"`, `"顺便调整"`, `"和青杉画册项目"`) remain strictly rejected.
- **Explicit Project Header & English Project Names (`_TASK_HEADER`)**: Prompts starting with `<project>项目：` / `<project>工程：` (including ASCII names such as `"AtlasDemo 项目：请帮我完成海报排版和配色"`) now create active task-start checkpoints and preserve `interrupted` / `quota_exhausted` details when a compatible `Stop` event arrives.

### Added
- Registered the OSS `0.5.19` upgrade fingerprints (`BASE519` / `RULES519`) in `sync/deploy.py` for clean in-app upgrades to `0.5.20`.
- Regression suite `sync/test_review_0520.py` (5 tests covering compound design phrases, English project headers with empty-output `quota_exceeded`, multi-project guardrails, silent quits without `Stop`, and version fingerprints).

### Documentation & Visuals (since v0.5.19)
- Added bilingual Windows quick start, Atlas poster handoff animation, reproducible `examples/handoff.py`, client compatibility matrix, roadmap, and English `docs/MCP.md`.
- Upgraded `docs/windows-zh.gif` and `docs/windows-en.gif` with tight focus framing, indigo step header, active agent card ring, and changed-row highlights.
- Aligned README captions, `Claude Desktop` / `Windsurf` compatibility note, Chinese `Project Structure` tree, and `docs/MCP接入说明.md` concrete Windows paths.

### Known Scope Note
- Automatic `quota_exhausted` interruption capture is verified in isolated bridge simulations and unit tests; it depends on the host client actually emitting a `Stop` hook with an interruption status. Pure cloud ChatGPT tabs do not execute local hooks or stdio MCP servers.

## [0.5.19] - 2026-12-30 (Task Binding, Completion Guards & Done UX)

### Fixed
- **Strict Task Substring Guard (`_is_distinct_specific_task`)**: Two distinct specific task names where one is a substring of the other (e.g. `"封面"` vs `"封面排版"`, `"排版"` vs `"封面排版"`) are no longer treated as the same task on either turn-bound (`turn_key` present) or unbound (`turn_key` absent, with or without `require_task`) updates.
- **Mixed Completed + Incomplete Clause Rejection (`_is_valid_done_claim`)**: Rejects `status="done"` reports that mix affirmative completion phrasing with incomplete, negated, or waiting clauses in Chinese or English (e.g. `"已完成标题，尚未完成配色"`, `"Fixed header, not done with footer"`, `"Completed draft, pending review"`), returning `incomplete_completion` without clearing the active checkpoint. Unverified remarks (e.g. `"样张尚未验证"`) remain allowed.
- **Optional Field Placeholders**: Normalizes placeholders (`"无"`, `"暂无"`, `"none"`, `"N/A"`, `"-"`) in `remaining`, `unverified`, and `next_step` to empty strings so legitimate completions are not rejected as `blocked` by minimum-length rules, while still blocking embedded opt-outs and preserving existing `remaining` on `in_progress` updates.
- **Clearer MCP Error Guidance**: `sync/mcp_server.py` returns specific hints for `no_completion_evidence`, `incomplete_completion`, `task_required`, `task_mismatch`, and `blocked`.

### Added
- Delegation attribution tracking (`delegation_log`), post-switch `require_task` enforcement, cross-host progress owner preservation (`task_host`), and 5-column `phase_turns` downgrade compatibility (`phase_turn_meta`).
- Standalone regression suites: `sync/test_review_059.py` through `sync/test_review_0519.py` and `sync/test_review_guards.py`, all wired into GitHub Actions CI.
- Public docs updated to match all 5 MCP tools and current test counts; removed stale legacy screenshots and obsolete `prototype/`-based read-only adapter doc.

## [0.5.5] - 2026-12-30 (Multi-Agent Checkpoints & Better Recall)

### Added
- **Mid-Task Checkpoint Relay (`checkpoints` table)**: automatically captures active task starts, preserves interrupted context (`quota_exhausted`, `rate_limit`, `error`, `cancelled`) with safe partial output recovery, and exposes a clean **Mid-Task Checkpoints** card in **Multi-Agent Sharing** with **Mark Done** and **Dismiss** controls.
- **MCP Tool `memory_checkpoint`** (plus CLI `bridge.py checkpoint <agent_id>`) so any connected AI client can save `done`, `remaining`, and `next_step` incrementally.
- **Visual Local Capacity & Usage Card** in **Settings** (real SQLite size, agent/decision/mood rule limits, and 24h auto-decision breakdown bar).
- **Enhanced Auto-Progress Capture**: Markdown section parsing (`## Done`, `## Remaining`, `## Next`), per-clause safety filtering, and stale-turn overwrite protection.
- **Long-Query Domain Tokenization & Stale-Query Noise Filter** in `sync/rules.py` and `sync/bridge.py`.
- Dedicated regression suites: `sync/test_phase.py` (15), `sync/test_checkpoint.py` (6), `sync/test_first_run.py` (7), plus new tests in `sync/test_bridge.py` (30) and `sync/test_mcp.py` (2).

### Changed
- Renamed "Three-Client Sharing" labels across the desktop UI to **Multi-Agent Sharing**.
- Verified **GitHub Copilot** local MCP integration end-to-end.
- Added CRLF/LF normalization when verifying Python hook adapters on Windows.
- Updated GitHub Actions CI to run all 6 automated Python & storage test suites.

### Verified
- Shared engine: **30 / 30** · Phase relay: **15 / 15** · Checkpoints: **6 / 6** · MCP: **2 / 2** · First-run: **7 / 7** · Cabinet store: **16 / 16** · Desktop UI: **91 / 91** (**167 total checks passed**)

## [0.5.1] - 2026-12-29 (MCP Server & Dynamic Agents)

### Added
- Zero-dependency local **MCP Server** (`sync/mcp_server.py`, JSON-RPC 2.0 over stdio) exposing `memory_search`, `memory_save`, `memory_projects`, and `memory_status`.
- **Dynamic AI Agent Registry** with presets (`Claude Code`, `Cursor`, `Gemini CLI`, `Cline`), independent enable/disable & read/write switches, and one-click Hook command + MCP JSON copy.
- Updated 5-step onboarding tour, `F1` handbook, dedicated [docs/MCP接入说明.md](docs/MCP接入说明.md), and MCP unit tests (`sync/test_mcp.py`) in CI.

## [0.5.0] - 2026-12-29 (Open-Source Release)

### Added
- Standalone open-source packaging decoupled from machine-specific paths and optional companion workspaces.
- Environment variable configuration (`MB_PYTHON`, `MB_HOOK_TOOLS`, `MB_PROJECT_ROOT`, `MB_PILOT_REL`, `MB_NAME_*`).
- Automatic Python interpreter discovery (`PATH` + standard install locations).
- Bilingual documentation (`README.md` and `README.zh-CN.md`), MIT `LICENSE`, `SECURITY.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, GitHub Actions CI, and issue templates.

### Changed
- **Shared Engine (`sync/`)**: Hybrid retrieval with 2-character CJK term support, acronyms, versions, lightweight synonym alignment, IDF-style weighting, and noise filtering.
- **Auto-Sync**: Per-project progress overwrite slots and automatic `CHANGES.md` summary sync on `release.py --register` without manual handoffs.
- **Desktop UI (`desktop/`)**: Moved **Check Updates** and **Auto-Sync** into the dedicated **Settings** page; cleaned up the title bar; replaced sticky keyboard focus rings on action buttons with smooth hover-following outlines while keeping persistent selection borders on cards.

### Verified
- Shared memory engine: **26 / 26** passed
- Local cabinet store: **16 / 16** passed
- Desktop UI verification: **80 / 80** passed
