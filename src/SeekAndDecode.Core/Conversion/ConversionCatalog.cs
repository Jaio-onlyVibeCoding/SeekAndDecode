using System.Globalization;
using System.Text.RegularExpressions;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Conversion;

/// <summary>The functions offered by the Render Queue panel (spec/60), in the order they are listed.</summary>
public static class ConversionCatalog
{
    public static readonly IReadOnlyList<ConversionFunction> All =
    [
        new HapFunction(HapFunction.Hap),
        new HapFunction(HapFunction.HapAlpha),
        new HapFunction(HapFunction.HapQ),
        new ProResFunction(),
        new Mp4Function(Mp4Function.H264),
        new Mp4Function(Mp4Function.H265),
        new WavFunction(),
        new StillImageFunction(StillImageFunction.Png),
        new StillImageFunction(StillImageFunction.Tiff),
    ];

    public static ConversionFunction? Find(string? id) => All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));

    /// <summary>The tag of a converted row (spec/30): the target with its main option, e.g. "HAP Q", "ProRes 422 HQ", "MP4 Standard", "WAV".</summary>
    public static string Tag(string functionId, ConversionOptions options, ConversionSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var tag = functionId switch
        {
            "prores" => "ProRes " + ProResFunction.ProfileLabel(options.ProResProfile),
            Mp4Function.H264 => "MP4 " + options.Mp4Quality,
            Mp4Function.H265 => "MP4 H.265 " + options.Mp4Quality,
            _ => Find(functionId)?.Label ?? functionId,
        };

        // A new frame rate is part of what the file is (decision R2-8): "HAP Q 25 fps"
        return source is not null && Find(functionId)?.OptionGroups.Contains(OptionGroup.VideoFrameRate) == true
            && CommandParts.OutputRate(source, options.Normalized()) is { } rate
            ? $"{tag} {rate.Label} fps"
            : tag;
    }

    /// <summary>What kind of file a function writes.</summary>
    public static MediaKind OutputKind(string functionId) => Find(functionId)?.Category switch
    {
        FunctionCategory.Audio => MediaKind.Audio,
        FunctionCategory.Image => MediaKind.Image,
        _ => MediaKind.Video,
    };

    /// <summary>The functions that can convert this file (only compatible targets are offered, spec/60).</summary>
    public static IReadOnlyList<ConversionFunction> For(MediaInfo info) => [.. All.Where(f => f.Refusal(info) is null)];
}

/// <summary>The parts every command shares; kept here so the functions only say what differs.</summary>
internal static partial class CommandParts
{
    /// <summary>Paths are given to ffmpeg as files, never read as another protocol (the same as the analysis does).</summary>
    public const string FilePrefix = "file:";

    /// <summary>
    /// Before the input. <c>-n</c>: the temporary output never replaces an existing file (the runner picks a free name); the progress goes
    /// to stdout as key=value lines (spec/65 rule 8); info level keeps the hap encoder's chunk line.
    /// </summary>
    public static List<string> Start() => ["-hide_banner", "-nostdin", "-n", "-loglevel", "info", "-nostats", "-progress", "pipe:1"];

    public static void AddInput(List<string> args, string path, IEnumerable<string>? before = null)
    {
        if (before is not null)
        {
            args.AddRange(before);
        }

        args.AddRange(FfmpegInput.LiteralOptions(path));
        args.Add("-i");
        args.Add(FilePrefix + path);
    }

    public static void AddOutput(List<string> args, string muxer, string path)
    {
        args.Add("-f");
        args.Add(muxer);
        args.Add(FilePrefix + path);
    }

    /// <summary>The first real video stream: <c>V</c> leaves out cover art; an image is read as a video stream.</summary>
    public static string VideoMap(MediaInfo info) => info.Kind == MediaKind.Image ? "0:v:0" : "0:V:0";

    /// <summary>Audio for a video output: the first track or all of them (decision M5-3); <c>?</c> lets a file without audio through.</summary>
    public static IEnumerable<string> VideoAudioMap(ConversionSource source, ConversionOptions options) =>
        source.Info.Kind != MediaKind.Video || !source.Info.HasAudio
            ? []
            : ["-map", options.VideoAudioTracks == VideoAudioTracks.All ? "0:a?" : "0:a:0?"];

    /// <summary>
    /// Uncompressed PCM that keeps the source's depth when it is known (16 or less, 24, 32 float, 32), else 24-bit,
    /// which holds what a compressed track decodes to.
    /// </summary>
    public static string PcmCodec(MediaInfo info)
    {
        var match = info.AudioCodec is { } codec ? PcmName().Match(codec) : Match.Empty;
        int? bits = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : info.Kind == MediaKind.Audio ? info.BitDepth : null;
        var isFloat = match.Success && match.Groups[2].Success;
        return bits switch
        {
            null => "pcm_s24le",
            <= 16 => "pcm_s16le",
            <= 24 => "pcm_s24le",
            _ => isFloat ? "pcm_f32le" : "pcm_s32le",
        };
    }

    /// <summary>
    /// The video filters: alpha composited on black when the output drops it, then padding at the right and bottom to the sizes the
    /// encoder takes (decision M5-1). An unknown size gets the padding as an expression, which leaves an aligned picture as it is.
    /// </summary>
    public static (string? Filter, PixelSize? Size, List<string> Notes) Picture(MediaInfo info, int alignX, int alignY, bool keepsAlpha, string? alphaFormat)
    {
        var filters = new List<string>();
        var notes = new List<string>();
        if (!keepsAlpha && info.HasAlpha == true)
        {
            filters.Add("premultiply=inplace=1");
            notes.Add("The alpha channel is dropped: transparent parts become black.");
        }

        PixelSize? size = info.Width is { } w && info.Height is { } h ? new PixelSize(w, h) : null;
        if (size is { } known)
        {
            var padded = new PixelSize(Align(known.Width, alignX), Align(known.Height, alignY));
            if (padded != known)
            {
                if (keepsAlpha && alphaFormat is not null)
                {
                    filters.Add("format=" + alphaFormat);
                }

                filters.Add(string.Create(CultureInfo.InvariantCulture, $"pad={padded.Width}:{padded.Height}:0:0:color=black@0"));
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"Padded from {known.Width}x{known.Height} to {padded.Width}x{padded.Height} at the right and bottom ({(keepsAlpha ? "transparent" : "black")}): the encoder needs {SizeRule(alignX, alignY)}."));
                size = padded;
            }
        }
        else if (alignX > 1 || alignY > 1)
        {
            if (keepsAlpha && alphaFormat is not null)
            {
                filters.Add("format=" + alphaFormat);
            }

            filters.Add(string.Create(CultureInfo.InvariantCulture, $"pad=ceil(iw/{alignX})*{alignX}:ceil(ih/{alignY})*{alignY}:0:0:color=black@0"));
            notes.Add($"The picture size is not known: it is padded at the right and bottom if the encoder needs {SizeRule(alignX, alignY)}.");
        }

        return (filters.Count == 0 ? null : string.Join(',', filters), size, notes);
    }

    /// <summary>Same frame rate within this tolerance (like the highlight rules, spec/40).</summary>
    public const double RateTolerance = 0.01;

    /// <summary>
    /// The frame rate asked for a video source (decision R2-8): ffmpeg's fps filter first (fewer frames to pad when it drops some),
    /// frames dropped or repeated, the duration kept. Nothing when the source already has that rate, or for an image.
    /// </summary>
    public static string? WithRate(string? filter, ConversionSource source, ConversionOptions options, List<string> notes)
    {
        if (OutputRate(source, options) is not { } rate)
        {
            return filter;
        }

        var from = source.Info.FrameRate is { } known ? known.ToString("0.###", CultureInfo.InvariantCulture) + " fps" : "an unknown rate";
        notes.Add($"Frame rate from {from} to {rate.Label} fps: frames are dropped or repeated, the duration stays the same.");
        var fps = "fps=" + rate.Argument;
        return filter is null ? fps : fps + "," + filter;
    }

    /// <summary>The rate a video source is converted to, or null when it keeps its own.</summary>
    public static FrameRate? OutputRate(ConversionSource source, ConversionOptions options) =>
        source.Info.Kind == MediaKind.Video && options.VideoRate is { } rate
            && !(source.Info.FrameRate is { } current && Math.Abs(current - rate.Value) < RateTolerance)
            ? rate
            : null;

    public static void AddFilter(List<string> args, string? filter)
    {
        if (filter is not null)
        {
            args.Add("-vf");
            args.Add(filter);
        }
    }

    /// <summary>An image read again for every frame of a still video (spec/60 "Image to video").</summary>
    public static IEnumerable<string> StillLoop(ConversionOptions options) => ["-loop", "1", "-framerate", options.ImageRate.Argument];

    /// <summary>Adds the input; returns the expected frame count of a still video, null for a video source.</summary>
    public static long? AddPictureInput(List<string> args, ConversionSource source, ConversionOptions options)
    {
        if (source.Info.Kind == MediaKind.Image)
        {
            AddInput(args, source.Path, StillLoop(options));
            return options.ImageFrameCount();
        }

        AddInput(args, source.Path);
        return null;
    }

    /// <summary>A still video has an exact frame count and no audio; a video keeps its audio tracks as chosen.</summary>
    public static void AddFramesOrAudio(List<string> args, ConversionSource source, ConversionOptions options, long? stillFrames, string audioCodec, params string[] audioOptions)
    {
        if (stillFrames is { } frames)
        {
            args.Add("-frames:v");
            args.Add(frames.ToString(CultureInfo.InvariantCulture));
            args.Add("-an");
            return;
        }

        var audioMap = VideoAudioMap(source, options).ToList();
        if (audioMap.Count == 0)
        {
            args.Add("-an");
            return;
        }

        args.AddRange(audioMap);
        args.Add("-c:a");
        args.Add(audioCodec);
        args.AddRange(audioOptions);
    }

    /// <summary>The progress counts the frames written: a new frame rate changes how many there are (the duration stays).</summary>
    public static FfmpegCommand Command(List<string> args, IEnumerable<string> notes, ConversionSource source, ConversionOptions options, long? stillFrames)
    {
        var frames = stillFrames ?? (OutputRate(source, options) is { } rate
            ? source.Info.DurationSeconds is { } seconds ? (long)Math.Round(seconds * rate.Value, MidpointRounding.AwayFromZero) : null
            : source.Info.DurationFrames);
        return new(new EquatableArray<string>(args), new EquatableArray<string>(notes),
            stillFrames is { } still ? still / options.ImageRate.Value : source.Info.DurationSeconds,
            frames);
    }

    private static int Align(int value, int step) => step <= 1 ? value : (value + step - 1) / step * step;

    private static string SizeRule(int alignX, int alignY) => (alignX, alignY) switch
    {
        (4, 4) => "a width and height that are multiples of 4",
        (2, 2) => "an even width and height",
        (2, 1) => "an even width",
        _ => string.Create(CultureInfo.InvariantCulture, $"a width multiple of {alignX} and a height multiple of {alignY}"),
    };

    [GeneratedRegex(@"^PCM (\d+)-bit( float)?$")]
    private static partial Regex PcmName();
}

/// <summary>HAP, HAP Alpha, HAP Q: ffmpeg's hap encoder with the snappy compressor, in .mov, PCM audio (spec/60, decision 3).</summary>
public sealed class HapFunction : ConversionFunction
{
    public const string Hap = "hap";
    public const string HapAlpha = "hap_alpha";
    public const string HapQ = "hap_q";

    /// <summary>The tooltip of the HAP functions (spec/60).</summary>
    public const string EightBitTip = "HAP stores 8 bits per channel: 10-bit and deeper sources are converted to 8 bits.";

    public HapFunction(string format)
        : base(format, format switch { HapAlpha => "HAP Alpha", HapQ => "HAP Q", _ => "HAP" }, FunctionCategory.OutputCodecs, ".mov",
            [MediaKind.Video, MediaKind.Image], [OptionGroup.HapChunks, OptionGroup.ImageToVideo, OptionGroup.VideoFrameRate, OptionGroup.AudioTracks])
    {
    }

    public override bool KeepsAlpha => Id == HapAlpha;

    /// <summary>The encoder arguments, shared with the Slideshow builder (spec/57): snappy, so chunks work.</summary>
    public IReadOnlyList<string> EncoderArgs(int chunks) =>
        ["-c:v", "hap", "-format", Id, "-compressor", "snappy", "-chunks", chunks.ToString(CultureInfo.InvariantCulture)];

    public override FfmpegCommand Build(CommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = request.Source;
        var options = request.Options.Normalized();
        var args = CommandParts.Start();
        var stillFrames = CommandParts.AddPictureInput(args, source, options);
        var (filter, size, notes) = CommandParts.Picture(source.Info, 4, 4, KeepsAlpha, "rgba");
        filter = CommandParts.WithRate(filter, source, options, notes);
        args.AddRange(["-map", CommandParts.VideoMap(source.Info)]);
        CommandParts.AddFilter(args, filter);
        var requested = options.RequestedHapChunks;
        args.AddRange(EncoderArgs(requested));
        if (requested > 1 && size is { } known)
        {
            var used = HapChunks.Effective(requested, known);
            notes.Add(used == requested
                ? string.Create(CultureInfo.InvariantCulture, $"Chunks: {used}.")
                : string.Create(CultureInfo.InvariantCulture, $"Chunks: {requested} requested, {used} used (the chunks must divide the picture evenly)."));
        }

        CommandParts.AddFramesOrAudio(args, source, options, stillFrames, CommandParts.PcmCodec(source.Info));
        CommandParts.AddOutput(args, "mov", request.OutputPath);
        return CommandParts.Command(args, notes, source, options, stillFrames);
    }
}

/// <summary>ProRes with ffmpeg's prores_ks encoder, in .mov, PCM audio (spec/60).</summary>
public sealed class ProResFunction : ConversionFunction
{
    public const string ProRes = "prores";

    public ProResFunction()
        : base(ProRes, "ProRes", FunctionCategory.EditingCodecs, ".mov",
            [MediaKind.Video, MediaKind.Image], [OptionGroup.ProResProfile, OptionGroup.ImageToVideo, OptionGroup.VideoFrameRate, OptionGroup.AudioTracks])
    {
    }

    /// <summary>The 4444 profiles keep alpha; whether a given job does depends on its profile (<see cref="ProfileKeepsAlpha"/>).</summary>
    public override bool KeepsAlpha => true;

    public static bool ProfileKeepsAlpha(ProResProfile profile) => profile is ProResProfile.P4444 or ProResProfile.Xq;

    public static string ProfileLabel(ProResProfile profile) => profile switch
    {
        ProResProfile.Proxy => "Proxy",
        ProResProfile.Lt => "LT",
        ProResProfile.Standard => "422",
        ProResProfile.Hq => "422 HQ",
        ProResProfile.P4444 => "4444",
        _ => "4444 XQ",
    };

    /// <summary>The pixel format of a profile: 4:4:4 with alpha for 4444 / 4444 XQ, 4:2:2 otherwise, 10 bits.</summary>
    public static string PixelFormat(ProResProfile profile) => ProfileKeepsAlpha(profile) ? "yuva444p10le" : "yuv422p10le";

    /// <summary>The encoder arguments, shared with the Slideshow builder (spec/57).</summary>
    public static IReadOnlyList<string> EncoderArgs(ProResProfile profile) =>
        ["-c:v", "prores_ks", "-profile:v", ((int)profile).ToString(CultureInfo.InvariantCulture), "-vendor", "apl0", "-pix_fmt", PixelFormat(profile)];

    public override FfmpegCommand Build(CommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = request.Source;
        var options = request.Options.Normalized();
        var alpha = ProfileKeepsAlpha(options.ProResProfile);
        var pixelFormat = alpha ? "yuva444p10le" : "yuv422p10le";
        var args = CommandParts.Start();
        var stillFrames = CommandParts.AddPictureInput(args, source, options);

        // 4:2:2 halves the width of the colour: the width must be even.
        var (filter, _, notes) = CommandParts.Picture(source.Info, alpha ? 1 : 2, 1, alpha, pixelFormat);
        filter = CommandParts.WithRate(filter, source, options, notes);
        args.AddRange(["-map", CommandParts.VideoMap(source.Info)]);
        CommandParts.AddFilter(args, filter);
        args.AddRange(EncoderArgs(options.ProResProfile));
        CommandParts.AddFramesOrAudio(args, source, options, stillFrames, CommandParts.PcmCodec(source.Info));
        CommandParts.AddOutput(args, "mov", request.OutputPath);
        return CommandParts.Command(args, notes, source, options, stillFrames);
    }
}

/// <summary>MP4: H.264 (libx264) or H.265 (libx265) + AAC, two quality levels (spec/60, decisions 4 and M5e-2).</summary>
public sealed class Mp4Function : ConversionFunction
{
    public const string H264 = "mp4";
    public const string H265 = "mp4_h265";

    public Mp4Function()
        : this(H264)
    {
    }

    public Mp4Function(string id)
        : base(id, id == H265 ? "MP4 (H.265)" : "MP4 (H.264)", FunctionCategory.OutputCodecs, ".mp4",
            [MediaKind.Video, MediaKind.Image], [OptionGroup.Mp4Quality, OptionGroup.ImageToVideo, OptionGroup.VideoFrameRate, OptionGroup.AudioTracks])
    {
    }

    public bool IsH265 => Id == H265;

    /// <summary>The video encoder arguments of a level, shared with the Slideshow builder (spec/57).</summary>
    public IReadOnlyList<string> VideoCodecArgs(Mp4Quality quality) => IsH265
        ? ["-c:v", "libx265", "-preset", Mp4Settings.Preset, "-crf", Mp4Settings.H265Crf(quality).ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p", "-tag:v", "hvc1"]
        : ["-c:v", "libx264", "-preset", Mp4Settings.Preset, "-crf", Mp4Settings.Crf(quality).ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p"];

    public override FfmpegCommand Build(CommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = request.Source;
        var options = request.Options.Normalized();
        var args = CommandParts.Start();
        var stillFrames = CommandParts.AddPictureInput(args, source, options);
        var (filter, _, notes) = CommandParts.Picture(source.Info, 2, 2, keepsAlpha: false, alphaFormat: null);
        filter = CommandParts.WithRate(filter, source, options, notes);
        args.AddRange(["-map", CommandParts.VideoMap(source.Info)]);
        CommandParts.AddFilter(args, filter);
        args.AddRange(VideoCodecArgs(options.Mp4Quality));
        CommandParts.AddFramesOrAudio(args, source, options, stillFrames, "aac", "-b:a", Mp4Settings.AudioKbps(options.Mp4Quality).ToString(CultureInfo.InvariantCulture) + "k");
        args.AddRange(["-movflags", "+faststart"]);
        CommandParts.AddOutput(args, "mp4", request.OutputPath);
        return CommandParts.Command(args, notes, source, options, stillFrames);
    }
}

/// <summary>WAV: the audio of a video or an audio file as PCM, source sample rate kept; RF64 above 4 GB (spec/60, decision M5-3).</summary>
public sealed class WavFunction : ConversionFunction
{
    public const string NoAudio = "This file has no audio track";

    public WavFunction()
        : base("wav", "WAV", FunctionCategory.Audio, ".wav", [MediaKind.Video, MediaKind.Audio], [OptionGroup.AudioTracks])
    {
    }

    public override string? Refusal(MediaInfo info)
    {
        var refusal = base.Refusal(info);
        return refusal ?? (info.HasAudio ? null : NoAudio);
    }

    public override IReadOnlyList<OutputPart> Outputs(ConversionSource source, ConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        var tracks = source.AudioTrackCount;
        return options.WavAudioTracks == WavAudioTracks.OnePerTrack && tracks > 1
            ? [.. Enumerable.Range(0, tracks).Select(i => new OutputPart(string.Create(CultureInfo.InvariantCulture, $"_a{i + 1}"), i))]
            : [OutputPart.Whole];
    }

    public override FfmpegCommand Build(CommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = request.Source;
        var options = request.Options.Normalized();
        var args = CommandParts.Start();
        CommandParts.AddInput(args, source.Path);
        var notes = new List<string>();
        var tracks = source.AudioTrackCount;
        if (request.AudioTrack is { } track)
        {
            args.AddRange(["-map", string.Create(CultureInfo.InvariantCulture, $"0:a:{track}")]);
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"Audio track {track + 1} of {tracks}."));
        }
        else if (options.WavAudioTracks == WavAudioTracks.AllInOne && tracks > 1)
        {
            var inputs = string.Concat(Enumerable.Range(0, tracks).Select(i => string.Create(CultureInfo.InvariantCulture, $"[0:a:{i}]")));
            args.AddRange(["-filter_complex", string.Create(CultureInfo.InvariantCulture, $"{inputs}amerge=inputs={tracks}[a]"), "-map", "[a]"]);
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"The {tracks} audio tracks are merged into one WAV, channels in track order."));
        }
        else
        {
            args.AddRange(["-map", "0:a:0"]);
            if (tracks > 1)
            {
                notes.Add(string.Create(CultureInfo.InvariantCulture, $"Only the first of {tracks} audio tracks."));
            }
        }

        args.AddRange(["-vn", "-c:a", CommandParts.PcmCodec(source.Info), "-rf64", "auto"]);
        CommandParts.AddOutput(args, "wav", request.OutputPath);
        return CommandParts.Command(args, notes, source, options, null);
    }
}

/// <summary>PNG and TIFF from an image: lossless, alpha kept; one picture written to exactly the path given (spec/60).</summary>
public sealed class StillImageFunction : ConversionFunction
{
    public const string Png = "png";
    public const string Tiff = "tiff";

    public StillImageFunction(string id)
        : base(id, id == Png ? "PNG" : "TIFF", FunctionCategory.Image, id == Png ? ".png" : ".tif", [MediaKind.Image], [])
    {
    }

    public override bool KeepsAlpha => true;

    public override FfmpegCommand Build(CommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = request.Source;
        var args = CommandParts.Start();
        CommandParts.AddInput(args, source.Path);
        args.AddRange(["-map", "0:v:0", "-frames:v", "1"]);
        args.AddRange(Id == Png ? ["-c:v", "png"] : ["-c:v", "tiff", "-compression_algo", "lzw"]);

        // -update 1: the image2 writer takes the name as it is, so a % in it is not a sequence pattern.
        args.AddRange(["-update", "1"]);
        CommandParts.AddOutput(args, "image2", request.OutputPath);
        return new FfmpegCommand(new EquatableArray<string>(args), default, null, 1);
    }
}

/// <summary>The chunk count the hap encoder really uses: the largest count up to the one asked that divides the DXT blocks evenly.</summary>
public static class HapChunks
{
    public static int Effective(int requested, PixelSize size)
    {
        var count = Math.Clamp(requested, ConversionOptions.MinHapChunks, ConversionOptions.MaxHapChunks);
        var blocks = (long)(size.Width / 4) * (size.Height / 4);
        if (blocks <= 0)
        {
            return 1;
        }

        while (blocks % count != 0)
        {
            count--;
        }

        return count;
    }
}
