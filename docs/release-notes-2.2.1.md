## WRSD 2.2.1

**Please update if you use the undo, redo or remediation scripts.** In 2.2.0 and earlier, such a script could delete registry keys that were always there, for example when the two snapshots had different scopes or only one was taken as administrator. In the worst case Windows would not start after importing it. If you still have a `.reg` file made by an older version, do not import it without checking every line that starts with `[-`.

### Fixed
- No script is made from snapshots with different scopes, computers or Windows accounts, and the second scan always uses the scope of the first.
- Keys that a scan could not read are recorded and never deleted. The scan roots themselves are never deleted either.
- The app shows how many keys and values a script deletes before it saves it, and each script starts with that summary.
- Registry names with line breaks can no longer add lines of their own to a script.
- `wrsd-cli` scripts keep non-English names; values of type NONE and unknown types keep their type.
- Snapshots loaded from a file are compared without regard to upper and lower case, as the registry does.
- CSV exports are safe to open in a spreadsheet; importing a snapshot with an existing name works.

Snapshots from older versions still open. They did not record unreadable keys, so take new ones before making a script.

### Files
| File | Purpose |
|---|---|
| `WRSD-Setup-2.2.1.exe` | Installer: the app (self-contained) and `wrsd-cli.exe` (needs the shared .NET 10 runtime) |
| `SHA256SUMS.txt` | Checksum for the file above |

Verify a download: `Get-FileHash .\WRSD-Setup-2.2.1.exe -Algorithm SHA256` and compare with `SHA256SUMS.txt`.

Builds are not code-signed yet, so Windows SmartScreen may warn about an unknown publisher.

Full list of changes: [CHANGELOG.md](https://github.com/md-anamul-hasan/wrsd/blob/main/CHANGELOG.md).
