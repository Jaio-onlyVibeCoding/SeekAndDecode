using System.Globalization;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Conversion;

/// <summary>
/// A generous estimate of the size of an output, for the free-space check before a job (spec/70). It errs on the large side; the check also
/// keeps a fixed reserve so that the disk never fills completely.
/// </summary>
public static class OutputSizeEstimate
{
    /// <summary>Always left free on the destination, also when the size cannot be estimated.</summary>
    public const long ReserveBytes = 100L * 1024 * 1024;

    /// <summary>ProRes bit rates at 1920x1080 29.97 (Apple ProRes white paper), Mbit/s, by profile number.</summary>
    private static readonly double[] ProResMbps = [45, 102, 147, 220, 330, 500];

    private const double ReferencePixelsPerSecond = 1920.0 * 1080 * 30000 / 1001;
    private const double DefaultMp4Bps = 20_000_000;

    /// <summary>
    /// Bytes a slideshow needs with its steps: the output plus every intermediate group file (lossless FFV1, about 2 bytes a pixel, and float
    /// stereo sound), all counted although a level is deleted once the next one is written.
    /// </summary>
    public static long? Bytes(SlideshowJob job, IReadOnlyList<Slideshow.SlideshowStep> steps)
    {
        ArgumentNullException.ThrowIfNull(job);
        return WithGroups(Bytes(job), job.Output, steps, 1);
    }

    /// <summary>
    /// Bytes a cut needs (spec/59). Its output like a slideshow's, plus any group files.
    /// </summary>
    public static long? Bytes(CutJob job, IReadOnlyList<Slideshow.SlideshowStep> steps)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(steps);
        var output = Cutter.CutFormats.Effective(job.Source, job.Export);
        var tracks = Cutter.CutCommandBuilder.Tracks(job.Source, job.Export);
        return WithGroups(job.WorkSeconds is { } seconds ? Bytes(output, seconds, tracks) : null, output, steps, tracks);
    }

    /// <summary>
    /// The output plus every intermediate group file (lossless FFV1, about 2 bytes a pixel, and float stereo sound per track), all counted
    /// although a level is deleted once the next one is written.
    /// </summary>
    private static long? WithGroups(long? bytes, Slideshow.SlideshowOutput output, IReadOnlyList<Slideshow.SlideshowStep> steps, int tracks)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (bytes is not { } total)
        {
            return null;
        }

        var pixels = (double)output.Width * output.Height;
        var groups = steps.Where(s => !s.IsFinal).Sum(s => ((s.Command.FrameCount ?? 0) * pixels * 2) + (s.Command.DurationSeconds * output.SampleRate * 2 * 4 * tracks));
        return total + (long)Math.Ceiling(groups);
    }

    /// <summary>Bytes a slideshow may take (spec/57): its length at the canvas size and rate, sound as 16-bit stereo PCM or the chosen bit rate.</summary>
    public static long? Bytes(SlideshowJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.WorkSeconds is { } seconds ? Bytes(job.Output, seconds, 1) : null;
    }

    /// <summary>Bytes <paramref name="seconds"/> of an output may take, with <paramref name="tracks"/> sound tracks in a video.</summary>
    public static long Bytes(Slideshow.SlideshowOutput output, double seconds, int tracks)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (output.Kind == Slideshow.SlideshowOutputKind.Audio)
        {
            return (long)Math.Ceiling(seconds * output.AudioFormat switch
            {
                Slideshow.SlideshowAudioFormat.Mp3 => output.Mp3Kbps * 1000 / 8.0,
                Slideshow.SlideshowAudioFormat.Aac => output.AacKbps * 1000 / 8.0,
                _ => output.SampleRate * 2.0 * (output.WavBits >= 24 ? 3 : 2),
            });
        }

        var options = output.CodecOptions.Normalized();
        var pixels = (double)(output.Width + 4) * (output.Height + 4);
        var frames = seconds * output.Rate.Value;
        var video = output.VideoFunction switch
        {
            HapFunction.Hap => pixels * frames * 0.5,
            HapFunction.HapAlpha or HapFunction.HapQ => pixels * frames,
            "prores" => pixels * output.Rate.Value * seconds / ReferencePixelsPerSecond * ProResMbps[(int)options.ProResProfile] * 1_000_000 / 8,
            _ => seconds * DefaultMp4Bps / 8,
        };
        var audio = !output.EmbedAudio ? 0
            : output.VideoFunction is Mp4Function.H264 or Mp4Function.H265 ? seconds * Mp4Settings.AudioKbps(options.Mp4Quality) * 1000 / 8
            : seconds * output.SampleRate * 2.0 * 2;
        return (long)Math.Ceiling(video + (audio * Math.Max(1, tracks)));
    }

    /// <summary>Bytes the output may take; null when the job does not say enough.</summary>
    public static long? Bytes(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Sources.Count == 0)
        {
            return null;
        }

        var info = job.Sources[0].Info;
        var options = job.Options.Normalized();
        var still = info.Kind == MediaKind.Image;
        double? seconds = still ? options.ImageFrameCount() / options.ImageRate.Value : info.DurationSeconds;
        double? fps = still ? options.ImageRate.Value : info.FrameRate;
        double? pixels = info.Width is { } w && info.Height is { } h ? (double)(w + 4) * (h + 4) : null;
        double? frames = still ? options.ImageFrameCount() : info.DurationFrames ?? seconds * fps;

        double? video = job.FunctionId switch
        {
            HapFunction.Hap => pixels * frames * 0.5,
            HapFunction.HapAlpha or HapFunction.HapQ => pixels * frames,
            "prores" => pixels * fps * seconds / ReferencePixelsPerSecond * ProResMbps[(int)options.ProResProfile] * 1_000_000 / 8,
            Mp4Function.H264 or Mp4Function.H265 => seconds * Math.Max(info.Bitrate ?? 0, DefaultMp4Bps) / 8,
            StillImageFunction.Png or StillImageFunction.Tiff => pixels * 8,
            _ => 0,
        };

        var audio = still ? 0 : AudioBytes(job, info, seconds);
        return video is { } v && audio is { } a ? (long)Math.Ceiling(v + a) : null;
    }

    /// <summary>The free-space check: null when there is room, else the message for the job.</summary>
    public static string? CheckFreeSpace(long? needed, long? free, string folder)
    {
        if (free is not { } available)
        {
            return null;
        }

        var required = (needed ?? 0) + ReserveBytes;
        return available >= required
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"Not enough free space in {folder}: about {Size(required)} needed, {Size(available)} free.");
    }

    private static double? AudioBytes(ConversionJob job, Media.MediaInfo info, double? seconds)
    {
        if (!info.HasAudio || job.FunctionId is StillImageFunction.Png or StillImageFunction.Tiff)
        {
            return 0;
        }

        if (seconds is not { } s)
        {
            return null;
        }

        var tracks = 1 + info.OtherAudioTracks.Count;
        var keepsAll = job.FunctionId == "wav"
            ? job.AudioTrack is null && job.Options.WavAudioTracks == WavAudioTracks.AllInOne
            : job.Options.VideoAudioTracks == VideoAudioTracks.All;
        var count = keepsAll ? tracks : 1;
        if (job.FunctionId is Mp4Function.H264 or Mp4Function.H265)
        {
            return s * count * Mp4Settings.AudioKbps(job.Options.Mp4Quality) * 1000 / 8;
        }

        // PCM: up to 4 bytes per sample, the first track's rate and channels for every track.
        return s * count * (info.SampleRate ?? 48_000) * (info.AudioChannels ?? 2) * 4;
    }

    /// <summary>"1.2 GB", "43 MB": the size text of the free-space messages and the Timecoder summary.</summary>
    public static string Size(long bytes) => bytes >= 1L << 30
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(bytes / (double)(1L << 20)):0} MB");
}
