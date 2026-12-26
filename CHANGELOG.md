# Changelog

All notable changes to WRSD. Versioning follows [Semantic Versioning](https://semver.org/); the version lives in `Directory.Build.props`.

## [2.2.1] - Unreleased

### Security
- **Undo, redo and remediation scripts could delete registry keys that were always there.** Any key missing from the first snapshot counted as added. Now: no script is made from snapshots with different scopes, computers or accounts; keys a scan could not read are recorded and left out; a scan root itself is never deleted. Do not import scripts made by 2.2.0 or earlier without checking every `[-` line.
- Key, value names and texts with line breaks can no longer add lines of their own to a script. They are left out and listed at the top.
- CSV export neutralises values that spreadsheets would run as formulas.

### Changed
- The second scan always uses the scope of the baseline, whatever the scope box says.
- Before saving a script the app shows how many keys and values it deletes. Each script starts with the same summary, both scopes and whether each scan ran as administrator.
- The vault shows the real scope of each snapshot. `wrsd-cli diff` returns 2 when a requested script was refused.

### Fixed
- Snapshots loaded from a file were compared case-sensitively, so a key whose name changed case looked deleted and added.
- `wrsd-cli` writes `.reg` files as UTF-16, so names with non-English letters survive the import.
- Values of type NONE and of unknown types are restored with their own type; expandable strings are restored with their closing null.
- Importing a snapshot whose name already exists in the vault no longer fails.

## [2.2.0] - 2026-11-19

### Changed
- New look: Technical Glassmorphism v1.0, the design system of mdanamulhasan.com. Slate canvas, Precision Cobalt accent with PLM teal highlights in dark mode, hairline borders, crisp 6/10/14 px corners, restrained shadows.

## [2.1.0] - 2026-10-22

First open-source release (MIT). Earlier builds were a paid product; this release removes licensing entirely, so every feature is free.

### Added
- Registry snapshots with five scan presets, a vault, and an O(N) diff engine with side-by-side value inspection.
- Noise suppression for Windows telemetry, search indexer and certificate churn.
- Threat Hunter with MITRE ATT&CK mapping and remediation `.reg` scripts.
- Undo / redo `.reg`, CSV, HTML and JSON exports for SIEM tools.
- `wrsd-cli` for scripted snapshots and diffs.
- Light and dark themes; self-contained installer.

### Removed
- Licence-key activation, the licence dialog, evaluation limits and the licence-server connection. Everything is unlocked.
