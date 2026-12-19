using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Real renames in a temporary folder (spec/35): never overwrite, same folder only, content untouched, everything logged.</summary>
public class FileRenamerTests
{
    private static string Write(TempFolder temp, string name, string content)
    {
        var path = temp.Combine(name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Renames_keep_the_content_and_are_logged()
    {
        using var temp = new TempFolder();
        var source = Write(temp, "my clip.mp4", "payload");
        var log = new MemoryLog();
        var reported = new List<int>();

        var outcomes = new FileRenamer(log).Rename([(source, temp.Combine("my_clip.mp4"))], new SyncProgress(reported), CancellationToken.None);

        Assert.True(Assert.Single(outcomes).Renamed);
        Assert.False(File.Exists(source));
        Assert.Equal("payload", File.ReadAllText(temp.Combine("my_clip.mp4")));
        Assert.Contains(log.Entries, e => e.Message.StartsWith("Renamed: ", StringComparison.Ordinal) && e.Message.EndsWith("my_clip.mp4", StringComparison.Ordinal));
        Assert.Equal([1], reported);
    }

    [Fact]
    public void An_existing_name_is_never_overwritten()
    {
        using var temp = new TempFolder();
        var a = Write(temp, "a.mp4", "A");
        var b = Write(temp, "b.mp4", "B");

        var outcome = Assert.Single(new FileRenamer(new MemoryLog()).Rename([(a, b)], null, CancellationToken.None));

        Assert.False(outcome.Renamed);
        Assert.Equal("\"b.mp4\" already exists (never overwritten)", outcome.Error);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
    }

    [Fact]
    public void A_change_of_case_only_works()
    {
        using var temp = new TempFolder();
        var source = Write(temp, "clip.MP4", "x");

        var outcome = Assert.Single(new FileRenamer(new MemoryLog()).Rename([(source, temp.Combine("Clip.mp4"))], null, CancellationToken.None));

        Assert.True(outcome.Renamed, outcome.Error);
        Assert.Equal(["Clip.mp4"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Missing_files_other_folders_and_locked_files_are_skipped_and_the_rest_goes_on()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.Combine("sub"));
        var locked = Write(temp, "locked.mp4", "L");
        var moved = Write(temp, "move.mp4", "M");
        var fine = Write(temp, "fine.mp4", "F");

        IReadOnlyList<RenameOutcome> outcomes;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            outcomes = new FileRenamer(new MemoryLog()).Rename(
            [
                (temp.Combine("gone.mp4"), temp.Combine("gone2.mp4")),
                (moved, temp.Combine("sub", "move.mp4")),
                (locked, temp.Combine("locked2.mp4")),
                (fine, temp.Combine("fine2.mp4")),
            ], null, CancellationToken.None);
        }

        Assert.Equal("The file is no longer there", outcomes[0].Error);
        Assert.Equal("Only renaming inside the same folder is allowed", outcomes[1].Error);
        Assert.False(outcomes[2].Renamed);
        Assert.NotNull(outcomes[2].Error);
        Assert.True(outcomes[3].Renamed);
        Assert.True(File.Exists(moved));
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void Cancelling_stops_before_the_next_file()
    {
        using var temp = new TempFolder();
        var a = Write(temp, "a.mp4", "A");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Empty(new FileRenamer(new MemoryLog()).Rename([(a, temp.Combine("b.mp4"))], null, cts.Token));
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void A_file_open_in_a_program_says_which_program_keeps_it()
    {
        using var temp = new TempFolder();
        var a = Write(temp, "open.mp4", "A");
        string? error;
        using (new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            error = Assert.Single(new FileRenamer(new MemoryLog()).Rename([(a, temp.Combine("x.mp4"))], null, CancellationToken.None)).Error;
        }

        // This test process holds the file: Windows names it (Restart Manager)
        var me = System.Diagnostics.Process.GetCurrentProcess().ProcessName + ".exe";
        Assert.StartsWith(SeekAndDecode.Core.Renaming.RenameMessages.InUsePrefix, error, StringComparison.Ordinal);
        Assert.Contains(me, error, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("close the file there, then rename again", error, StringComparison.Ordinal);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Empty(FileLockInfo.WhoIsUsing(a)); // closed: nobody uses it any more
    }

    [Fact]
    public void Safe_order_swaps_names_and_frees_names_on_disk_keeping_every_content()
    {
        // Core RenameSequence run by the real renamer (user 2026-11-04): a <-> b swap and b -> shot_002 after shot_002 -> shot_003
        using var temp = new TempFolder();
        var a = Write(temp, "a.mp4", "A");
        var b = Write(temp, "b.mp4", "B");
        var shot = Write(temp, "shot_002.mp4", "S");
        List<(string, string)> items = [(a, b), (b, a)];
        RunSequence(items);
        Assert.Equal("B", File.ReadAllText(a));
        Assert.Equal("A", File.ReadAllText(b));

        items = [(a, temp.Combine("shot_001.mp4")), (b, shot), (shot, temp.Combine("shot_003.mp4"))];
        var summary = RunSequence(items);
        Assert.All(summary, s => Assert.True(s.Renamed, s.Error));
        Assert.Equal("B", File.ReadAllText(temp.Combine("shot_001.mp4")));
        Assert.Equal("A", File.ReadAllText(temp.Combine("shot_002.mp4")));
        Assert.Equal("S", File.ReadAllText(temp.Combine("shot_003.mp4")));
        Assert.Equal(3, Directory.GetFiles(temp.Path).Length); // no temporary name left behind
    }

    private static IReadOnlyList<SeekAndDecode.Core.Renaming.RenameFileResult> RunSequence(List<(string, string)> items)
    {
        var steps = SeekAndDecode.Core.Renaming.RenameSequence.Build(items);
        var outcomes = new FileRenamer(new MemoryLog()).Rename([.. steps.Select(s => (s.OldPath, s.NewPath))], null, CancellationToken.None);
        return SeekAndDecode.Core.Renaming.RenameSequence.Summarize(items,
            [.. outcomes.Select((o, i) => new SeekAndDecode.Core.Renaming.RenameStepResult(steps[i], o.Renamed, o.Error))]);
    }

    private sealed class SyncProgress(List<int> values) : IProgress<int>
    {
        public void Report(int value) => values.Add(value);
    }
}
