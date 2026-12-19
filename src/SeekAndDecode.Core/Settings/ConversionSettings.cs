using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Settings;

/// <summary>What the Render Queue panel remembers (spec/60): the target per type of file, the option values, the output rules, parallel jobs.</summary>
public sealed record ConversionSettings
{
    public const string DefaultVideoFunction = HapFunction.Hap;
    public const string DefaultImageFunction = StillImageFunction.Png;
    public const string DefaultAudioFunction = "wav";

    public string VideoFunction { get; init; } = DefaultVideoFunction;

    public string ImageFunction { get; init; } = DefaultImageFunction;

    public string AudioFunction { get; init; } = DefaultAudioFunction;

    public ConversionOptions Options { get; init; } = new();

    public OutputRules Output { get; init; } = new();

    /// <summary>1 by default, at most 4 (spec/60 "Parallel jobs").</summary>
    public int ParallelJobs { get; init; } = RenderQueueState.MinParallelJobs;

    /// <summary>Unknown functions go back to the defaults, values out of range are brought back.</summary>
    public ConversionSettings Normalized() => this with
    {
        VideoFunction = Valid(VideoFunction, Listing.MediaKind.Video, DefaultVideoFunction),
        ImageFunction = Valid(ImageFunction, Listing.MediaKind.Image, DefaultImageFunction),
        AudioFunction = Valid(AudioFunction, Listing.MediaKind.Audio, DefaultAudioFunction),
        Options = (Options ?? new ConversionOptions()).Normalized(),
        Output = (Output ?? new OutputRules()) with { Suffix = Output?.Suffix ?? "", Template = string.IsNullOrEmpty(Output?.Template) ? OutputRules.DefaultTemplate : Output.Template },
        ParallelJobs = Math.Clamp(ParallelJobs, RenderQueueState.MinParallelJobs, RenderQueueState.MaxParallelJobs),
    };

    public string FunctionFor(Listing.MediaKind kind) => kind switch
    {
        Listing.MediaKind.Video => VideoFunction,
        Listing.MediaKind.Image => ImageFunction,
        _ => AudioFunction,
    };

    public ConversionSettings WithFunction(Listing.MediaKind kind, string id) => kind switch
    {
        Listing.MediaKind.Video => this with { VideoFunction = id },
        Listing.MediaKind.Image => this with { ImageFunction = id },
        _ => this with { AudioFunction = id },
    };

    private static string Valid(string? id, Listing.MediaKind kind, string fallback) =>
        ConversionCatalog.Find(id) is { } function && function.Inputs.Contains(kind) ? function.Id : fallback;
}
