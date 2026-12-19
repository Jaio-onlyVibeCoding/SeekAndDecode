using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Conversion;

public class ConversionCatalogTests
{
    [Fact]
    public void The_catalog_has_the_functions_of_spec_60_with_unique_ids()
    {
        Assert.Equal(["hap", "hap_alpha", "hap_q", "prores", "mp4", "mp4_h265", "wav", "png", "tiff"], ConversionCatalog.All.Select(f => f.Id));
        Assert.Equal(["HAP", "HAP Alpha", "HAP Q", "ProRes", "MP4 (H.264)", "MP4 (H.265)", "WAV", "PNG", "TIFF"], ConversionCatalog.All.Select(f => f.Label));
        Assert.Equal([".mov", ".mov", ".mov", ".mov", ".mp4", ".mp4", ".wav", ".png", ".tif"], ConversionCatalog.All.Select(f => f.Extension));
        Assert.Null(ConversionCatalog.Find("notchlc"));
    }

    [Fact]
    public void Only_compatible_targets_are_offered()
    {
        var video = new MediaInfo { Kind = MediaKind.Video, HasAudio = true };
        var silentVideo = new MediaInfo { Kind = MediaKind.Video };
        var audio = new MediaInfo { Kind = MediaKind.Audio, HasAudio = true };
        var image = new MediaInfo { Kind = MediaKind.Image };

        Assert.Equal(["hap", "hap_alpha", "hap_q", "prores", "mp4", "mp4_h265", "wav"], ConversionCatalog.For(video).Select(f => f.Id));
        Assert.Equal(["hap", "hap_alpha", "hap_q", "prores", "mp4", "mp4_h265"], ConversionCatalog.For(silentVideo).Select(f => f.Id));
        Assert.Equal(["wav"], ConversionCatalog.For(audio).Select(f => f.Id));
        Assert.Equal(["hap", "hap_alpha", "hap_q", "prores", "mp4", "mp4_h265", "png", "tiff"], ConversionCatalog.For(image).Select(f => f.Id));
        Assert.Equal(WavFunction.NoAudio, ConversionCatalog.Find("wav")!.Refusal(silentVideo));
        Assert.Equal("PNG does not take video files", ConversionCatalog.Find("png")!.Refusal(video));
    }

    [Fact]
    public void Option_groups_per_function()
    {
        Assert.Equal([OptionGroup.HapChunks, OptionGroup.ImageToVideo, OptionGroup.VideoFrameRate, OptionGroup.AudioTracks], ConversionCatalog.Find("hap_q")!.OptionGroups);
        Assert.Equal([OptionGroup.Mp4Quality, OptionGroup.ImageToVideo, OptionGroup.VideoFrameRate, OptionGroup.AudioTracks], ConversionCatalog.Find("mp4")!.OptionGroups);
        Assert.Equal(ConversionCatalog.Find("mp4")!.OptionGroups, ConversionCatalog.Find("mp4_h265")!.OptionGroups);
        Assert.Equal([OptionGroup.ProResProfile, OptionGroup.ImageToVideo, OptionGroup.VideoFrameRate, OptionGroup.AudioTracks], ConversionCatalog.Find("prores")!.OptionGroups);
        Assert.Equal([OptionGroup.AudioTracks], ConversionCatalog.Find("wav")!.OptionGroups);
        Assert.Empty(ConversionCatalog.Find("png")!.OptionGroups);
    }

    [Fact]
    public void Builders_are_pure()
    {
        var source = new ConversionSource(@"C:\a.mov", new MediaInfo { Kind = MediaKind.Video, Width = 640, Height = 360, HasAudio = true, DurationSeconds = 1 });
        foreach (var function in ConversionCatalog.All.Where(f => f.Refusal(source.Info) is null))
        {
            var request = new CommandRequest(source, new ConversionOptions(), @"C:\b.part");
            Assert.Equal(function.Build(request), function.Build(request));
        }
    }
}
