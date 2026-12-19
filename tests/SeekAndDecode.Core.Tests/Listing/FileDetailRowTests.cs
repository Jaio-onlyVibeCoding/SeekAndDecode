using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>The lines of the Details windows split in columns (decision R3-1).</summary>
public class FileDetailRowTests
{
    [Theory]
    [InlineData(@"D:\Media\Sub\clip.mov", "clip.mov", @"D:\Media\Sub")]
    [InlineData(@"\\nas\share\Private", "Private", @"\\nas\share")]
    [InlineData(@"\\nas\share\Private\", "Private", @"\\nas\share")]
    [InlineData(@"\\nas\share", @"\\nas\share", "")]
    [InlineData(@"D:\", @"D:\", "")]
    public void A_path_is_split_into_name_and_folder(string path, string name, string folder)
    {
        var row = FileDetailRow.ForPath("", "access denied", path);

        Assert.Equal(name, row.Name);
        Assert.Equal(folder, row.Folder);
        Assert.Equal("access denied", row.What);
    }

    [Fact]
    public void A_note_has_only_its_text_and_the_whole_line_reads_back()
    {
        Assert.Equal(new FileDetailRow("", "... and 3 more", "", ""), FileDetailRow.Note("... and 3 more"));
        Assert.Equal("... and 3 more", FileDetailRow.Note("... and 3 more").ToString());
        Assert.Equal(@"10:00:00  new  D:\In\a.mov", FileDetailRow.ForPath("10:00:00", "new", @"D:\In\a.mov").ToString());
    }

    [Fact]
    public void A_skipped_entry_gives_its_reason_with_the_detail()
    {
        var row = new SkippedEntry(@"\\nas\share\doc.pdf", SkipReason.Unreadable, false, "the server said no").ToRow();

        Assert.Equal("doc.pdf", row.Name);
        Assert.Equal(@"\\nas\share", row.Folder);
        Assert.EndsWith("(the server said no)", row.What, StringComparison.Ordinal);
    }
}
