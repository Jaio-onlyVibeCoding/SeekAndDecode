using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.Core.Tests.Renaming;

public class RenameSequenceTests
{
    private static List<(string, string)> Moves(IReadOnlyList<RenameStep> steps) => [.. steps.Select(s => (s.OldPath, s.NewPath))];

    /// <summary>Runs the steps on a set of names like a disk that never overwrites; returns the results.</summary>
    private static List<RenameStepResult> Run(IReadOnlyList<RenameStep> steps, HashSet<string> disk, string? failOn = null)
    {
        var results = new List<RenameStepResult>();
        foreach (var s in steps)
        {
            var caseOnly = string.Equals(s.OldPath, s.NewPath, StringComparison.OrdinalIgnoreCase);
            if (!disk.Contains(s.OldPath) || (!caseOnly && disk.Contains(s.NewPath)) || s.NewPath == failOn)
            {
                results.Add(new RenameStepResult(s, false, "already exists"));
                continue;
            }

            disk.Remove(s.OldPath);
            disk.Add(s.NewPath);
            results.Add(new RenameStepResult(s, true, null));
        }

        return results;
    }

    [Fact]
    public void Independent_renames_keep_their_order()
    {
        var steps = RenameSequence.Build([(@"D:\M\a.mp4", @"D:\M\x.mp4"), (@"D:\M\b.mp4", @"D:\M\y.mp4")]);
        Assert.Equal([(@"D:\M\a.mp4", @"D:\M\x.mp4"), (@"D:\M\b.mp4", @"D:\M\y.mp4")], Moves(steps));
    }

    [Fact]
    public void A_file_waits_until_its_new_name_is_freed()
    {
        // a, b, shot_002 -> shot_001, shot_002, shot_003: b must wait for shot_002 to move away (user's case, 2026-11-04)
        (string, string)[] items =
        [
            (@"D:\M\a.mp4", @"D:\M\shot_001.mp4"), (@"D:\M\b.mp4", @"D:\M\shot_002.mp4"), (@"D:\M\shot_002.mp4", @"D:\M\shot_003.mp4"),
        ];
        var steps = RenameSequence.Build(items);
        Assert.Equal(
            [(@"D:\M\a.mp4", @"D:\M\shot_001.mp4"), (@"D:\M\shot_002.mp4", @"D:\M\shot_003.mp4"), (@"D:\M\b.mp4", @"D:\M\shot_002.mp4")],
            Moves(steps));

        var disk = new HashSet<string>(items.Select(i => i.Item1), StringComparer.OrdinalIgnoreCase);
        var summary = RenameSequence.Summarize(items, Run(steps, disk));
        Assert.All(summary, s => Assert.True(s.Renamed, s.OldPath));
        Assert.Equal(items.Select(i => i.Item2).Order(), disk.Order());
    }

    [Fact]
    public void Swapped_names_go_through_a_temporary_name()
    {
        (string, string)[] items = [(@"D:\M\a.mp4", @"D:\M\b.mp4"), (@"D:\M\b.mp4", @"D:\M\a.mp4")];
        var steps = RenameSequence.Build(items);
        Assert.Equal(3, steps.Count);
        Assert.True(steps[0].ToTemporary);
        Assert.StartsWith(RenameSequence.TemporaryPrefix, Path.GetFileName(steps[0].NewPath), StringComparison.Ordinal);
        Assert.Equal(@"D:\M", Path.GetDirectoryName(steps[0].NewPath)); // same folder

        var disk = new HashSet<string>([@"D:\M\a.mp4", @"D:\M\b.mp4"], StringComparer.OrdinalIgnoreCase);
        var summary = RenameSequence.Summarize(items, Run(steps, disk));
        Assert.All(summary, s => Assert.True(s.Renamed));
        Assert.Equal([@"D:\M\a.mp4", @"D:\M\b.mp4"], disk.Order());
        Assert.Empty(RenameSequence.Stranded(summary));
    }

    [Fact]
    public void A_rotation_of_three_names_works()
    {
        (string, string)[] items = [(@"D:\M\1.mov", @"D:\M\2.mov"), (@"D:\M\2.mov", @"D:\M\3.mov"), (@"D:\M\3.mov", @"D:\M\1.mov")];
        var disk = new HashSet<string>(items.Select(i => i.Item1), StringComparer.OrdinalIgnoreCase);
        var summary = RenameSequence.Summarize(items, Run(RenameSequence.Build(items), disk));
        Assert.All(summary, s => Assert.True(s.Renamed));
        Assert.Equal(3, disk.Count);
        Assert.DoesNotContain(disk, d => d.Contains(RenameSequence.TemporaryPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void A_case_only_rename_does_not_wait_for_itself()
    {
        var steps = RenameSequence.Build([(@"D:\M\clip.mp4", @"D:\M\CLIP.mp4")]);
        Assert.Equal([(@"D:\M\clip.mp4", @"D:\M\CLIP.mp4")], Moves(steps));
    }

    [Fact]
    public void A_failed_final_step_leaves_the_file_stranded_so_it_can_be_moved_back()
    {
        (string, string)[] items = [(@"D:\M\a.mp4", @"D:\M\b.mp4"), (@"D:\M\b.mp4", @"D:\M\a.mp4")];
        var steps = RenameSequence.Build(items);
        var disk = new HashSet<string>([@"D:\M\a.mp4", @"D:\M\b.mp4"], StringComparer.OrdinalIgnoreCase);
        var summary = RenameSequence.Summarize(items, Run(steps, disk, failOn: steps[^1].NewPath));

        var first = summary[steps[0].File];
        Assert.False(first.Renamed);
        Assert.Equal(steps[0].NewPath, first.CurrentPath);
        Assert.Equal([(steps[0].NewPath, first.OldPath)], RenameSequence.Stranded(summary));
    }

    [Fact]
    public void Cancelled_files_are_not_renamed()
    {
        (string, string)[] items = [(@"D:\M\a.mp4", @"D:\M\x.mp4"), (@"D:\M\b.mp4", @"D:\M\y.mp4")];
        var steps = RenameSequence.Build(items);
        var summary = RenameSequence.Summarize(items, [new RenameStepResult(steps[0], true, null)]);
        Assert.True(summary[0].Renamed);
        Assert.False(summary[1].Renamed);
        Assert.Equal("Cancelled", summary[1].Error);
        Assert.Empty(RenameSequence.Stranded(summary));
    }
}

public class RenameMessagesTests
{
    [Fact]
    public void The_status_column_gets_a_short_text_for_a_file_in_use()
    {
        Assert.Equal("Open in a program", RenameMessages.FailedStatus(RenameMessages.InUse(["VLC (vlc.exe)"])));
        Assert.Equal("Not renamed: The file is no longer there", RenameMessages.FailedStatus("The file is no longer there"));
    }

    [Fact]
    public void In_use_names_the_programs_or_says_another_program()
    {
        Assert.Equal("Open in another program: close the file there, then rename again", RenameMessages.InUse([]));
        Assert.Equal("Open in another program: close the file there, then rename again", RenameMessages.InUse(null));
        Assert.Equal("Open in Adobe Premiere Pro (Premiere.exe): close the file there, then rename again",
            RenameMessages.InUse(["Adobe Premiere Pro (Premiere.exe)", " "]));
        Assert.Equal("Open in a, b, c and 1 more: close the file there, then rename again", RenameMessages.InUse(["a", "b", "c", "d", "A"]));
        Assert.True(RenameMessages.IsInUse(RenameMessages.InUse([])));
        Assert.False(RenameMessages.IsInUse("\"x.mp4\" already exists (never overwritten)"));
        Assert.False(RenameMessages.IsInUse(null));
    }
}
