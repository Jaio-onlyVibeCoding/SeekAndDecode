using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.Core.Tests.Cutter;

public sealed class CutPartsTests
{
    private static readonly IReadOnlyList<CutPart> None = [];

    [Fact]
    public void Keep_adds_a_part_in_either_mark_order_and_inside_the_file()
    {
        var parts = CutParts.Keep(None, 8, 2, 10);
        Assert.Equal([new CutPart(2, 8)], parts);

        var clamped = CutParts.Keep(None, -1, 12, 10);
        Assert.Equal([new CutPart(0, 10)], clamped);

        Assert.Same(parts, CutParts.Keep(parts, 3, 3, 10));
    }

    [Fact]
    public void A_new_part_goes_in_time_order_also_after_a_reorder()
    {
        var parts = CutParts.Keep(CutParts.Keep(None, 0, 1, 10), 5, 6, 10);
        parts = CutParts.Keep(parts, 2, 3, 10);
        Assert.Equal([0, 2, 5], parts.Select(p => p.Start));

        // Reordered by hand (5, 0, 2): a part at 1.5 goes after the last part starting at or before it, the one at 0.
        var reordered = CutParts.Move(parts, 2, 0);
        Assert.Equal([5, 0, 2], reordered.Select(p => p.Start));
        Assert.Equal([5, 0, 1.5, 2], CutParts.Keep(reordered, 1.5, 1.8, 10).Select(p => p.Start));
        Assert.Equal([5, 0, 2, 9], CutParts.Keep(reordered, 9, 9.5, 10).Select(p => p.Start));

        // Before every part: at the top.
        Assert.Equal([0, 0.5, 2, 5], CutParts.Keep(parts, 0.5, 0.8, 10).Select(p => p.Start));
    }

    [Fact]
    public void Overlapping_parts_stay_separate_and_are_reported()
    {
        var parts = CutParts.Keep(CutParts.Keep(None, 0, 5, 10), 4, 8, 10);
        Assert.Equal([new CutPart(0, 5), new CutPart(4, 8)], parts);
        Assert.Equal([2], CutParts.Overlaps(parts, 0));
        Assert.Equal([1], CutParts.Overlaps(parts, 1));

        var touching = CutParts.Keep(CutParts.Keep(None, 0, 5, 10), 5, 8, 10);
        Assert.Empty(CutParts.Overlaps(touching, 0));
    }

    [Fact]
    public void Remove_splits_a_part_in_two_in_its_place()
    {
        var join = new CutJoin(CutJoinKind.Crossfade, 1);
        IReadOnlyList<CutPart> parts = [new CutPart(0, 2), new CutPart(3, 9, join), new CutPart(9.5, 10)];

        var split = CutParts.Remove(parts, 5, 6, 10);

        Assert.Equal([new CutPart(0, 2), new CutPart(3, 5), new CutPart(6, 9, join), new CutPart(9.5, 10)], split);
    }

    [Fact]
    public void Remove_trims_heads_and_tails_and_drops_what_is_left_empty()
    {
        IReadOnlyList<CutPart> parts = [new CutPart(0, 4), new CutPart(5, 8)];

        Assert.Equal([new CutPart(0, 3), new CutPart(6, 8)], CutParts.Remove(parts, 3, 6, 10));
        Assert.Equal([new CutPart(5, 8)], CutParts.Remove(parts, -1, 4.9, 10));
        Assert.Equal([new CutPart(0, 4)], CutParts.Remove(parts, 5, 8, 10));
    }

    [Fact]
    public void Remove_with_no_part_starts_from_the_whole_file()
    {
        Assert.Equal([new CutPart(0, 4), new CutPart(6, 10)], CutParts.Remove(None, 4, 6, 10));
        Assert.Equal([new CutPart(2, 10)], CutParts.Remove(None, 0, 2, 10));
        Assert.Empty(CutParts.Remove(None, 4, 6, null));
    }

    [Fact]
    public void Delete_move_and_change_keep_the_rest()
    {
        IReadOnlyList<CutPart> parts = [new CutPart(0, 1), new CutPart(2, 3), new CutPart(4, 5)];

        Assert.Equal([0, 4], CutParts.Delete(parts, 1).Select(p => p.Start));
        Assert.Same(parts, CutParts.Delete(parts, 3));
        Assert.Equal([2, 0, 4], CutParts.Move(parts, 1, 0).Select(p => p.Start));
        Assert.Same(parts, CutParts.Move(parts, 0, 3));
        Assert.Equal(new CutPart(1.5, 2.5), CutParts.Change(parts, 1, 2.5, 1.5, 10)[1]);
        Assert.True(CutParts.InSourceOrder(parts));
        Assert.False(CutParts.InSourceOrder(CutParts.Move(parts, 2, 0)));
    }

    [Fact]
    public void The_out_mark_keeps_its_frame()
    {
        // Frames at 0.04 s (25 fps), starting at 10 s in the file.
        var index = new FrameIndex([10, 10.04, 10.08, 10.12], true);

        Assert.Equal(0.08, CutParts.EndAfterFrame(index, 1, 0.16), 9);
        Assert.Equal(0.16, CutParts.EndAfterFrame(index, 3, 0.16), 9);

        // The last frame read so far of an index still being built: one frame length after it, not the file's end.
        var partial = new FrameIndex([10, 10.04, 10.08], false);
        Assert.Equal(0.12, CutParts.EndAfterFrame(partial, 2, 60), 9);
        Assert.Equal(60, CutParts.EndAfterFrame(FrameIndex.Empty, 0, 60));
    }
}
