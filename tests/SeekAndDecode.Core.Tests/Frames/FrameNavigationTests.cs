using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.Core.Tests.Frames;

public class FrameNavigationTests
{
    private static readonly FrameIndex TwentyFive = new([.. Enumerable.Range(0, 25).Select(i => 1.48 + (i * 0.04))], true);

    [Theory]
    [InlineData(0, "00:00:00.000")]
    [InlineData(1.5, "00:00:01.500")]
    [InlineData(61.0004, "00:01:01.000")]
    [InlineData(3723.4567, "01:02:03.457")]
    [InlineData(-3, "00:00:00.000")]
    public void Timecode_is_hours_minutes_seconds_milliseconds(double seconds, string expected)
    {
        Assert.Equal(expected, Timecode.Format(seconds));
    }

    [Theory]
    [InlineData("f150", 150)]
    [InlineData(" F 7 ", 7)]
    [InlineData("f0", 0)]
    [InlineData("f2,000", 2000)]
    [InlineData("f2000", 2000)]
    [InlineData("f1,234,567", 1234567)]
    [InlineData("f2.000", 2000)]
    [InlineData("F1.234.567", 1234567)]
    [InlineData("f99999999999999999999999", long.MaxValue)]
    public void A_number_after_f_is_a_frame_number(string text, long frame)
    {
        var target = GoToParser.Parse(text);

        Assert.Equal(GoToKind.Frame, target.Kind);
        Assert.Equal(frame, target.FrameNumber);
    }

    [Theory]
    [InlineData("00:00:01.500", 1.5)]
    [InlineData("0:01.5", 1.5)]
    [InlineData("01:02", 62)]
    [InlineData("1:02:03.004", 3723.004)]
    [InlineData("0:00:00,040", 0.04)]
    [InlineData("90:00", 5400)]
    [InlineData("5", 5)]
    [InlineData(" 7 ", 7)]
    [InlineData("0", 0)]
    [InlineData("75", 75)]
    [InlineData("250", 170)]
    [InlineData("1000", 600)]
    [InlineData("013000", 5400)]
    [InlineData("000000", 0)]
    [InlineData("12345", 5025)]
    [InlineData("250.5", 170.5)]
    [InlineData("1.5", 1.5)]
    public void A_time_is_seconds(string text, double seconds)
    {
        var target = GoToParser.Parse(text);

        Assert.Equal(GoToKind.Time, target.Kind);
        Assert.Equal(seconds, target.Seconds, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("f")]
    [InlineData("f1.5")]
    [InlineData("f2.00")]
    [InlineData("f1,234.567")]
    [InlineData("f-3")]
    [InlineData("2,000")]
    [InlineData("1234567")]
    [InlineData("160")]
    [InlineData("16000")]
    [InlineData("0:60")]
    [InlineData("1:60:00")]
    [InlineData("1:2:3:4")]
    [InlineData("00:00:01.5000")]
    [InlineData(null)]
    public void Anything_else_is_invalid_with_a_tip(string? text)
    {
        var target = GoToParser.Parse(text);

        Assert.False(target.IsValid);
        Assert.Equal(GoToParser.InvalidTip, target.Error);
    }

    [Fact]
    public void Frame_numbers_are_1_based_and_clamp_to_the_file()
    {
        Assert.Equal(0, GoToParser.Resolve(GoToParser.Parse("f1"), TwentyFive));
        Assert.Equal(9, GoToParser.Resolve(GoToParser.Parse("f10"), TwentyFive));
        Assert.Equal(0, GoToParser.Resolve(GoToParser.Parse("f0"), TwentyFive));
        Assert.Equal(24, GoToParser.Resolve(GoToParser.Parse("f1000"), TwentyFive));
    }

    [Fact]
    public void A_timecode_goes_to_the_frame_shown_at_that_time_from_the_first_frame()
    {
        Assert.Equal(12, GoToParser.Resolve(GoToParser.Parse("00:00:00.500"), TwentyFive));
        Assert.Equal(13, GoToParser.Resolve(GoToParser.Parse("00:00:00.520"), TwentyFive));
        Assert.Equal(24, GoToParser.Resolve(GoToParser.Parse("01:00"), TwentyFive));
        Assert.Equal(24, GoToParser.Resolve(GoToParser.Parse("5"), TwentyFive));
        Assert.Equal(12, GoToParser.Resolve(GoToParser.Parse("0.5"), TwentyFive));
    }

    [Fact]
    public void Past_an_index_still_being_read_the_answer_is_not_known_yet()
    {
        var partial = new FrameIndex([0, 0.04, 0.08], false);

        Assert.Null(GoToParser.Resolve(GoToParser.Parse("f10"), partial));
        Assert.Null(GoToParser.Resolve(GoToParser.Parse("00:05"), partial));
        Assert.Equal(2, GoToParser.Resolve(GoToParser.Parse("f3"), partial));
        Assert.Null(GoToParser.Resolve(GoToParser.Parse("x"), partial));
    }

    [Theory]
    [InlineData(FrameStep.First, 10, 0)]
    [InlineData(FrameStep.Previous, 10, 9)]
    [InlineData(FrameStep.Previous, 0, 0)]
    [InlineData(FrameStep.Next, 10, 11)]
    [InlineData(FrameStep.Next, 24, 24)]
    [InlineData(FrameStep.Last, 3, 24)]
    public void Steps_stay_inside_the_file(FrameStep step, int current, int expected)
    {
        Assert.Equal(expected, FrameStepper.Target(step, current, 25));
    }

    [Fact]
    public void Linked_stepping_moves_both_sides_with_the_offset()
    {
        const int offset = 2;
        var position = LinkedFrames.Step(FrameStep.First, 7, 25, 25, offset);
        Assert.Equal(-2, position);
        Assert.Equal(new SidePosition(0, SideState.BeforeStart), LinkedFrames.SideA(position, 25));
        Assert.Equal(new SidePosition(0, SideState.InFile), LinkedFrames.SideB(position, 25, offset));

        position = LinkedFrames.Step(FrameStep.Next, 5, 25, 25, offset);
        Assert.Equal(new SidePosition(6, SideState.InFile), LinkedFrames.SideA(position, 25));
        Assert.Equal(new SidePosition(8, SideState.InFile), LinkedFrames.SideB(position, 25, offset));
    }

    [Fact]
    public void The_file_that_ends_earlier_stays_on_its_last_frame_at_end_of_file()
    {
        // A has 25 frames, B 10: Last goes to A's end, B shows its last frame and says so.
        var position = LinkedFrames.Step(FrameStep.Last, 0, 25, 10, 0);

        Assert.Equal(24, position);
        Assert.Equal(new SidePosition(24, SideState.InFile), LinkedFrames.SideA(position, 25));
        Assert.Equal(new SidePosition(9, SideState.EndOfFile), LinkedFrames.SideB(position, 10, 0));
        Assert.Equal(24, LinkedFrames.Step(FrameStep.Next, position, 25, 10, 0));
    }

    [Fact]
    public void A_negative_offset_lets_the_position_run_until_b_ends()
    {
        // B = A - 5: B's last frame 24 is at position 29, past A's end.
        var position = LinkedFrames.Step(FrameStep.Last, 0, 25, 25, -5);

        Assert.Equal(29, position);
        Assert.Equal(SideState.EndOfFile, LinkedFrames.SideA(position, 25).State);
        Assert.Equal(new SidePosition(24, SideState.InFile), LinkedFrames.SideB(position, 25, -5));
    }

    [Fact]
    public void Locking_again_keeps_both_sides_where_they_are()
    {
        Assert.Equal(-3, LinkedFrames.OffsetFor(10, 7));
    }

    private static FrameIndex Frames(int count, double fps, double start = 0, bool complete = true) =>
        new([.. Enumerable.Range(0, count).Select(i => start + (i / fps))], complete);

    [Fact]
    public void Linked_by_time_a_file_shows_the_frame_of_the_same_moment()
    {
        // 50 fps against a 25 fps longer file: at 1.0 s the 50 fps file shows its frame 50, also with a start time.
        var index = Frames(100, 50, start: 10);

        Assert.Equal(new TimedSide(50, false), LinkedFrames.AtTime(1.0, index, 2.0));
        Assert.Equal(new TimedSide(51, false), LinkedFrames.AtTime(1.03, index, 2.0));
        Assert.Equal(new TimedSide(0, false), LinkedFrames.AtTime(0, index, 2.0));
    }

    [Fact]
    public void Linked_by_time_a_shorter_file_stays_on_its_last_frame_after_its_end()
    {
        // A lasts 2 s (50 frames at 25 fps): from 2 s on it shows frame 49 and has ended; its last frame itself has not.
        var index = Frames(50, 25);

        Assert.Equal(new TimedSide(49, false), LinkedFrames.AtTime(1.96, index, 2.0));
        Assert.Equal(new TimedSide(49, true), LinkedFrames.AtTime(2.0, index, 2.0));
        Assert.Equal(new TimedSide(49, true), LinkedFrames.AtTime(150, index, 2.0));
    }

    [Fact]
    public void Linked_by_time_the_longer_file_never_ends_on_its_own_last_frame()
    {
        // No duration in the header: the duration is the time of the last frame.
        var index = Frames(50, 25);

        Assert.Equal(new TimedSide(49, false), LinkedFrames.AtTime(1.96, index, 1.96));
    }

    [Fact]
    public void Linked_by_time_goes_by_time_past_the_part_of_the_index_read_so_far()
    {
        var index = Frames(20, 25, complete: false);

        Assert.Equal(new TimedSide(10, false), LinkedFrames.AtTime(0.4, index, 4.0));
        Assert.Equal(new TimedSide(null, false), LinkedFrames.AtTime(2.0, index, 4.0));
        Assert.Equal(new TimedSide(null, true), LinkedFrames.AtTime(5.0, index, 4.0));
        Assert.Equal(new TimedSide(null, false), LinkedFrames.AtTime(1.0, FrameIndex.Empty, 4.0));
    }
}
