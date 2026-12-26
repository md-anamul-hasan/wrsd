using System.Text.Json.Serialization;

namespace Wrsd.Core.Models;

public sealed class RegistrySnapshot
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Snapshot";
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public string ScopeDescription { get; init; } = string.Empty;
    public SnapshotScopePreset ScopePreset { get; init; } = SnapshotScopePreset.QuickTriage;
    public TimeSpan Duration { get; set; }

    /// <summary>Whether the scan ran as administrator. Null in snapshots saved by 2.2.0 and earlier, which did not record it.</summary>
    public bool? IsElevated { get; init; }

    /// <summary>Computer and account the snapshot was taken on; used only to refuse a script made from two different ones.</summary>
    public string? CapturedOn { get; init; }

    /// <summary>Keys the scan could not open or list. Nothing may be concluded about them or anything below them.</summary>
    public List<string> UnreadableKeys { get; init; } = new();

    /// <summary>Set on load for snapshots that predate <see cref="UnreadableKeys"/>, where a failed scan root left no trace.</summary>
    [JsonIgnore]
    public bool PredatesUnreadableKeys { get; internal set; }
    
    // Flat dictionary mapping KeyPath (uppercase or normalized) -> RegistryKeySnapshot
    public Dictionary<string, RegistryKeySnapshot> Keys { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public int KeyCount => Keys.Count;

    public int ValueCount
    {
        get
        {
            int sum = 0;
            foreach (var key in Keys.Values)
            {
                sum += key.Values.Count;
            }
            return sum;
        }
    }

    public long EstimatedMemoryBytes
    {
        get
        {
            long bytes = 0;
            foreach (var kvp in Keys)
            {
                bytes += (kvp.Key.Length * 2) + 64;
                foreach (var v in kvp.Value.Values.Values)
                {
                    bytes += (v.Name.Length * 2) + v.RawData.Length + 48;
                }
            }
            return bytes;
        }
    }
}
