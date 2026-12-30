# Security Policy

## Security & Privacy Design

MemoryBridge is designed as a **local-first** application:

- **Local processing** — `sync/bridge.py` blocks Python audit events for `socket.connect`, `socket.sendto` and `socket.getaddrinfo` and checks for selected private directory names. These checks do not control the client or other programs running under the same Windows account.
- **Sharing** — Authorized clients can receive shared text through hooks and MCP. Clients may transmit that text to their providers. Grant read and write access only to trusted clients.
- **Filtering and previews** — The engine filters explicit opt-outs and common sensitive patterns. Detection is imperfect. A skipped message may leave a preview of up to 150 characters in local decision history. Up to 200 decisions are retained. Entries older than seven days are pruned on database open. Clear this log separately from saved notes.
- **Two isolated stores:**
  - Personal cabinet: `%LOCALAPPDATA%\MemoryBridge\Cabinet` (supports password-encrypted `.mbx` backups)
  - Shared cross-client stream: `%LOCALAPPDATA%\MemoryBridge\Shared\share.sqlite3`
  Both live in plain local files by default for inspection and offline control; any local process running as the same OS user can read them.
- **Reparse point protection:** Database and handoff reads validate against unexpected symlinks/junctions.

## Reporting a Vulnerability

Please do **not** open a public GitHub issue for security vulnerabilities.
Instead, use **GitHub Security Advisories** ("Report a vulnerability") on the repository once published, including a minimal reproduction using synthetic data only.
