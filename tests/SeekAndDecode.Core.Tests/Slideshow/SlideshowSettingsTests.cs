using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Tests.Slideshow;

/// <summary>The remembered Slideshow Builder settings and its named presets (spec/57, decision M5e-5).</summary>
public class SlideshowSettingsTests
{
    [Fact]
    public void Settings_and_presets_come_back_as_they_were_saved()
    {
        var sequence = new SlideshowDefaults
        {
            ImageSeconds = 2.5, FadeInSeconds = 0.5, FadeOutSeconds = 1, CrossfadeSeconds = 0.75, CrossfadeShape = CrossfadeShape.DipToBackground,
            GapSeconds = 0, Fill = CanvasFill.ClipVertical, FadesTo = FadeTarget.Black,
        };
        var output = new SlideshowOutput
        {
            Width = 3840, Height = 2160, Rate = new FrameRate(30000, 1001), Background = null, VideoFunction = "prores",
            CodecOptions = new ConversionOptions { ProResProfile = ProResProfile.P4444 }, EmbedAudio = false, SampleRate = 96_000,
            AudioFormat = SlideshowAudioFormat.Mp3, WavBits = 24, Mp3Kbps = 192, AacKbps = 128, SkipItemsWithoutAudio = true,
        };
        var saved = new AppSettings
        {
            Slideshow = new SlideshowSettings
            {
                Sequence = sequence, Output = output, OutputFolder = @"D:\Shows",
                Presets = new([new SlideshowPreset("4K ProRes", sequence, output), new SlideshowPreset("Default", new SlideshowDefaults(), new SlideshowOutput())]),
            },
        };

        var read = SettingsCodec.Decode(SettingsCodec.Encode(saved)).Settings!.Slideshow;

        Assert.Equal(saved.Slideshow.Sequence, read.Sequence);
        Assert.Equal(saved.Slideshow.Output with { CodecOptions = read.Output.CodecOptions }, read.Output);
        Assert.Equal(ProResProfile.P4444, read.Output.CodecOptions.ProResProfile);
        Assert.Null(read.Output.Background);
        Assert.Equal(@"D:\Shows", read.OutputFolder);
        Assert.Equal(["4K ProRes", "Default"], read.Presets.Select(p => p.Name));
        Assert.Equal(sequence, read.Presets[0].Sequence);
        Assert.Equal(new FrameRate(30000, 1001), read.Presets[0].Output.Rate);
    }

    [Fact]
    public void Damaged_values_get_the_defaults_or_are_kept_in_range()
    {
        var damaged = new SlideshowSettings
        {
            Sequence = new SlideshowDefaults
            {
                ImageSeconds = double.NaN, FadeInSeconds = -3, CrossfadeSeconds = 1e9, CrossfadeShape = (CrossfadeShape)9, Fill = (CanvasFill)42, FadesTo = (FadeTarget)5,
            },
            Output = new SlideshowOutput
            {
                Kind = (SlideshowOutputKind)7, Width = 2, Height = 99_999, Rate = new FrameRate(1, 0), VideoFunction = "wav", SampleRate = 22_050,
                AudioFormat = (SlideshowAudioFormat)8, WavBits = 32, Mp3Kbps = 64, AacKbps = 999,
            },
            OutputFolder = new string('x', 2000),
            Presets = new([new SlideshowPreset("  ", new(), new()), new SlideshowPreset(" A ", new(), new()), new SlideshowPreset("a", new(), new()),
                new SlideshowPreset(new string('n', 80), new(), new())]),
        }.Normalized();

        Assert.Equal((SlideshowDefaults.DefaultImageSeconds, 0d, SlideshowSettings.MaxSeconds), (damaged.Sequence.ImageSeconds, damaged.Sequence.FadeInSeconds, damaged.Sequence.CrossfadeSeconds));
        Assert.Equal((CrossfadeShape.Dissolve, CanvasFill.Fit, FadeTarget.Transparent), (damaged.Sequence.CrossfadeShape, damaged.Sequence.Fill, damaged.Sequence.FadesTo));
        var o = damaged.Output;
        Assert.Equal((SlideshowOutputKind.Video, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas, FrameRate.Default), (o.Kind, o.Width, o.Height, o.Rate));
        Assert.Equal((HapFunction.Hap, 48_000, SlideshowAudioFormat.Wav, 16, 320, 256), (o.VideoFunction, o.SampleRate, o.AudioFormat, o.WavBits, o.Mp3Kbps, o.AacKbps));
        Assert.Equal(SlideshowSettings.MaxFolderLength, damaged.OutputFolder.Length);
        Assert.Equal(["A", new string('n', SlideshowSettings.MaxPresetNameLength)], damaged.Presets.Select(p => p.Name));
    }
}
