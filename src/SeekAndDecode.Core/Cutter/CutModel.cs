using System.Text.Json.Serialization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Cutter;

/// <summary>What happens between two kept parts (spec/59 "Joins").</summary>
public enum CutJoinKind
{
    Cut,
    Crossfade,

    /// <summary>The part before fades out, then the next one fades in.</summary>
    FadeOutIn,
}

/// <summary>A join: its kind and its seconds (the crossfade, or the fade out and fade in). Values of the other kinds are kept but not used.</summary>
public sealed record CutJoin(CutJoinKind Kind = CutJoinKind.Cut, double CrossfadeSeconds = 1, double FadeOutSeconds = 0.5, double FadeInSeconds = 0.5)
{
    public static CutJoin Cut { get; } = new();
}

/// <summary>
/// A kept part of the source: from <see cref="Start"/> to <see cref="End"/> (exclusive), seconds since the first frame of the file
/// (spec/59: marks are timestamps, shown as frames). <see cref="JoinAfter"/> overrides the join that FOLLOWS the part (null = the default join).
/// </summary>
public sealed record CutPart(double Start, double End, CutJoin? JoinAfter = null)
{
    [JsonIgnore]
    public double Length => End - Start;
}

/// <summary>The joins and fades of the result (spec/59).</summary>
public sealed record CutJoins
{
    /// <summary>Fade in at the start of the result (or of every file with "Each part as its own file"); 0 = off.</summary>
    public double FadeInSeconds { get; init; }

    /// <summary>Fade out at the end of the result (or of every file); 0 = off.</summary>
    public double FadeOutSeconds { get; init; }

    /// <summary>The join between parts that have no override.</summary>
    public CutJoin Default { get; init; } = CutJoin.Cut;
}

/// <summary>What the Cutter needs to know about its file, from the analysis (spec/40).</summary>
public sealed record CutSource
{
    public required string Path { get; init; }

    public MediaKind Kind { get; init; }

    /// <summary>Seconds; null when the analysis does not know it.</summary>
    public double? DurationSeconds { get; init; }

    /// <summary>The rate of a video (its average for variable frame rate); the output's rate.</summary>
    public FrameRate? Rate { get; init; }

    public bool IsVariableFrameRate { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public bool HasAlpha { get; init; }

    public bool HasAudio { get; init; }

    /// <summary>Audio tracks in the file (0 without sound).</summary>
    public int AudioTracks { get; init; }

    /// <summary>Display names of the codecs (spec/30), e.g. "HAP Q", "ProRes 422 HQ", "PCM 24-bit".</summary>
    public string? VideoCodec { get; init; }

    public string? AudioCodec { get; init; }

    public int? SampleRate { get; init; }

    /// <summary>
    /// Seconds from the start ffmpeg counts <c>-ss</c> from (the container's start time) to the first video frame, which the marks count from
    /// (spec/50: the timecode starts at the first frame). 0 for sound, set from the Frame viewer engine for a video.
    /// </summary>
    public double SeekOffset { get; init; }

    /// <summary>The source from a listed file's analysis; null when it is not a finished analysis of a video or an audio file.</summary>
    public static CutSource? From(string path, MediaProbeState state, MediaInfo? info)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (state != MediaProbeState.Done || info is null || info.Kind is not (MediaKind.Video or MediaKind.Audio))
        {
            return null;
        }

        FrameRate? rate = null;
        if (info.Kind == MediaKind.Video)
        {
            // Variable frame rate: the nominal rate is the clock the frames sit on (the average would merge neighbouring frames).
            if (info.IsVariableFrameRate && info.NominalFrameRate is { } nominal
                && FrameRate.TryParse(Math.Round(nominal, 3).ToString(System.Globalization.CultureInfo.InvariantCulture), out var clock))
            {
                rate = clock;
            }
            else if (FrameRate.TryParse(info.FrameRateFraction, out var fraction))
            {
                rate = fraction;
            }
            else if (info.FrameRate is { } fps && FrameRate.TryParse(Math.Round(fps, 3).ToString(System.Globalization.CultureInfo.InvariantCulture), out var rounded))
            {
                rate = rounded;
            }
        }

        return new CutSource
        {
            Path = path,
            Kind = info.Kind,
            DurationSeconds = info.DurationSeconds,
            Rate = rate,
            IsVariableFrameRate = info.IsVariableFrameRate,
            Width = info.Width ?? 0,
            Height = info.Height ?? 0,
            HasAlpha = info.HasAlpha == true,
            HasAudio = info.HasAudio,
            AudioTracks = info.HasAudio ? 1 + info.OtherAudioTracks.Count : 0,
            VideoCodec = info.VideoCodec,
            AudioCodec = info.AudioCodec,
            SampleRate = info.SampleRate,
        };
    }
}
