using System.Diagnostics;
using Wrsd.Core.Models;
using Wrsd.Core.Noise;
using Wrsd.Core.Triage;

namespace Wrsd.Core.Diff;

public static class SnapshotDiffEngine
{
    public static SnapshotDiffReport Compare(RegistrySnapshot baseline, RegistrySnapshot target)
    {
        var sw = Stopwatch.StartNew();
        var keyDiffs = new List<KeyDiff>();

        var baselineView = new SnapshotView(baseline);
        var targetView = new SnapshotView(target);
        var uncertainKeys = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        var allKeyPaths = new HashSet<string>(baselineView.Keys.Keys, StringComparer.OrdinalIgnoreCase);
        allKeyPaths.UnionWith(targetView.Keys.Keys);

        // Outside the shared scope a key is missing from one snapshot because nobody looked, not because it changed
        if (!SnapshotScope.IsSame(baseline, target))
        {
            var baselineRoots = SnapshotScope.GetRoots(baseline);
            var targetRoots = SnapshotScope.GetRoots(target);
            allKeyPaths.RemoveWhere(p => !SnapshotScope.Covers(baselineRoots, p) || !SnapshotScope.Covers(targetRoots, p));
        }

        foreach (var path in allKeyPaths)
        {
            bool inBaseline = baselineView.Keys.TryGetValue(path, out var baseKey);
            bool inTarget = targetView.Keys.TryGetValue(path, out var targetKey);

            if (inBaseline != inTarget && (inBaseline ? targetView : baselineView).FindUnreadableAncestor(path) is { } unreadable)
            {
                uncertainKeys.Add(unreadable);
                continue;
            }

            if (inBaseline && !inTarget)
            {
                // Key was deleted
                var valueDiffs = new List<ValueDiff>();
                if (baseKey != null)
                {
                    foreach (var v in baseKey.Values.Values)
                    {
                        valueDiffs.Add(new ValueDiff
                        {
                            KeyPath = path,
                            ValueName = v.Name,
                            ChangeType = DiffChangeType.Deleted,
                            Before = v,
                            After = null
                        });
                    }
                }

                var (isRisk, category) = PersistenceClassifier.CheckPersistenceRisk(path);
                keyDiffs.Add(new KeyDiff
                {
                    KeyPath = path,
                    ChangeType = DiffChangeType.Deleted,
                    Before = baseKey,
                    After = null,
                    ValueDiffs = valueDiffs,
                    IsNoise = NoiseClassifier.IsNoise(path),
                    IsPersistenceRisk = isRisk,
                    RiskCategory = category
                });
            }
            else if (!inBaseline && inTarget)
            {
                // Key was added
                var valueDiffs = new List<ValueDiff>();
                if (targetKey != null)
                {
                    foreach (var v in targetKey.Values.Values)
                    {
                        valueDiffs.Add(new ValueDiff
                        {
                            KeyPath = path,
                            ValueName = v.Name,
                            ChangeType = DiffChangeType.Added,
                            Before = null,
                            After = v
                        });
                    }
                }

                var (isRisk, category) = PersistenceClassifier.CheckPersistenceRisk(path);
                keyDiffs.Add(new KeyDiff
                {
                    KeyPath = path,
                    ChangeType = DiffChangeType.Added,
                    Before = null,
                    After = targetKey,
                    ValueDiffs = valueDiffs,
                    IsNoise = NoiseClassifier.IsNoise(path),
                    IsPersistenceRisk = isRisk,
                    RiskCategory = category
                });
            }
            else if (inBaseline && inTarget && baseKey != null && targetKey != null)
            {
                // Key exists in both - compare values and structure
                var valueDiffs = CompareValues(path, baseKey, targetKey);

                // Subkeys comparison
                bool subkeysChanged = !baselineView.IsUnreadable(path) && !targetView.IsUnreadable(path) && !baseKey.SubKeyNames.OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .SequenceEqual(targetKey.SubKeyNames.OrderBy(s => s, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

                if (valueDiffs.Count > 0 || subkeysChanged)
                {
                    var (isRisk, category) = PersistenceClassifier.CheckPersistenceRisk(path);
                    keyDiffs.Add(new KeyDiff
                    {
                        KeyPath = path,
                        ChangeType = DiffChangeType.Modified,
                        Before = baseKey,
                        After = targetKey,
                        ValueDiffs = valueDiffs,
                        IsNoise = NoiseClassifier.IsNoise(path),
                        IsPersistenceRisk = isRisk,
                        RiskCategory = category
                    });
                }
            }
        }

        sw.Stop();

        return new SnapshotDiffReport
        {
            Baseline = baseline,
            Target = target,
            CalculationTime = sw.Elapsed,
            UncertainKeys = uncertainKeys.ToList(),
            AllKeyDiffs = keyDiffs.OrderBy(k => k.KeyPath, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    private static List<ValueDiff> CompareValues(string path, RegistryKeySnapshot baseKey, RegistryKeySnapshot targetKey)
    {
        var diffs = new List<ValueDiff>();

        var baseValues = IgnoreCase(baseKey.Values);
        var targetValues = IgnoreCase(targetKey.Values);
        var allValueNames = new HashSet<string>(baseValues.Keys, StringComparer.OrdinalIgnoreCase);
        allValueNames.UnionWith(targetValues.Keys);

        foreach (var valName in allValueNames)
        {
            bool inBase = baseValues.TryGetValue(valName, out var bVal);
            bool inTarget = targetValues.TryGetValue(valName, out var tVal);

            // The value may exist in the other snapshot too, but that scan could not read it
            if (inBase != inTarget && (inBase ? targetKey : baseKey).ValuesIncomplete) continue;

            if (inBase && !inTarget)
            {
                diffs.Add(new ValueDiff
                {
                    KeyPath = path,
                    ValueName = valName,
                    ChangeType = DiffChangeType.Deleted,
                    Before = bVal,
                    After = null
                });
            }
            else if (!inBase && inTarget)
            {
                diffs.Add(new ValueDiff
                {
                    KeyPath = path,
                    ValueName = valName,
                    ChangeType = DiffChangeType.Added,
                    Before = null,
                    After = tVal
                });
            }
            else if (inBase && inTarget && bVal != null && tVal != null)
            {
                if (!bVal.Equals(tVal))
                {
                    diffs.Add(new ValueDiff
                    {
                        KeyPath = path,
                        ValueName = valName,
                        ChangeType = DiffChangeType.Modified,
                        Before = bVal,
                        After = tVal
                    });
                }
            }
        }

        return diffs;
    }

    /// <summary>Registry names ignore case, but a dictionary loaded from a snapshot file does not.</summary>
    private static Dictionary<string, T> IgnoreCase<T>(Dictionary<string, T> source)
    {
        if (ReferenceEquals(source.Comparer, StringComparer.OrdinalIgnoreCase)) return source;
        var result = new Dictionary<string, T>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, item) in source) result[name] = item;
        return result;
    }

    /// <summary>Answers whether a key that is missing from a snapshot was really absent when it was taken.</summary>
    private sealed class SnapshotView
    {
        private readonly RegistrySnapshot _snapshot;
        private readonly HashSet<string> _unreadable;

        public SnapshotView(RegistrySnapshot snapshot)
        {
            _snapshot = snapshot;
            _unreadable = new HashSet<string>(snapshot.UnreadableKeys, StringComparer.OrdinalIgnoreCase);
            Keys = IgnoreCase(snapshot.Keys);
        }

        public Dictionary<string, RegistryKeySnapshot> Keys { get; }

        public bool IsUnreadable(string path) => _unreadable.Contains(path);

        /// <summary>The key at or above <paramref name="path"/> that the scan could not read, or null when the key was really absent.</summary>
        public string? FindUnreadableAncestor(string path)
        {
            string current = path;
            while (true)
            {
                if (_unreadable.Contains(current)) return current;

                int slash = current.LastIndexOf('\\');
                if (slash < 0) return _snapshot.PredatesUnreadableKeys ? path : null;

                string parent = current[..slash];
                if (Keys.TryGetValue(parent, out var parentKey))
                {
                    if (_unreadable.Contains(parent)) return parent;
                    // Listed by its parent but not captured: it was there and could not be opened
                    bool listed = parentKey.SubKeyNames.Contains(current[(slash + 1)..], StringComparer.OrdinalIgnoreCase);
                    return listed ? current : null;
                }

                current = parent;
            }
        }
    }
}
