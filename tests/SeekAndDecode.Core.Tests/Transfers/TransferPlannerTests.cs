using SeekAndDecode.Core.Transfers;

namespace SeekAndDecode.Core.Tests.Transfers;

/// <summary>Copy and Move preview (spec/35 "Copy and Move", decisions R2-1 (2), R2-8).</summary>
public class TransferPlannerTests
{
    private static readonly Func<string, bool> Nothing = _ => false;

    private static TransferPlan Plan(
        string[] sources, TransferMode mode = TransferMode.Copy, NameTakenChoice choice = NameTakenChoice.Skip, bool allow = false,
        string[]? existing = null, string[]? busy = null, string folder = @"E:\Out")
    {
        var onDisk = new HashSet<string>(existing ?? [], StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(busy ?? [], StringComparer.OrdinalIgnoreCase);
        return TransferPlanner.Plan(sources, folder, mode, choice, allow, onDisk.Contains, used.Contains);
    }

    [Fact]
    public void Files_go_to_the_folder_under_their_own_name()
    {
        var plan = Plan([@"D:\M\a.mov", @"D:\M\Sub\b.mp4"], folder: @"E:\Out\");

        Assert.Equal([@"E:\Out\a.mov", @"E:\Out\b.mp4"], plan.Rows.Select(r => r.TargetPath));
        Assert.All(plan.Rows, r => Assert.Equal(TransferStatus.Ready, r.Status));
        Assert.Equal("Will be copied", plan.Rows[0].Text);
        Assert.Equal("2 files to copy", plan.Summary);
        Assert.Equal("Will be moved", Plan([@"D:\M\a.mov"], TransferMode.Move).Rows[0].Text);
    }

    [Fact]
    public void A_file_already_in_the_folder_is_left_out()
    {
        var plan = Plan([@"E:\Out\a.mov", @"D:\M\b.mov"], TransferMode.Move);

        Assert.Equal(TransferStatus.SameFolder, plan.Rows[0].Status);
        Assert.False(plan.Rows[0].WillRun);
        Assert.Equal("1 file to move - 1 left out", plan.Summary);
    }

    [Fact]
    public void A_taken_name_is_left_out_by_default_and_two_files_with_one_name_keep_only_the_first()
    {
        var plan = Plan([@"D:\M\a.mov", @"D:\N\b.mov", @"D:\M\b.mov"], existing: [@"E:\Out\A.MOV"]);

        Assert.Equal(TransferStatus.NameTaken, plan.Rows[0].Status);
        Assert.Equal(TransferStatus.Ready, plan.Rows[1].Status);
        Assert.Equal(TransferStatus.Duplicate, plan.Rows[2].Status);
        Assert.Equal(1, plan.RunCount);
    }

    [Fact]
    public void Number_gives_the_first_free_numbered_name_on_disk_and_in_the_batch()
    {
        var plan = Plan([@"D:\M\a.mov", @"D:\N\a.mov", @"D:\O\a.mov"], choice: NameTakenChoice.Number, existing: [@"E:\Out\a.mov", @"E:\Out\a_2.mov"]);

        Assert.Equal([@"E:\Out\a_3.mov", @"E:\Out\a_4.mov", @"E:\Out\a_5.mov"], plan.Rows.Select(r => r.TargetPath));
        Assert.All(plan.Rows, r => Assert.Equal(TransferStatus.Numbered, r.Status));
        Assert.Equal("As a_3.mov", plan.Rows[0].Text);
    }

    [Fact]
    public void Replace_needs_the_overwrite_setting_and_never_takes_a_queue_file()
    {
        string[] sources = [@"D:\M\a.mov", @"D:\M\b.mov"];
        string[] existing = [@"E:\Out\a.mov", @"E:\Out\b.mov"];

        var off = Plan(sources, choice: NameTakenChoice.Replace, allow: false, existing: existing);
        Assert.All(off.Rows, r => Assert.Equal(TransferStatus.NameTaken, r.Status));

        var on = Plan(sources, choice: NameTakenChoice.Replace, allow: true, existing: existing, busy: [@"E:\Out\b.mov"]);
        Assert.Equal(TransferStatus.Replaces, on.Rows[0].Status);
        Assert.Equal("Replaces the file there (deleted for good)", on.Rows[0].Text);
        Assert.Equal(TransferStatus.NameTaken, on.Rows[1].Status);
        Assert.Contains("Render Queue", on.Rows[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Replace_never_takes_another_file_of_the_same_batch()
    {
        var plan = Plan([@"D:\M\a.mov", @"E:\Out\Sub\x.mov"], choice: NameTakenChoice.Replace, allow: true, existing: [@"E:\Out\a.mov"],
            folder: @"E:\Out");
        Assert.Equal(TransferStatus.Replaces, plan.Rows[0].Status);

        var swap = Plan([@"D:\M\a.mov", @"E:\Out\a.mov"], TransferMode.Move, NameTakenChoice.Replace, true, [@"E:\Out\a.mov"], folder: @"E:\Out");
        Assert.Equal(TransferStatus.NameTaken, swap.Rows[0].Status);
        Assert.Equal(TransferStatus.SameFolder, swap.Rows[1].Status);
    }

    [Fact]
    public void Move_leaves_out_a_file_the_Render_Queue_uses_but_Copy_takes_it()
    {
        Assert.Equal(TransferStatus.UsedByConversion, Plan([@"D:\M\a.mov"], TransferMode.Move, busy: [@"D:\M\a.mov"]).Rows[0].Status);
        Assert.Equal(TransferStatus.Ready, Plan([@"D:\M\a.mov"], TransferMode.Copy, busy: [@"D:\M\a.mov"]).Rows[0].Status);
    }

    [Fact]
    public void A_path_too_long_for_Windows_is_left_out()
    {
        var plan = Plan([@"D:\M\" + new string('a', 250) + ".mov"]);
        Assert.Equal(TransferStatus.TooLong, plan.Rows[0].Status);
    }

    [Theory]
    [InlineData(TransferMode.Copy, 3, 0, false, "3 files copied.")]
    [InlineData(TransferMode.Move, 1, 2, true, "1 file moved, 2 not moved (cancelled).")]
    public void The_result_line_counts_the_files(TransferMode mode, int done, int failed, bool cancelled, string expected) =>
        Assert.Equal(expected, TransferPlanner.ResultLine(mode, done, failed, cancelled));
}
