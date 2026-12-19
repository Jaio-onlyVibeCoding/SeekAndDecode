using System.Text.Json;
using SeekAndDecode.Core.Conversion;

namespace SeekAndDecode.Core.Tests.Conversion;

public class ConversionOptionsTests
{
    [Fact]
    public void Defaults_follow_the_spec()
    {
        var options = new ConversionOptions();

        Assert.False(options.HapChunksEnabled);
        Assert.Equal(1, options.RequestedHapChunks);
        Assert.Equal(4, options.HapChunkCount);
        Assert.Equal(Mp4Quality.Standard, options.Mp4Quality);
        Assert.Equal(ProResProfile.Hq, options.ProResProfile);
        Assert.Equal(1, options.ImageDurationSeconds);
        Assert.Equal(new FrameRate(25, 1), options.ImageRate);
        Assert.Equal(VideoAudioTracks.First, options.VideoAudioTracks);
        Assert.Equal(WavAudioTracks.First, options.WavAudioTracks);
        Assert.Equal(25, options.ImageFrameCount());
    }

    [Fact]
    public void Out_of_range_values_are_brought_back()
    {
        var options = new ConversionOptions
        {
            HapChunksEnabled = true,
            HapChunkCount = 500,
            ImageDurationSeconds = 0.01,
            ImageFrameRate = "abc",
            Mp4Quality = (Mp4Quality)9,
            ProResProfile = (ProResProfile)(-1),
            Version = 0,
        }.Normalized();

        Assert.Equal(64, options.HapChunkCount);
        Assert.Equal(64, options.RequestedHapChunks);
        Assert.Equal(0.1, options.ImageDurationSeconds);
        Assert.Equal("25", options.ImageFrameRate);
        Assert.Equal(Mp4Quality.Standard, options.Mp4Quality);
        Assert.Equal(ProResProfile.Hq, options.ProResProfile);
        Assert.Equal(ConversionOptions.CurrentVersion, options.Version);
        Assert.Equal(3600, (new ConversionOptions { ImageDurationSeconds = 1e9 }).Normalized().ImageDurationSeconds);
        Assert.Equal(1, (new ConversionOptions { HapChunksEnabled = true, HapChunkCount = 0 }).RequestedHapChunks);
    }

    [Theory]
    [InlineData(1, "25", 25)]
    [InlineData(0.1, "25", 3)]
    [InlineData(0.01, "25", 3)]
    [InlineData(0.1, "1", 1)]
    [InlineData(10, "23.976", 240)]
    [InlineData(3600, "60", 216000)]
    public void Image_frame_count_is_rounded_duration_times_rate_at_least_one(double seconds, string rate, long frames)
    {
        Assert.Equal(frames, new ConversionOptions { ImageDurationSeconds = seconds, ImageFrameRate = rate }.ImageFrameCount());
    }

    [Theory]
    [InlineData("23.976", 24000, 1001, "23.976")]
    [InlineData("29.97", 30000, 1001, "29.97")]
    [InlineData("59.94", 60000, 1001, "59.94")]
    [InlineData("24000/1001", 24000, 1001, "23.976")]
    [InlineData("25", 25, 1, "25")]
    [InlineData(" 12,5 ", 25, 2, "12.5")]
    [InlineData("12.5", 25, 2, "12.5")]
    [InlineData("48", 48, 1, "48")]
    [InlineData("1", 1, 1, "1")]
    [InlineData("240", 240, 1, "240")]
    [InlineData("120/4", 30, 1, "30")]
    public void Frame_rates_are_exact(string text, int numerator, int denominator, string label)
    {
        Assert.True(FrameRate.TryParse(text, out var rate));
        Assert.Equal(new FrameRate(numerator, denominator), rate);
        Assert.Equal(label, rate.Label);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("0.5")]
    [InlineData("241")]
    [InlineData("12.3456")]
    [InlineData("-25")]
    [InlineData("25/0")]
    [InlineData("fps")]
    [InlineData("1e3")]
    public void Bad_frame_rates_are_refused(string? text)
    {
        Assert.False(FrameRate.TryParse(text, out _));
    }

    [Fact]
    public void The_presets_are_the_eight_of_spec_60()
    {
        Assert.Equal(["23.976", "24", "25", "29.97", "30", "50", "59.94", "60"], FrameRate.Presets.Select(p => p.Label));
        Assert.Equal("30000/1001", FrameRate.Presets[3].Argument);
    }

    [Fact]
    public void Options_round_trip_through_json_with_their_version()
    {
        var options = new ConversionOptions { HapChunksEnabled = true, HapChunkCount = 8, ProResProfile = ProResProfile.Xq, WavAudioTracks = WavAudioTracks.OnePerTrack };

        var json = JsonSerializer.Serialize(options);

        Assert.Contains("\"Version\":1", json, StringComparison.Ordinal);
        Assert.Equal(options, JsonSerializer.Deserialize<ConversionOptions>(json));
    }
}
