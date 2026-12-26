using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wrsd.Core.Models;

namespace Wrsd.Core.Storage;

public static class SnapshotSerializer
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task SaveToFileAsync(RegistrySnapshot snapshot, string filePath, CancellationToken cancellationToken = default)
    {
        await using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        await using var gzip = new GZipStream(fs, CompressionLevel.Optimal);
        await JsonSerializer.SerializeAsync(gzip, snapshot, JsonOpts, cancellationToken);
    }

    public static async Task<RegistrySnapshot> LoadFromFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var gzip = new GZipStream(fs, CompressionMode.Decompress);
        var snapshot = await JsonSerializer.DeserializeAsync<RegistrySnapshot>(gzip, JsonOpts, cancellationToken);
        if (snapshot is null) throw new InvalidOperationException("Failed to deserialize registry snapshot.");
        snapshot.PredatesUnreadableKeys = snapshot.IsElevated is null;
        return snapshot;
    }

    /// <summary>Reads only the start of a snapshot file to find its scan preset; null when it cannot be read.</summary>
    public static SnapshotScopePreset? ReadScopePreset(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var gzip = new GZipStream(fs, CompressionMode.Decompress);
            var head = new byte[8192];
            int length = gzip.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);

            var reader = new Utf8JsonReader(head.AsSpan(0, length), isFinalBlock: false, state: default);
            while (reader.Read())
            {
                if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals(nameof(RegistrySnapshot.ScopePreset)))
                {
                    return reader.Read() && Enum.TryParse<SnapshotScopePreset>(reader.GetString(), out var preset) ? preset : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException)
        {
            // Not a readable snapshot
        }

        return null;
    }
}
