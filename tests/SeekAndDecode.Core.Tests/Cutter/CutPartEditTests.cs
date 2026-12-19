using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.Core.Tests.Cutter;

/// <summary>A start, end or length typed in the parts table (decision M5f-11).</summary>
public class CutPartEditTests
{
    private static readonly CutPart Part = new(2, 6, new CutJoin(CutJoinKind.Crossfade, 0.5));

    [Fact]
    public void A_new_start_keeps_the_end_and_the_join()
    {
        var (part, error) = CutParts.Edit(Part, CutPartField.Start, 1, 20);

        Assert.Null(error);
        Assert.Equal(new CutPart(1, 6, Part.JoinAfter), part);
    }

    [Fact]
    public void A_new_end_keeps_the_start()
    {
        Assert.Equal(new CutPart(2, 9, Part.JoinAfter), CutParts.Edit(Part, CutPartField.End, 9, 20).Part);
    }

    [Fact]
    public void A_new_length_keeps_the_start_and_moves_the_end()
    {
        Assert.Equal(new CutPart(2, 7.5, Part.JoinAfter), CutParts.Edit(Part, CutPartField.Length, 5.5, 20).Part);
        Assert.Equal(new CutPart(2, 3, Part.JoinAfter), CutParts.Edit(Part, CutPartField.Length, 1, null).Part);
    }

    [Theory]
    [InlineData(CutPartField.Start, 6, "The start must come before the end of the part.")]
    [InlineData(CutPartField.Start, 7, "The start must come before the end of the part.")]
    [InlineData(CutPartField.End, 2, "The end must come after the start of the part.")]
    [InlineData(CutPartField.Length, 0, "The length must be more than 0.")]
    [InlineData(CutPartField.End, 20.5, "The part would end after the end of the file.")]
    [InlineData(CutPartField.Length, 19, "The part would end after the end of the file.")]
    [InlineData(CutPartField.Start, -1, "Type a time of 0 or more.")]
    [InlineData(CutPartField.End, double.NaN, "Type a time of 0 or more.")]
    public void A_time_that_does_not_fit_is_refused(CutPartField field, double seconds, string error)
    {
        var (part, why) = CutParts.Edit(Part, field, seconds, 20);

        Assert.Null(part);
        Assert.Equal(error, why);
    }

    [Fact]
    public void The_end_of_the_file_is_allowed()
    {
        Assert.Equal(new CutPart(2, 20, Part.JoinAfter), CutParts.Edit(Part, CutPartField.End, 20, 20).Part);
    }

    [Fact]
    public void The_end_of_the_file_as_shown_is_the_end_of_the_file()
    {
        // A 12.345 s file shows its end as 00:00:12:35 (hundredths): typing that is the end of the file, a hundredth more is not
        Assert.Equal(new CutPart(2, 12.345, Part.JoinAfter), CutParts.Edit(Part, CutPartField.End, 12.35, 12.345, 0.005).Part);
        Assert.Equal(new CutPart(2, 12.345, Part.JoinAfter), CutParts.Edit(Part, CutPartField.Length, 10.35, 12.345, 0.005).Part);
        Assert.Null(CutParts.Edit(Part, CutPartField.End, 12.36, 12.345, 0.005).Part);
    }
}
