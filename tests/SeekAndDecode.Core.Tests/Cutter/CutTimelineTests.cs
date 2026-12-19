using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Tests.Cutter;

public sealed class CutTimelineTests
{
    private static readonly FrameRate Pal = new(25, 1);

    private static readonly CutSource Clip = new()
    {
        Path = @"C:\in\clip.mov",
        Kind = MediaKind.Video,
        DurationSeconds = 20,
        Rate = Pal,
        Width = 1920,
        Height = 1080,
        HasAudio = true,
        AudioTracks = 1,
    };

    private static readonly IReadOnlyList<CutPart> Three = [new CutPart(1, 5), new CutPart(8, 12), new CutPart(15, 18)];

    private static CutTimeline Build(IReadOnlyList<CutPart> parts, CutJoins? joins = null, bool eachPart = false, FrameRate? rate = null) =>
        CutTimelineBuilder.Build(Clip, parts, joins ?? new CutJoins(), rate ?? Pal, eachPart);

    [Fact]
    public void Cut_joins_put_the_parts_one_after_the_other()
    {
        var t = Build(Three);

        Assert.Equal([0, 4, 8], t.Entries.Select(e => e.Start));
        Assert.Equal([1, 8, 15], t.Entries.Select(e => e.Seek));
        Assert.Equal(11, t.TotalSeconds, 9);
        Assert.True(t.CanExport);
        Assert.Null(t.Blocker);
    }

    [Fact]
    public void A_crossfade_overlaps_the_parts_and_shortens_the_result()
    {
        var t = Build(Three, new CutJoins { Default = new CutJoin(CutJoinKind.Crossfade, 1) });

        Assert.Equal([0, 3, 6], t.Entries.Select(e => e.Start));
        Assert.Equal(9, t.TotalSeconds, 9);
        Assert.Equal([1, 1, 0], t.Entries.Select(e => e.CrossfadeAfter));
    }

    [Fact]
    public void Crossfades_go_to_the_frame_below()
    {
        var t = Build(Three, new CutJoins { Default = new CutJoin(CutJoinKind.Crossfade, 0.5) }, rate: new FrameRate(30000, 1001));

        // 0.5 s at 29.97 fps is 14.985 frames: 14 frames.
        Assert.Equal(14 * 1001 / 30000.0, t.Entries[0].CrossfadeAfter, 9);
    }

    [Fact]
    public void Fade_out_and_in_belong_to_the_parts_on_each_side()
    {
        var joins = new CutJoins { FadeInSeconds = 0.4, FadeOutSeconds = 0.6, Default = new CutJoin(CutJoinKind.FadeOutIn, FadeOutSeconds: 0.3, FadeInSeconds: 0.2) };

        var t = Build(Three, joins);

        Assert.Equal([0.4, 0.2, 0.2], t.Entries.Select(e => e.FadeIn));
        Assert.Equal([0.3, 0.3, 0.6], t.Entries.Select(e => e.FadeOut));
        Assert.Equal(11, t.TotalSeconds, 9);
    }

    [Fact]
    public void A_part_override_replaces_the_default_join_after_it()
    {
        IReadOnlyList<CutPart> parts = [Three[0] with { JoinAfter = new CutJoin(CutJoinKind.Crossfade, 2) }, Three[1], Three[2]];

        var t = Build(parts);

        Assert.Equal([CutJoinKind.Crossfade, CutJoinKind.Cut, CutJoinKind.Cut], t.Entries.Select(e => e.JoinAfter));
        Assert.Equal(9, t.TotalSeconds, 9);
    }

    [Fact]
    public void The_last_part_has_no_join_after_it()
    {
        IReadOnlyList<CutPart> parts = [Three[0], Three[1] with { JoinAfter = new CutJoin(CutJoinKind.Crossfade, 2) }];

        var t = Build(parts, new CutJoins { Default = new CutJoin(CutJoinKind.Crossfade, 1) });

        Assert.Equal([1, 0], t.Entries.Select(e => e.CrossfadeAfter));
        Assert.Equal(7, t.TotalSeconds, 9);
    }

    [Fact]
    public void A_transition_longer_than_its_part_blocks_the_queue()
    {
        IReadOnlyList<CutPart> parts = [new CutPart(0, 1), new CutPart(5, 6), new CutPart(9, 10)];

        var t = Build(parts, new CutJoins { Default = new CutJoin(CutJoinKind.Crossfade, 0.6) });

        // The middle part gets 0.6 s in and 0.6 s out of 1 s.
        Assert.Empty(t.Entries[0].Problems);
        Assert.Single(t.Entries[1].Problems);
        Assert.False(t.CanExport);
        Assert.StartsWith("Part 2: Transitions 1.2 s are longer than the part (1 s)", t.Blocker, StringComparison.Ordinal);
    }

    [Fact]
    public void Parts_outside_the_file_or_empty_and_negative_values_are_problems()
    {
        var t = Build([new CutPart(18, 21), new CutPart(3, 3)], new CutJoins { FadeInSeconds = -1 });

        Assert.Contains(t.Entries[0].Problems, p => p.StartsWith("It ends after the end of the file", StringComparison.Ordinal));
        Assert.Contains(t.Entries[0].Problems, p => p == "Fade in cannot be negative.");
        Assert.Contains(t.Entries[1].Problems, p => p.StartsWith("The part is empty", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_parts_the_queue_says_what_to_do()
    {
        var t = Build([]);

        Assert.False(t.CanExport);
        Assert.Equal(CutTimelineBuilder.NoPart, t.Blocker);
    }

    [Fact]
    public void Overlapping_parts_get_a_note_but_can_be_exported()
    {
        var t = Build([new CutPart(0, 5), new CutPart(4, 8)]);

        Assert.Equal("Overlaps part 2: that section is in the result twice.", Assert.Single(t.Entries[0].Notes));
        Assert.True(t.CanExport);
        Assert.Equal(9, t.TotalSeconds, 9);
    }

    [Fact]
    public void Each_part_as_its_own_file_has_no_joins_and_fades_on_every_file()
    {
        var joins = new CutJoins { FadeInSeconds = 0.5, FadeOutSeconds = 1, Default = new CutJoin(CutJoinKind.Crossfade, 1) };

        var t = Build(Three, joins, eachPart: true);

        Assert.All(t.Entries, e => Assert.Equal((0.5, 1.0, 0.0, 0.0), (e.FadeIn, e.FadeOut, e.CrossfadeAfter, e.Start)));
        Assert.Equal(11, t.TotalSeconds, 9);
    }

    [Fact]
    public void Lengths_go_to_whole_frames_of_a_video_and_stay_exact_for_sound()
    {
        IReadOnlyList<CutPart> parts = [new CutPart(1, 2.013)];

        Assert.Equal(1.0, Build(parts).Entries[0].Length, 9);
        Assert.Equal(1.013, CutTimelineBuilder.Build(Clip, parts, new CutJoins(), null, false).Entries[0].Length, 9);
    }

    [Fact]
    public void The_graph_reads_each_part_from_its_place_in_the_source()
    {
        var t = Build(Three, new CutJoins { Default = new CutJoin(CutJoinKind.Crossfade, 1) });

        var (segments, joins) = t.Graph(Clip, alphaTarget: false);

        Assert.Equal([1, 8, 15], segments.Select(s => s.Seek));
        Assert.Equal([4, 4, 3], segments.Select(s => s.Length));
        Assert.All(segments, s => Assert.Equal((Clip.Path, CanvasFill.PixelPerfect, FadeTarget.Black), (s.Path, s.Fill, s.FadesTo)));
        Assert.Equal([1, 1], joins.Select(j => j.Crossfade));

        var single = t.Graph(Clip, alphaTarget: true, only: 1);
        Assert.Equal(8, Assert.Single(single.Segments).Seek);
        Assert.Empty(single.Joins);
    }

    [Fact]
    public void A_source_comes_from_a_finished_analysis_of_a_video_or_sound()
    {
        var info = new MediaInfo
        {
            Kind = MediaKind.Video,
            FrameRateFraction = "30000/1001",
            DurationSeconds = 12,
            Width = 1280,
            Height = 720,
            HasAudio = true,
            OtherAudioTracks = new([ "a2", "a3" ]),
            VideoCodec = "HAP Q",
        };

        var source = CutSource.From(@"C:\in\a.mov", MediaProbeState.Done, info)!;

        Assert.Equal(new FrameRate(30000, 1001), source.Rate);
        Assert.Equal(3, source.AudioTracks);
        Assert.Equal("HAP Q", source.VideoCodec);
        Assert.Null(CutSource.From(@"C:\in\a.mov", MediaProbeState.Pending, info));
        Assert.Null(CutSource.From(@"C:\in\a.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image }));
        Assert.Null(CutSource.From(@"C:\in\b.wav", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Audio, HasAudio = true })!.Rate);
    }
}
