using System.Text;
using Wrsd.Core.Diff;
using Wrsd.Core.Exporters;
using Wrsd.Core.Models;
using Wrsd.Core.Scanning;
using Wrsd.Core.Storage;
using Xunit;

namespace Wrsd.Tests;

/// <summary>The undo script deletes registry keys, so a key may only be deleted when the baseline proves it was not there.</summary>
public class UndoSafetyTests
{
    private const string Software = @"HKLM\SOFTWARE";
    private const string System = @"HKLM\SYSTEM";

    [Fact]
    public void Undo_NeverDeletesKeysOutsideTheBaselineScope()
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software));
        var target = Snapshot(SnapshotScopePreset.FullSystem,
            Key("HKLM", "SOFTWARE", "SYSTEM"), Key(Software), Key(System), Key(System + @"\CurrentControlSet\Control\Session Manager"));

        var report = SnapshotDiffEngine.Compare(baseline, target);

        Assert.DoesNotContain(report.AllKeyDiffs, k => k.KeyPath.StartsWith(System));
        Assert.Throws<InvalidOperationException>(() => RegFileExporter.GenerateUndoReg(report));
    }

    [Fact]
    public void Undo_NeverDeletesAKeyTheBaselineScanCouldNotOpen()
    {
        // The parent lists "Protected", but the first scan had no right to open it.
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, "Protected"));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly,
            Key(Software, "Protected", "NewApp"), Key(Software + @"\Protected", "Child"), Key(Software + @"\Protected\Child"), Key(Software + @"\NewApp"));

        string undo = RegFileExporter.GenerateUndoReg(SnapshotDiffEngine.Compare(baseline, target));

        Assert.Contains(@"[-HKEY_LOCAL_MACHINE\SOFTWARE\NewApp]", undo);
        Assert.DoesNotContain(@"[-HKEY_LOCAL_MACHINE\SOFTWARE\Protected", undo);
    }

    [Fact]
    public void Undo_TreatsKeyNamesAsCaseInsensitive()
    {
        // A snapshot loaded from disk comes back with a case-sensitive dictionary.
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, "Vendor"), Key(Software + @"\Vendor"));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, "VENDOR"), Key(Software + @"\VENDOR"));

        Assert.Empty(SnapshotDiffEngine.Compare(baseline, target).AllKeyDiffs);
    }

    [Theory]
    [InlineData("Evil\r\n[-HKEY_LOCAL_MACHINE\\SYSTEM]\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\x")]
    [InlineData("Evil\n[-HKEY_LOCAL_MACHINE\\SYSTEM]")]
    public void Undo_KeyNameWithLineBreakCannotAddItsOwnLines(string name)
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, name), Key($@"{Software}\{name}"));
        var report = SnapshotDiffEngine.Compare(baseline, target);

        Assert.DoesNotContain(Lines(RegFileExporter.GenerateUndoReg(report)), l => l.StartsWith("[-HKEY_LOCAL_MACHINE\\SYSTEM"));
        Assert.DoesNotContain(Lines(RegFileExporter.GenerateRedoReg(report)), l => l.StartsWith("[-HKEY_LOCAL_MACHINE\\SYSTEM"));
    }

    [Fact]
    public void Undo_ValueNameOrTextWithLineBreakCannotAddItsOwnLines()
    {
        const string payload = "x\"\r\n[-HKEY_LOCAL_MACHINE\\SYSTEM]\r\n\"";
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software,
            RegistryValueSnapshot.Create("Text", RegistryValueKind.String, payload)));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software,
            RegistryValueSnapshot.Create(payload, RegistryValueKind.String, "added")));

        string undo = RegFileExporter.GenerateUndoReg(SnapshotDiffEngine.Compare(baseline, target));

        Assert.DoesNotContain(Lines(undo), l => l.StartsWith("[-"));
        Assert.Contains("\"Text\"=hex(1):", undo);
    }

    [Fact]
    public void Undo_KeepsTheTypeOfNoneValues()
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software,
            RegistryValueSnapshot.Create("Assoc", RegistryValueKind.None, new byte[] { 1, 2 })));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software));

        Assert.Contains("\"Assoc\"=hex(0):01,02", RegFileExporter.GenerateUndoReg(SnapshotDiffEngine.Compare(baseline, target)));
    }

    [Theory]
    [InlineData("=cmd|'/c calc'!A1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@SUM(1)")]
    public void Csv_NeutralisesFormulas(string data)
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, RegistryValueSnapshot.Create("v", RegistryValueKind.String, data)));

        string csv = CsvDiffExporter.ExportToCsv(SnapshotDiffEngine.Compare(baseline, target));

        Assert.Contains($"\"'{data}\"", csv);
    }

    [Fact]
    public void Undo_LeavesOutKeysBelowARecordedUnreadableKey()
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, "A", "B"), Key(Software + @"\A"), Key(Software + @"\B"));
        baseline.UnreadableKeys.Add(Software + @"\A");
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly,
            Key(Software, "A", "B"), Key(Software + @"\A", "Old"), Key(Software + @"\A\Old"), Key(Software + @"\B", "New"), Key(Software + @"\B\New"));

        var report = SnapshotDiffEngine.Compare(baseline, target);
        var script = RegFileExporter.BuildUndo(report);

        Assert.Equal(new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\B\New" }, script.DeletedKeys);
        Assert.Equal(new[] { Software + @"\A" }, report.UncertainKeys);
        Assert.Contains($";   {Software}\\A", script.Text);
    }

    [Fact]
    public void Redo_NeverDeletesAKeyTheTargetScanCouldNotOpen()
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, "A"), Key(Software + @"\A"));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, "A"));

        Assert.Empty(RegFileExporter.BuildRedo(SnapshotDiffEngine.Compare(baseline, target)).DeletedKeys);
    }

    [Fact]
    public void Undo_NeverDeletesAValueTheBaselineScanCouldNotRead()
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, new RegistryKeySnapshot { Path = Software, ValuesIncomplete = true });
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, RegistryValueSnapshot.Create("v", RegistryValueKind.DWord, 1)));

        Assert.Empty(SnapshotDiffEngine.Compare(baseline, target).AllKeyDiffs);
    }

    [Fact]
    public void Undo_EmptiesAnAddedScanRootInsteadOfDeletingIt()
    {
        const string runOnce = @"HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce";
        var baseline = Snapshot(SnapshotScopePreset.PersistenceOnly);
        var target = Snapshot(SnapshotScopePreset.PersistenceOnly, Key(runOnce, RegistryValueSnapshot.Create("Setup", RegistryValueKind.String, "x")));

        var script = RegFileExporter.BuildUndo(SnapshotDiffEngine.Compare(baseline, target));

        Assert.Empty(script.DeletedKeys);
        Assert.Contains("\"Setup\"=-", script.Text);
    }

    [Fact]
    public void Undo_IsRefusedForSnapshotsFromAnotherComputer()
    {
        var baseline = new RegistrySnapshot { CapturedOn = "PC1|S-1-5-21-1" };
        var target = new RegistrySnapshot { CapturedOn = "PC2|S-1-5-21-2" };

        Assert.Throws<InvalidOperationException>(() => RegFileExporter.BuildUndo(SnapshotDiffEngine.Compare(baseline, target)));
    }

    [Fact]
    public void Undo_RestoresUnknownTypesByNumberAndSkipsThemWithout()
    {
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software));
        RegScript Undo(uint? type) => RegFileExporter.BuildUndo(SnapshotDiffEngine.Compare(Snapshot(SnapshotScopePreset.SoftwareOnly,
            Key(Software, new RegistryValueSnapshot { Name = "Res", Kind = RegistryValueKind.Unknown, RawType = type, RawData = [1, 2] })), target));

        Assert.Contains("\"Res\"=hex(a):01,02", Undo(10).Text);
        Assert.DoesNotContain("\"Res\"=", Undo(null).Text);
        Assert.Single(Undo(null).SkippedItems);
    }

    [Fact]
    public void Undo_ClosesExpandStringsWithANull()
    {
        var baseline = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software, RegistryValueSnapshot.Create("P", RegistryValueKind.ExpandString, "%A")));
        var target = Snapshot(SnapshotScopePreset.SoftwareOnly, Key(Software));

        Assert.Contains("\"P\"=hex(2):25,00,41,00,00,00", RegFileExporter.GenerateUndoReg(SnapshotDiffEngine.Compare(baseline, target)));
    }

    [Fact]
    public async Task SnapshotFile_KeepsScopeAndWhatCouldNotBeRead()
    {
        string file = Path.Combine(Path.GetTempPath(), $"wrsd_test_{Guid.NewGuid():N}.wrsd");
        try
        {
            var snapshot = new RegistrySnapshot
            {
                ScopePreset = SnapshotScopePreset.PersistenceOnly,
                IsElevated = false,
                UnreadableKeys = { @"HKLM\SAM" }
            };
            snapshot.Keys["HKLM"] = new RegistryKeySnapshot { Path = "HKLM", ValuesIncomplete = true };
            await SnapshotSerializer.SaveToFileAsync(snapshot, file);

            var loaded = await SnapshotSerializer.LoadFromFileAsync(file);
            Assert.False(loaded.IsElevated);
            Assert.False(loaded.PredatesUnreadableKeys);
            Assert.Equal(new[] { @"HKLM\SAM" }, loaded.UnreadableKeys);
            Assert.True(loaded.Keys["HKLM"].ValuesIncomplete);
            Assert.Equal(SnapshotScopePreset.PersistenceOnly, SnapshotSerializer.ReadScopePreset(file));

            // Saved by an older version: a scan root that is missing may have been unreadable
            await SnapshotSerializer.SaveToFileAsync(new RegistrySnapshot(), file);
            var old = await SnapshotSerializer.LoadFromFileAsync(file);
            var target = Snapshot(SnapshotScopePreset.QuickTriage, Key(Software, "X"), Key(Software + @"\X"));
            Assert.Empty(SnapshotDiffEngine.Compare(old, target).AllKeyDiffs);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static string[] Lines(string text) => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

    private static RegistrySnapshot Snapshot(SnapshotScopePreset preset, params RegistryKeySnapshot[] keys) => new()
    {
        ScopePreset = preset,
        ScopeDescription = string.Join("; ", RegistryScanner.GetRootPathsForPreset(preset)),
        Keys = keys.ToDictionary(k => k.Path)
    };

    private static RegistryKeySnapshot Key(string path, params string[] subKeys) => new() { Path = path, SubKeyNames = subKeys.ToList() };

    private static RegistryKeySnapshot Key(string path, RegistryValueSnapshot value) => new()
    {
        Path = path,
        Values = new Dictionary<string, RegistryValueSnapshot> { [value.Name] = value }
    };
}
