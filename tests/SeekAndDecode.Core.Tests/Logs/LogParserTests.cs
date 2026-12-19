using SeekAndDecode.Core.Logs;

namespace SeekAndDecode.Core.Tests.Logs;

public class LogParserTests
{
    private const string Sample =
        "2026-11-04 12:00:00.123 +01:00 [INFO ] 4242 Seek and Decode starting.\r\n"
        + "2026-11-04 12:00:01.000 +01:00 [WARN ] 4242 Import: 2 files skipped.\r\n"
        + "2026-11-04 12:00:02.500 +01:00 [ERROR] 4242 Rename failed.\r\n"
        + "    System.IO.IOException: The process cannot access the file\r\n"
        + "       at SeekAndDecode.Infrastructure.IO.FileRenamer.RenameOne()\r\n";

    [Fact]
    public void Entries_keep_time_level_and_the_lines_of_an_exception()
    {
        var entries = LogParser.Parse(Sample);

        Assert.Equal(3, entries.Count);
        Assert.Equal(new LogEntry("2026-11-04 12:00:00.123", LogSeverity.Info, "Seek and Decode starting."), entries[0]);
        Assert.Equal(LogSeverity.Warning, entries[1].Severity);
        Assert.Equal("WARN", entries[1].LevelText);
        Assert.Equal(
            "Rename failed.\nSystem.IO.IOException: The process cannot access the file\n   at SeekAndDecode.Infrastructure.IO.FileRenamer.RenameOne()",
            entries[2].Message);
        Assert.True(entries[2].IsError);
    }

    [Fact]
    public void A_tail_read_from_the_middle_of_the_file_drops_the_cut_lines()
    {
        var cut = "xception: half a line\r\n    at Somewhere()\r\n" + Sample;

        Assert.Equal(3, LogParser.Parse(cut).Count);
        Assert.Empty(LogParser.Parse("   at Somewhere()\r\n"));
        Assert.Empty(LogParser.Parse(""));
        Assert.Empty(LogParser.Parse(null));
    }

    [Theory]
    [InlineData(LogLevelFilter.All, "", 3)]
    [InlineData(LogLevelFilter.WarningsAndErrors, "", 2)]
    [InlineData(LogLevelFilter.Errors, "", 1)]
    [InlineData(LogLevelFilter.All, "skipped", 1)]
    [InlineData(LogLevelFilter.All, "IOEXCEPTION", 1)]
    [InlineData(LogLevelFilter.All, "rename process", 1)]
    [InlineData(LogLevelFilter.All, "rename starting", 0)]
    [InlineData(LogLevelFilter.All, "warn", 1)]
    [InlineData(LogLevelFilter.All, "12:00:01", 1)]
    [InlineData(LogLevelFilter.Errors, "skipped", 0)]
    public void Level_and_search_words_filter_the_entries(LogLevelFilter level, string search, int expected)
    {
        var words = LogEntry.SearchWords(search);

        Assert.Equal(expected, LogParser.Parse(Sample).Count(e => e.Matches(level, words)));
    }
}
