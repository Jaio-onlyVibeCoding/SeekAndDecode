using SeekAndDecode.Core.Tools;

namespace SeekAndDecode.Core.Tests.Tools;

public class ToolOutputParserTests
{
    private const string HapHelp = """
        Encoder hap [Vidvox Hap]:
            General capabilities: dr1 threads reorderedopaque
            Supported pixel formats: rgba
        Hap encoder AVOptions:
          -format            <int>        E..V....... (from 11 to 15) (default hap)
             hap             11           E..V....... Hap 1 (DXT1 textures)
          -compressor        <int>        E..V....... second-stage compressor (from 160 to 176) (default snappy)
             none            160          E..V....... None
             snappy          176          E..V....... Snappy
        """;

    [Theory]
    [InlineData("ffmpeg", "ffmpeg version 9.0.2-full_build-www.gyan.dev Copyright (c) 2000-2026 the FFmpeg developers\r\nbuilt with gcc", "9.0.2-full_build-www.gyan.dev")]
    [InlineData("ffprobe", "ffprobe version 9.0.2 Copyright", "9.0.2")]
    [InlineData("ffmpeg", "\n  ffmpeg version n7.1 Copyright", "n7.1")]
    public void Version_is_read_from_the_first_line(string tool, string output, string expected)
    {
        Assert.Equal(expected, ToolOutputParser.ParseVersion(tool, output));
    }

    [Theory]
    [InlineData("ffmpeg", null)]
    [InlineData("ffmpeg", "")]
    [InlineData("ffmpeg", "'ffmpeg' is not recognized as a command")]
    [InlineData("ffmpeg", "ffprobe version 9.0.2 Copyright")]
    [InlineData("ffmpeg", "line one\nffmpeg version 9.0.2")]
    public void Missing_or_foreign_version_returns_null(string tool, string? output)
    {
        Assert.Null(ToolOutputParser.ParseVersion(tool, output));
    }

    [Fact]
    public void Hap_with_snappy_is_detected()
    {
        Assert.Equal(new HapEncoderInfo(true, true), ToolOutputParser.ParseHapEncoderHelp(HapHelp));
    }

    [Fact]
    public void Hap_without_snappy_is_detected()
    {
        var help = HapHelp.Replace("     snappy          176          E..V....... Snappy", string.Empty, StringComparison.Ordinal);

        Assert.Equal(new HapEncoderInfo(true, false), ToolOutputParser.ParseHapEncoderHelp(help));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Codec 'hap' is not recognized by FFmpeg.")]
    public void Missing_hap_encoder_is_detected(string? output)
    {
        Assert.Equal(new HapEncoderInfo(false, false), ToolOutputParser.ParseHapEncoderHelp(output));
    }
}
