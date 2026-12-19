using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Conversion;

/// <summary>One file a conversion reads, with what its analysis found.</summary>
public sealed record ConversionSource(string Path, MediaInfo Info)
{
    /// <summary>Audio tracks in the file: the first one plus those listed after it.</summary>
    public int AudioTrackCount => Info.HasAudio ? 1 + Info.OtherAudioTracks.Count : 0;
}

/// <summary>What one ffmpeg run must produce.</summary>
/// <param name="Sources">1..N inputs (spec/65 rule 3); the functions of M5 read one.</param>
/// <param name="Options">The option values; normalised by the builders.</param>
/// <param name="OutputPath">The file ffmpeg writes: the temporary <c>.part</c> name, so the container is always named with <c>-f</c>.</param>
/// <param name="AudioTrack">"One WAV per track": the 0-based track this output takes.</param>
public sealed record CommandRequest(EquatableArray<ConversionSource> Sources, ConversionOptions Options, string OutputPath, int? AudioTrack = null)
{
    public CommandRequest(ConversionSource source, ConversionOptions options, string outputPath, int? audioTrack = null)
        : this(new EquatableArray<ConversionSource>([source]), options, outputPath, audioTrack)
    {
    }

    public ConversionSource Source => Sources[0];
}

/// <summary>
/// An ffmpeg command line built from a request (spec/65 rule 4), with what the job log should say about it
/// (padding, alpha dropped, chunks used) and what its progress is measured against.
/// </summary>
public sealed record FfmpegCommand(EquatableArray<string> Arguments, EquatableArray<string> Notes, double? DurationSeconds, long? FrameCount)
{
    /// <summary>The command as one line, for the log and the internal preview (quotes only around arguments that need them).</summary>
    public string Preview => string.Join(' ', Arguments.Select(a => a.Length == 0 || a.Any(c => char.IsWhiteSpace(c) || c == '"') ? "\"" + a.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"" : a));
}

/// <summary>
/// A conversion target in the catalog (spec/65 rule 1). Adding a format is adding one subclass to <see cref="ConversionCatalog"/> and its tests.
/// The command builder is pure: same request, same arguments.
/// </summary>
public abstract class ConversionFunction
{
    protected ConversionFunction(string id, string label, FunctionCategory category, string extension, IEnumerable<MediaKind> inputs, IEnumerable<OptionGroup> optionGroups)
    {
        Id = id;
        Label = label;
        Category = category;
        Extension = extension;
        Inputs = new EquatableArray<MediaKind>(inputs);
        OptionGroups = new EquatableArray<OptionGroup>(optionGroups);
    }

    /// <summary>Stable id, saved in jobs and presets.</summary>
    public string Id { get; }

    public string Label { get; }

    public FunctionCategory Category { get; }

    /// <summary>Extension of the output file, with the dot.</summary>
    public string Extension { get; }

    /// <summary>The kinds of file the function accepts (a file of such a kind can still be refused, see <see cref="Refusal"/>).</summary>
    public EquatableArray<MediaKind> Inputs { get; }

    public EquatableArray<OptionGroup> OptionGroups { get; }

    /// <summary>The function writes a picture with an alpha channel.</summary>
    public virtual bool KeepsAlpha => false;

    /// <summary>Null when the file can be converted with this function, else why not (a tooltip).</summary>
    public virtual string? Refusal(MediaInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return Inputs.Contains(info.Kind) ? null : $"{Label} does not take {KindName(info.Kind)} files";
    }

    /// <summary>The outputs of one source file: one, or one per audio track for "One WAV per track".</summary>
    public virtual IReadOnlyList<OutputPart> Outputs(ConversionSource source, ConversionOptions options) => [OutputPart.Whole];

    public abstract FfmpegCommand Build(CommandRequest request);

    private static string KindName(MediaKind kind) => kind switch
    {
        MediaKind.Video => "video",
        MediaKind.Image => "image",
        _ => "audio",
    };
}

/// <summary>One output of a source: its name suffix and, for one WAV per track, the track it takes.</summary>
public readonly record struct OutputPart(string NameSuffix, int? AudioTrack)
{
    public static readonly OutputPart Whole = new("", null);
}
