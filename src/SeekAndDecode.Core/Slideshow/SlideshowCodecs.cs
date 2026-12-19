using System.Globalization;
using SeekAndDecode.Core.Conversion;

namespace SeekAndDecode.Core.Slideshow;

/// <summary>The video codecs a slideshow can write: the video functions of the conversion catalog (spec/57, decisions M5e-2, M5e-3).</summary>
public static class SlideshowCodecs
{
    public static readonly IReadOnlyList<ConversionFunction> All =
        [.. ConversionCatalog.All.Where(f => f is HapFunction or ProResFunction or Mp4Function)];

    public static ConversionFunction? Find(string? id) => All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));

    /// <summary>The codec and its option keep an alpha channel: HAP Alpha, ProRes 4444 / 4444 XQ.</summary>
    public static bool KeepsAlpha(SlideshowOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return Find(output.VideoFunction) switch
        {
            HapFunction hap => hap.KeepsAlpha,
            ProResFunction => ProResFunction.ProfileKeepsAlpha(output.CodecOptions.Normalized().ProResProfile),
            _ => false,
        };
    }

    /// <summary>Every codec offered carries sound (PCM in .mov, AAC in .mp4); kept as a rule for later codecs (spec/57).</summary>
    public static bool CarriesAudio(SlideshowOutput output) => Find(output?.VideoFunction) is not null;

    /// <summary>The size steps of the encoder: HAP 4 x 4, H.264 / H.265 2 x 2, ProRes 422 an even width.</summary>
    public static (int X, int Y) SizeStep(SlideshowOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return Find(output.VideoFunction) switch
        {
            HapFunction => (4, 4),
            Mp4Function => (2, 2),
            ProResFunction => KeepsAlpha(output) ? (1, 1) : (2, 1),
            _ => (1, 1),
        };
    }

    /// <summary>Why the canvas does not suit the codec, or null; the canvas is never padded silently (spec/57: no silent changes).</summary>
    public static string? SizeProblem(SlideshowOutput output)
    {
        var (x, y) = SizeStep(output);
        if (output.Width % x == 0 && output.Height % y == 0)
        {
            return null;
        }

        var label = Find(output.VideoFunction)?.Label ?? output.VideoFunction;
        var rule = (x, y) switch
        {
            (4, 4) => "width and height in multiples of 4",
            (2, 2) => "an even width and height",
            _ => "an even width",
        };
        var fixedSize = Fit(output.Width, output.Height, x, y);
        return string.Create(CultureInfo.InvariantCulture, $"{label} needs {rule}: use {fixedSize.Width} x {fixedSize.Height}.");
    }

    /// <summary>The size rounded up to the codec's steps ("Use first item" and the size message).</summary>
    public static (int Width, int Height) Fit(int width, int height, int stepX, int stepY) =>
        ((width + stepX - 1) / stepX * stepX, (height + stepY - 1) / stepY * stepY);
}
