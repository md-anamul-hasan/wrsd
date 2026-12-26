using Wrsd.Core.Models;
using Wrsd.Core.Scanning;

namespace Wrsd.Core.Diff;

/// <summary>Which part of the registry a snapshot covers, and whether two snapshots can be turned into a script.</summary>
public static class SnapshotScope
{
    public static List<string> GetRoots(RegistrySnapshot snapshot)
    {
        var roots = snapshot.ScopeDescription
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(r => r.Replace('/', '\\').TrimEnd('\\'))
            .ToList();
        return roots.Count > 0 ? roots : RegistryScanner.GetRootPathsForPreset(snapshot.ScopePreset);
    }

    public static bool IsSame(RegistrySnapshot a, RegistrySnapshot b) =>
        new HashSet<string>(GetRoots(a), StringComparer.OrdinalIgnoreCase).SetEquals(GetRoots(b));

    public static bool Covers(List<string> roots, string path) =>
        roots.Any(root =>
            path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (path.Length == root.Length || path[root.Length] == '\\'));

    /// <summary>
    /// Why no undo, redo or remediation script may be made from these two snapshots, or null when it is safe.
    /// Such a script deletes keys, and a key missing from a scan of another scope, computer or account was not added.
    /// </summary>
    public static string? GetScriptBlockReason(RegistrySnapshot baseline, RegistrySnapshot target)
    {
        if (!IsSame(baseline, target))
        {
            return "The two snapshots cover different parts of the registry, so a script could delete keys that were always there. "
                + $"Baseline: {string.Join("; ", GetRoots(baseline))}. Target: {string.Join("; ", GetRoots(target))}. "
                + "Take both snapshots with the same scan preset.";
        }

        if (baseline.CapturedOn is { } a && target.CapturedOn is { } b && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return "The two snapshots were taken on different computers or by different Windows accounts, so a script could delete keys that were always there. "
                + "Take both snapshots on the same computer with the same account.";
        }

        return null;
    }
}
