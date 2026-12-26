using System.Text;
using Wrsd.Core.Diff;
using Wrsd.Core.Models;

namespace Wrsd.Core.Exporters;

/// <summary>A generated .reg script with what it deletes, so the caller can show that before writing it.</summary>
public sealed record RegScript(string Text, IReadOnlyList<string> DeletedKeys, int DeletedValueCount, IReadOnlyList<string> SkippedItems);

public static class RegFileExporter
{
    private const int MaxListedItems = 200;

    /// <inheritdoc cref="BuildUndo"/>
    public static string GenerateUndoReg(SnapshotDiffReport report, bool includeNoise = false) => BuildUndo(report, includeNoise).Text;

    /// <inheritdoc cref="BuildRedo"/>
    public static string GenerateRedoReg(SnapshotDiffReport report, bool includeNoise = false) => BuildRedo(report, includeNoise).Text;

    /// <summary>Script that takes the registry back to the baseline.</summary>
    /// <exception cref="InvalidOperationException">The two snapshots cannot be compared safely.</exception>
    public static RegScript BuildUndo(SnapshotDiffReport report, bool includeNoise = false)
    {
        var body = StartScript(report);
        var diffs = report.Filter(hideNoise: !includeNoise).ToList();

        // 1. Revert keys that were added by installer (delete them), children before parents
        foreach (var key in diffs.Where(k => k.ChangeType == DiffChangeType.Added).OrderByDescending(k => k.KeyPath.Length))
        {
            DeleteKey(body, report.Baseline, key.KeyPath, key.After);
        }

        // 2. Revert modified keys (restore baseline values or delete values added by installer)
        foreach (var key in diffs.Where(k => k.ChangeType == DiffChangeType.Modified))
        {
            if (!body.OpenKey(key.KeyPath)) continue;
            foreach (var v in key.ValueDiffs)
            {
                if (v.ChangeType == DiffChangeType.Added) body.DeleteValue(key.KeyPath, v.ValueName);
                else if (v.Before != null) body.SetValue(key.KeyPath, v.Before);
            }
            body.CloseKey();
        }

        // 3. Revert deleted keys (re-create them and their values from baseline)
        foreach (var key in diffs.Where(k => k.ChangeType == DiffChangeType.Deleted).OrderBy(k => k.KeyPath.Length))
        {
            if (!body.OpenKey(key.KeyPath)) continue;
            if (key.Before != null)
            {
                foreach (var v in key.Before.Values.Values) body.SetValue(key.KeyPath, v);
            }
            body.CloseKey();
        }

        return body.Build("Undo Script", report);
    }

    /// <summary>Script that applies the recorded changes again.</summary>
    /// <exception cref="InvalidOperationException">The two snapshots cannot be compared safely.</exception>
    public static RegScript BuildRedo(SnapshotDiffReport report, bool includeNoise = false)
    {
        var body = StartScript(report);
        var diffs = report.Filter(hideNoise: !includeNoise).ToList();

        // 1. Keys that were added or modified
        foreach (var key in diffs.Where(k => k.ChangeType is DiffChangeType.Added or DiffChangeType.Modified).OrderBy(k => k.KeyPath.Length))
        {
            if (!body.OpenKey(key.KeyPath)) continue;
            if (key.ChangeType == DiffChangeType.Added && key.After != null)
            {
                foreach (var v in key.After.Values.Values) body.SetValue(key.KeyPath, v);
            }
            else if (key.ChangeType == DiffChangeType.Modified)
            {
                foreach (var v in key.ValueDiffs)
                {
                    if (v.ChangeType == DiffChangeType.Deleted) body.DeleteValue(key.KeyPath, v.ValueName);
                    else if (v.After != null) body.SetValue(key.KeyPath, v.After);
                }
            }
            body.CloseKey();
        }

        // 2. Keys that were deleted in target
        foreach (var key in diffs.Where(k => k.ChangeType == DiffChangeType.Deleted).OrderByDescending(k => k.KeyPath.Length))
        {
            DeleteKey(body, report.Target, key.KeyPath, key.Before);
        }

        return body.Build("Redo / Apply Script", report);
    }

    private static ScriptBody StartScript(SnapshotDiffReport report)
    {
        if (SnapshotScope.GetScriptBlockReason(report.Baseline, report.Target) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }
        return new ScriptBody();
    }

    private static void DeleteKey(ScriptBody body, RegistrySnapshot scope, string path, RegistryKeySnapshot? key)
    {
        // A scan root holds more than one program's settings, so remove what was added to it, never the root itself
        if (SnapshotScope.GetRoots(scope).Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            if (key is null || !body.OpenKey(path)) return;
            foreach (var name in key.Values.Keys) body.DeleteValue(path, name);
            body.CloseKey();
            return;
        }

        body.DeleteKey(path);
    }

    /// <summary>
    /// Collects script lines. Key and value names may legally hold line breaks, which would let an installer
    /// smuggle its own lines into the script, so such names are left out and listed instead.
    /// </summary>
    private sealed class ScriptBody
    {
        private readonly StringBuilder _lines = new();
        private readonly List<string> _deletedKeys = new();
        private readonly List<string> _skipped = new();
        private int _deletedValues;

        public bool OpenKey(string path)
        {
            if (HasControlCharacter(path))
            {
                _skipped.Add(path);
                return false;
            }
            _lines.AppendLine($"[{NormalizeToFullRegKey(path)}]");
            return true;
        }

        public void CloseKey() => _lines.AppendLine();

        public void DeleteKey(string path)
        {
            if (HasControlCharacter(path))
            {
                _skipped.Add(path);
                return;
            }
            string fullPath = NormalizeToFullRegKey(path);
            _lines.AppendLine($"[-{fullPath}]");
            _lines.AppendLine();
            _deletedKeys.Add(fullPath);
        }

        public void DeleteValue(string path, string name)
        {
            if (HasControlCharacter(name))
            {
                _skipped.Add($"{path} : {name}");
                return;
            }
            _lines.AppendLine(FormatDeleteValue(name));
            _deletedValues++;
        }

        public void SetValue(string path, RegistryValueSnapshot value)
        {
            if (HasControlCharacter(value.Name) || FormatRegValue(value) is not { } line)
            {
                _skipped.Add($"{path} : {value.Name}");
                return;
            }
            _lines.AppendLine(line);
        }

        public RegScript Build(string title, SnapshotDiffReport report)
        {
            var header = new StringBuilder();
            header.AppendLine("Windows Registry Editor Version 5.00");
            header.AppendLine();
            header.AppendLine($"; WRSD {title} generated at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            header.AppendLine($"; Baseline: {Describe(report.Baseline)}");
            header.AppendLine($"; Target:   {Describe(report.Target)}");
            header.AppendLine($"; This script deletes {_deletedKeys.Count} keys (with everything below them) and {_deletedValues} values.");
            header.AppendLine("; Review every line that starts with [- before importing it.");
            AppendList(header, "Not included because a name or type cannot be written safely; handle these by hand:", _skipped);
            AppendList(header, "Not included because one of the scans could not read them:", report.UncertainKeys);
            header.AppendLine();
            return new RegScript(header.Append(_lines).ToString(), _deletedKeys, _deletedValues, _skipped);
        }

        private static string Describe(RegistrySnapshot snapshot)
        {
            string rights = snapshot.IsElevated switch
            {
                true => "administrator",
                false => "standard user",
                null => "rights not recorded"
            };
            return $"{snapshot.CreatedAt:yyyy-MM-dd HH:mm:ss} | {rights} | {Printable(string.Join("; ", SnapshotScope.GetRoots(snapshot)))}";
        }

        private static void AppendList(StringBuilder header, string title, List<string> items)
        {
            if (items.Count == 0) return;
            header.AppendLine($"; {title}");
            foreach (var item in items.Take(MaxListedItems)) header.AppendLine($";   {Printable(item)}");
            if (items.Count > MaxListedItems) header.AppendLine($";   ... and {items.Count - MaxListedItems} more");
        }
    }

    // U+2028 and U+2029 are line separators that char.IsControl does not cover
    private static bool IsUnsafe(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    private static bool HasControlCharacter(string text) => text.Any(IsUnsafe);

    private static string Printable(string text) =>
        string.Concat(text.Select(c => IsUnsafe(c) ? $"\\u{(int)c:x4}" : c.ToString()));

    private static string NormalizeToFullRegKey(string path)
    {
        if (path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_LOCAL_MACHINE" + path[4..];
        if (path.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_CURRENT_USER" + path[4..];
        if (path.StartsWith("HKCR\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_CLASSES_ROOT" + path[4..];
        if (path.StartsWith("HKU\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_USERS" + path[3..];
        if (path.StartsWith("HKCC\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_CURRENT_CONFIG" + path[4..];

        return path;
    }

    private static string FormatDeleteValue(string name)
    {
        string escapedName = string.IsNullOrEmpty(name) ? "@" : $"\"{EscapeRegString(name)}\"";
        return $"{escapedName}=-";
    }

    /// <summary>The line that restores a value exactly, or null when its type number was not recorded.</summary>
    private static string? FormatRegValue(RegistryValueSnapshot v)
    {
        string namePart = string.IsNullOrEmpty(v.Name) ? "@" : $"\"{EscapeRegString(v.Name)}\"";

        switch (v.Kind)
        {
            case RegistryValueKind.String:
                string strVal = v.RawData.Length > 0 ? Encoding.Unicode.GetString(v.RawData).TrimEnd('\0') : "";
                return HasControlCharacter(strVal)
                    ? $"{namePart}=hex(1):{FormatHexBytes(WithTerminator(v.RawData))}"
                    : $"{namePart}=\"{EscapeRegString(strVal)}\"";

            case RegistryValueKind.DWord:
                uint dword = v.RawData.Length >= 4 ? BitConverter.ToUInt32(v.RawData, 0) : 0;
                return $"{namePart}=dword:{dword:x8}";

            case RegistryValueKind.QWord:
                ulong qword = v.RawData.Length >= 8 ? BitConverter.ToUInt64(v.RawData, 0) : 0;
                byte[] qBytes = BitConverter.GetBytes(qword);
                return $"{namePart}=hex(b):{FormatHexBytes(qBytes)}";

            case RegistryValueKind.ExpandString:
                return $"{namePart}=hex(2):{FormatHexBytes(WithTerminator(v.RawData))}";

            case RegistryValueKind.MultiString:
                return $"{namePart}=hex(7):{FormatHexBytes(v.RawData)}";

            case RegistryValueKind.None:
                return $"{namePart}=hex(0):{FormatHexBytes(v.RawData)}";

            case RegistryValueKind.Unknown:
                return v.RawType is { } type ? $"{namePart}=hex({type:x}):{FormatHexBytes(v.RawData)}" : null;

            case RegistryValueKind.Binary:
            default:
                return $"{namePart}=hex:{FormatHexBytes(v.RawData)}";
        }
    }

    /// <summary>Snapshots hold text without its closing null, which the raw hex form has to include.</summary>
    private static byte[] WithTerminator(byte[] text) =>
        text.Length >= 2 && text[^1] == 0 && text[^2] == 0 ? text : [.. text, 0, 0];

    private static string FormatHexBytes(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        return string.Join(",", bytes.Select(b => $"{b:x2}"));
    }

    private static string EscapeRegString(string input)
    {
        return input.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
