using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.Core.Settings;

/// <summary>
/// The Cutter page (spec/59): the last joins, export and output values. The file, the parts and the file name are not stored
/// (the name is proposed again from every file opened).
/// </summary>
public sealed record CutterSettings
{
    public const int MaxFolderLength = 1024;
    public const int MaxSuffixLength = 64;

    public CutJoins Joins { get; init; } = new();

    public CutExport Export { get; init; } = new();

    /// <summary>On by default, as in the Render Queue (decision M5f-7).</summary>
    public bool SaveInSourceFolder { get; init; } = true;

    public string OutputFolder { get; init; } = "";

    public string Suffix { get; init; } = CutExport.DefaultSuffix;

    /// <summary>The waveform under the bar of a video with sound (decision M5f-8); audio files always show it.</summary>
    public bool ShowVideoWaveform { get; init; }

    /// <summary>Values from an old or damaged file: unknown choices get the defaults, numbers are kept in range.</summary>
    public CutterSettings Normalized() => this with
    {
        Joins = Normalize(Joins),
        Export = Normalize(Export),
        OutputFolder = Cut(OutputFolder, MaxFolderLength),
        Suffix = Suffix is null ? CutExport.DefaultSuffix : Cut(Suffix, MaxSuffixLength),
    };

    public static CutJoins Normalize(CutJoins? joins)
    {
        var j = joins ?? new CutJoins();
        return j with
        {
            FadeInSeconds = Seconds(j.FadeInSeconds, 0),
            FadeOutSeconds = Seconds(j.FadeOutSeconds, 0),
            Default = Normalize(j.Default),
        };
    }

    public static CutJoin Normalize(CutJoin? join)
    {
        var defaults = CutJoin.Cut;
        var j = join ?? defaults;
        return j with
        {
            Kind = Enum.IsDefined(j.Kind) ? j.Kind : CutJoinKind.Cut,
            CrossfadeSeconds = Seconds(j.CrossfadeSeconds, defaults.CrossfadeSeconds),
            FadeOutSeconds = Seconds(j.FadeOutSeconds, defaults.FadeOutSeconds),
            FadeInSeconds = Seconds(j.FadeInSeconds, defaults.FadeInSeconds),
        };
    }

    public static CutExport Normalize(CutExport? export)
    {
        var e = export ?? new CutExport();
        return e with
        {
            Format = SlideshowSettings.Normalize(e.Format),
        };
    }

    private static string Cut(string? text, int max) => text is null ? "" : text.Length > max ? text[..max] : text;

    private static double Seconds(double value, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, SlideshowSettings.MaxSeconds) : fallback;
}
