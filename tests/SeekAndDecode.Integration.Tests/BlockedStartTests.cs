using System.ComponentModel;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Integration.Tests;

/// <summary>A program Windows Security does not let start is explained, not left as a short system text (user bug 2026-11-15, decision R3-1).</summary>
public class BlockedStartTests
{
    private const string Ffmpeg = @"C:\Users\u\AppData\Local\SeekAndDecode\bin\9.0.2\ffmpeg.exe";

    [Theory]
    [InlineData(225, "reported a threat")]
    [InlineData(226, "reported a threat")]
    [InlineData(1260, "Smart App Control")]
    [InlineData(4551, "Smart App Control")]
    [InlineData(5, "access denied")]
    [InlineData(2, "ffmpeg.exe is missing")]
    public void Each_refused_start_says_what_happened_which_program_and_where_to_allow_it(int code, string expected)
    {
        var text = BlockedStart.Describe(new Win32Exception(code), Ffmpeg);

        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Contains("Protection history", text, StringComparison.Ordinal);
        Assert.Contains(Environment.NewLine + "Program   ffmpeg.exe" + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.EndsWith(@"Folder    C:\Users\u\AppData\Local\SeekAndDecode\bin\9.0.2", text, StringComparison.Ordinal);
        Assert.True(BlockedStart.IsBlocked(text));
    }

    [Fact]
    public void Other_errors_keep_the_system_text()
    {
        var error = new Win32Exception(193);

        Assert.Equal(error.Message, BlockedStart.Describe(error, Ffmpeg));
        Assert.False(BlockedStart.IsBlocked(error.Message));
        Assert.Equal("boom", BlockedStart.Describe(new IOException("boom"), Ffmpeg));
    }

    [Fact]
    public async Task A_bundled_tool_that_is_gone_is_explained_by_the_runners()
    {
        using var temp = new TempFolder();
        var missing = temp.Combine("ffprobe.exe");

        var result = await new ProcessRunner().RunAsync(new ProcessRequest(missing, ["-version"], TimeSpan.FromSeconds(5)), TestContext.Current.CancellationToken);
        Assert.Contains("ffprobe.exe is missing: Windows Security may have removed it", result.StartError, StringComparison.Ordinal);

        Assert.Null(StreamingProcess.TryStart(missing, [], null, out var error));
        Assert.Contains("ffprobe.exe is missing", error, StringComparison.Ordinal);
    }
}
