using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Cutter;

public sealed class CutterPageTests
{
    private static readonly CutSource Clip = new() { Path = @"C:\in\clip.mov", Kind = MediaKind.Video, DurationSeconds = 20, Rate = new FrameRate(25, 1) };

    private static readonly CutSource Song = new() { Path = @"C:\in\song.wav", Kind = MediaKind.Audio, DurationSeconds = 200 };

    [Fact]
    public void Times_are_frames_for_video_and_hundredths_for_sound()
    {
        Assert.Equal("00:00:01:12", CutterPage.Time(1.48, Clip));
        Assert.Equal("00:03:20:13", CutterPage.Time(200.125, Song));
        Assert.Equal("01:00:00:00", CutterPage.Time(3600, Song));
        Assert.Equal("00:00:01:00", CutterPage.Time(1.001, Clip with { Rate = new FrameRate(30000, 1001) }));
        Assert.Equal("-", CutterPage.Time(double.NaN, Clip));
    }

    [Fact]
    public void The_name_is_proposed_from_the_source_and_the_suffix()
    {
        Assert.Equal("clip_cut", CutterPage.ProposedName(Clip.Path, "_cut"));
        Assert.Equal("clip", CutterPage.ProposedName(Clip.Path, ""));
    }

    [Fact]
    public void File_names_get_the_extension_once_and_part_numbers()
    {
        Assert.Equal("clip_cut.mov", CutterPage.FileName("clip_cut", ".mov"));
        Assert.Equal("clip_cut.mov", CutterPage.FileName(" clip_cut.MOV ", ".mov"));
        Assert.Equal("clip_cut_part01.mov", CutterPage.FileName("clip_cut", ".mov", 0));
        Assert.Equal("clip_cut_part12.mov", CutterPage.FileName("clip_cut.mov", ".mov", 11));
    }

    [Fact]
    public void Output_paths_are_one_or_one_per_part()
    {
        Assert.Equal([@"D:\out\a.mov"], CutterPage.OutputPaths(@"D:\out", "a", ".mov", 3, eachPart: false));
        Assert.Equal([@"D:\out\a_part01.mov", @"D:\out\a_part02.mov"], CutterPage.OutputPaths(@"D:\out", "a", ".mov", 2, eachPart: true));
    }

    [Fact]
    public void The_folder_is_the_source_folder_or_the_chosen_one()
    {
        Assert.Equal(@"C:\in", CutterPage.Folder(Clip.Path, saveInSourceFolder: true, @"D:\x"));
        Assert.Equal(@"D:\x", CutterPage.Folder(Clip.Path, saveInSourceFolder: false, @" D:\x "));
        Assert.Null(CutterPage.Folder(Clip.Path, saveInSourceFolder: false, "  "));
    }

    [Fact]
    public void The_source_is_never_an_output()
    {
        Assert.Equal(CutterPage.ReplacesSource, CutterPage.ReplacesTheSource(Clip.Path, [@"c:\IN\clip.mov"]));
        Assert.Null(CutterPage.ReplacesTheSource(Clip.Path, [@"C:\in\clip_cut.mov"]));
    }

    [Fact]
    public void The_summary_counts_parts_or_files()
    {
        var parts = new[] { new CutPart(1, 5), new CutPart(8, 12) };
        var joined = CutTimelineBuilder.Build(Clip, parts, new CutJoins(), Clip.Rate, eachPart: false);
        var each = CutTimelineBuilder.Build(Clip, parts, new CutJoins(), Clip.Rate, eachPart: true);

        Assert.Equal("2 parts  ·  total 00:00:08:00", CutterPage.Summary(joined, Clip));
        Assert.Equal("2 files  ·  00:00:08:00 in all", CutterPage.Summary(each, Clip));
        Assert.Equal("", CutterPage.Summary(CutTimelineBuilder.Build(Clip, [], new CutJoins(), Clip.Rate, false), Clip));
    }

    [Fact]
    public void Sound_steps_stay_inside_the_file()
    {
        Assert.Equal(0.01, CutterPage.AudioStep(shift: false));
        Assert.Equal(1, CutterPage.AudioStep(shift: true));
        Assert.Equal(5.01, CutterPage.Step(5, 0.01, 1, 200), 9);
        Assert.Equal(0, CutterPage.Step(0.5, 1, -1, 200));
        Assert.Equal(200, CutterPage.Step(199.5, 1, 1, 200));
    }

    [Fact]
    public void Settings_saved_with_the_removed_fast_mode_still_load()
    {
        var json = SettingsCodec.Encode(new AppSettings { Cutter = new CutterSettings { Export = new CutExport { EachPart = true } } })
            .Replace("\"eachPart\": true", "\"mode\": \"Fast\", \"eachPart\": true", StringComparison.Ordinal);
        Assert.Contains("\"mode\": \"Fast\"", json, StringComparison.Ordinal);

        var decoded = SettingsCodec.Decode(json);

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.True(decoded.Settings!.Cutter.Export.EachPart);
    }

    [Fact]
    public void Settings_out_of_range_become_safe()
    {
        var bad = new CutterSettings
        {
            Joins = new CutJoins { FadeInSeconds = double.NaN, FadeOutSeconds = -3, Default = new CutJoin((CutJoinKind)99, double.PositiveInfinity, 1e9, 0.2) },
            Suffix = null!,
            OutputFolder = new string('x', 2000),
        }.Normalized();

        Assert.Equal(0, bad.Joins.FadeInSeconds);
        Assert.Equal(0, bad.Joins.FadeOutSeconds);
        Assert.Equal(CutJoinKind.Cut, bad.Joins.Default.Kind);
        Assert.Equal(1, bad.Joins.Default.CrossfadeSeconds);
        Assert.Equal(SlideshowSettings.MaxSeconds, bad.Joins.Default.FadeOutSeconds);
        Assert.Equal(CutExport.DefaultSuffix, bad.Suffix);
        Assert.Equal(CutterSettings.MaxFolderLength, bad.OutputFolder.Length);
    }

    [Fact]
    public void Settings_survive_the_file()
    {
        var settings = new AppSettings
        {
            Cutter = new CutterSettings
            {
                Joins = new CutJoins { FadeInSeconds = 1.5, Default = new CutJoin(CutJoinKind.Crossfade, 0.8) },
                Export = new CutExport { EachPart = true, SameAsSource = false, AllAudioTracks = true },
                SaveInSourceFolder = false,
                OutputFolder = @"D:\cuts",
                Suffix = "_short",
                ShowVideoWaveform = true,
            },
        };

        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings));

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.Equal(settings.Cutter, decoded.Settings!.Cutter);
    }

    [Fact]
    public void The_preview_is_an_mpv_edl_with_each_path_counted_in_bytes()
    {
        var path = @"C:\in\a,b;c è.mp4";

        var url = CutterPage.PreviewUrl(path, [(1.5, 2), (0.25, 0.1234567), (3, 0)]);

        Assert.Equal(@"edl://%18%C:\in\a,b;c è.mp4,start=1.5,length=2;%18%C:\in\a,b;c è.mp4,start=0.25,length=0.123457", url);
        Assert.Equal("edl://%8%C:\\x.wav,start=0,length=1", CutterPage.PreviewUrl(@"C:\x.wav", [(-0.01, 1)]));
    }

    [Theory]
    [InlineData(MediaKind.Video, true)]
    [InlineData(MediaKind.Audio, true)]
    [InlineData(MediaKind.Image, false)]
    public void Video_and_audio_rows_can_be_sent_to_the_cutter(MediaKind kind, bool enabled)
    {
        var send = CutterPage.Send(kind);

        Assert.Equal(enabled, send.IsEnabled);
        Assert.Equal(enabled ? CutterPage.SendTip : CutterPage.NoSoundOrVideoTip, send.Tip);
    }
}
