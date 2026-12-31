<div align="center">

# MemoryBridge (记忆之桥)

**Switch AI assistants and pick up from the last saved checkpoint.**

[![Download MemoryBridge v0.5.20 for Windows x64](docs/windows-x64.svg)](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/MemoryBridge-v0.5.20-Windows-x64.zip)

[Release notes & checksums](https://github.com/Pluto-Top/MemoryBridge/releases/tag/v0.5.20) · [Changelog](CHANGELOG.md) · [简体中文](README.zh-CN.md) · [Connect an agent](docs/MCP.md) · [Roadmap](#roadmap) · [MIT license](LICENSE)

</div>

MemoryBridge keeps project decisions and progress on your Windows PC. Choose which agents can read or update shared notes. Personal cards live separately. The bridge needs no cloud database or API key. Your AI clients may have their own requirements.

## Try the Windows app

1. [Download the Windows x64 ZIP](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/MemoryBridge-v0.5.20-Windows-x64.zip) (83.8 MiB). The app is unsigned. Compare the ZIP's SHA-256 with [SHA256SUMS.txt](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/SHA256SUMS.txt) before running it.
2. Select **Extract All** and double-click **`记忆之桥.exe`**. Keep the folders together. Python and .NET are included.
3. Use the personal cabinet on its own, or [connect an agent](docs/MCP.md). Review its read and write permissions first. A client may send retrieved text to its model provider.

Moving the extracted folder changes client paths. Removing it leaves your data under `%LOCALAPPDATA%\MemoryBridge`. See [privacy and storage](#security--privacy-model).

## One poster, three agents

![Atlas handoff. Codex saves the layout, Antigravity records a palette, and DeepSeek reads that print size still needs checking.](docs/handoff-en.gif)

The Atlas poster is ready for a color pass. Codex saves the layout milestone. Antigravity reads it and records the new palette. In the animation, DeepSeek reads the handoff note; expand the Windows panel below to see it update the next step to request a print proof. The agents exchange short updates. The artwork stays in the project folder.

<details>
<summary><strong>See the actual Windows panel and replay the example</strong></summary>

![Three states of the Windows sharing panel showing who last saved the Atlas checkpoint, the remaining work and the next step.](docs/windows-en.gif)

The Atlas poster is fictional. This GIF shows the actual v0.5.19 WPF panel in an isolated Windows test build. A local script called the MCP server under three agent IDs. No third-party clients or model accounts were used. The badge 进行中 means “in progress.”

From a source checkout with Python 3.11+, run the [example](examples/handoff.py). It creates its own temporary database and verifies each handoff without opening the desktop app.

```powershell
python -I -B -X utf8 examples\handoff.py
```

</details>

**What survives an interruption?** A saved checkpoint records completed work, open items, unverified results and the next step. A compatible hook can report an interruption. If the client stops without sending an event, the next agent can only recover what was already saved. Call `memory_checkpoint` at milestones and read `memory_projects` → `checkpoints` on the next client.

## Client compatibility

| Client | What we checked on Windows | What triggers an update |
| --- | --- | --- |
| Codex | Prompt and stop handlers tested with sample events | `UserPromptSubmit` can start a task. A matching `Stop` can report the final reply. |
| Antigravity | `PreInvocation` handler tested | The pre-call hook can record a start. Save results explicitly via MCP when available. |
| DeepSeek Harness | Local `dsh` adapter tested with sample input | The integration must pass `prompt` and `answer` events. |
| GitHub Copilot CLI | MCP server handshake checked using the Copilot configuration | The client must call a write tool. |
| Claude Code, Cursor, Gemini CLI, Cline | Desktop presets available. Client sessions unverified. | Configure the client and test `memory_status` before sharing. |

These checks cover the bridge side. Host versions and event support vary. See the [MCP and hook guide](docs/MCP.md) for setup and troubleshooting.

## Personal memory cabinet

![MemoryBridge desktop cabinet with fictional cards](docs/MemoryBridge-UI.png)

Keep private cards separate from the shared stream. Review version history, compare conflicting cards, preview a copy and create an encrypted backup of the cabinet.

## How project progress works

- **Recall** uses local search for short Chinese terms, technical abbreviations and version numbers. Relevant snippets are ranked and deduplicated.
- **Project updates** can replace an earlier progress summary while preserving separate decisions. Automatic recognition depends on the client events and works best with explicit project names and Chinese progress reports.
- **Release notes** can be registered with `release.py --register`. Connected clients can retrieve the summary on their next lookup when local sync is enabled.
- **Review** saved and skipped items in the sharing panel. Pause sharing or change individual permissions at any time.

## Roadmap

Proposed work, subject to testing and feedback. These features are not included in v0.5.20.

- **Client verification** — publish versioned results for complete save, interruption and resume sessions, starting with Codex and Copilot CLI.
- **Bilingual checkpoints** — translate remaining status badges and test more English completion phrases.
- **Portable setup** — test on a second clean Windows machine and improve path repair after moving the app.

[Report a reproducible issue](https://github.com/Pluto-Top/MemoryBridge/issues) with the client version and fictional data. See [SECURITY.md](SECURITY.md) for sensitive reports.

## Build from source

For development on Windows 10/11 x64, install the .NET 10 SDK and Python 3.11+ (3.12 recommended). For the exact portable build, see `BUILD-Portable.md` in the [portable source archive](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/MemoryBridge-v0.5.20-portable-source.zip).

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

Run these checks from the source directory after building. See [Windows CI](.github/workflows/ci.yml) for the full regression list.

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
python -I -B -X utf8 sync\test_review_0520.py
python -I -B -X utf8 sync\test_review_guards.py

# Local cabinet store tests (16 tests)
python -B -m unittest -v cabinet.tests.test_store

# Desktop UI end-to-end verification (91 checks, Windows)
.\verify-ui.ps1
```

## Integration and configuration

[English setup and troubleshooting](docs/MCP.md) · [简体中文](docs/MCP接入说明.md)

| Variable | Description | Default |
| :--- | :--- | :--- |
| `MB_PYTHON` | Path to Python executable | Auto-detected by the desktop app |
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
├── docs/             # MCP guides, diagrams and Windows panel captures
├── examples/         # Reproducible MCP handoff with a temporary database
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
