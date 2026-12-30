# Contributing to MemoryBridge

Thank you for your interest in contributing to MemoryBridge!

## Development Setup

1. Install **Windows 10/11 (x64)**, **.NET 10 SDK**, and **Python 3.11+**.
2. Clone the repository and build locally:
   ```powershell
   .\build.ps1
   ```
3. Run the automated test suite before opening a pull request:
   ```powershell
   python -I -B -X utf8 sync\test_bridge.py
   python -B -m unittest -v cabinet.tests.test_store
   .\verify-ui.ps1
   ```
   > Note: `.\verify-ui.ps1` (91 WPF desktop checks) is run locally as a pre-release gate; GitHub Actions Windows CI runs the headless build and the 15 automated Python & storage suites.

## Guidelines

- **Local-first & privacy first**: Never add outbound telemetry, network calls, or hardcoded personal paths/credentials. Keep `sync/bridge.py` within the `local_only` audit hook boundary.
- **Minimal, focused PRs**: Explain the problem, the user-visible change, and what tests you ran.
- **Keep docs & tests in sync**: Update unit tests (and `verify-ui.ps1` / `Checks.cs` for UI changes) when behavior changes.
- **No generated artifacts**: Do not commit `bin/`, `obj/`, `runtime/`, `*.exe`, `*.dll`, `*.sqlite*`, or `.sandbox/`.
