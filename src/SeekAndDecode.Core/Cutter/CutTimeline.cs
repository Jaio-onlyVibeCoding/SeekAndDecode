using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Cutter;

/// <summary>
/// A kept part placed in the output (spec/59): where it starts there, how long it is, the fades and crossfades it really gets and what is wrong with it.
/// <see cref="Seek"/> is where it is read in the source.
/// </summary>
public sealed record CutEntry(
    int Index,
    double Seek,
    double Start,
    double Length,
    double FadeIn,
    double FadeOut,
    double CrossfadeAfter,
    CutJoinKind JoinAfter,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Notes)
{
    public double End => Start + Length;
}

/// <summary>The parts placed in time, with every problem that blocks "Add to queue".</summary>
public sealed record CutTimeline(IReadOnlyList<CutEntry> Entries, double TotalSeconds, bool EachPart, IReadOnlyList<string> OutputProblems)
{
    public bool CanExport => OutputProblems.Count == 0 && Entries.Count > 0 && Entries.All(e => e.Problems.Count == 0);

    /// <summary>The first reason "Add to queue" is blocked, for its tooltip; null when it is not.</summary>
    public string? Blocker => (OutputProblems.Count > 0 ? OutputProblems[0] : null)
        ?? Entries.Where(e => e.Problems.Count > 0).Select(e => string.Create(CultureInfo.InvariantCulture, $"Part {e.Index + 1}: {e.Problems[0]}")).FirstOrDefault()
        ?? (Entries.Count == 0 ? CutTimelineBuilder.NoPart : null);

    /// <summary>
    /// The pieces for the shared segment builder (spec/57): the whole result, or with "Each part as its own file" the part at <paramref name="only"/>.
    /// </summary>
    public (IReadOnlyList<GraphSegment> Segments, IReadOnlyList<GraphJoin> Joins) Graph(CutSource source, bool alphaTarget, int? only = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        IReadOnlyList<CutEntry> entries = only is { } i ? [Entries[i]] : Entries;
        var segments = entries.Select(e => new GraphSegment(
            source.Path, source.Kind, source.HasAudio, e.Length, e.FadeIn, e.FadeOut, CanvasFill.PixelPerfect,
            alphaTarget ? FadeTarget.Transparent : FadeTarget.Black, source.HasAlpha, e.Seek)).ToList();
        var joins = entries.Take(entries.Count - 1).Select(e => new GraphJoin(e.CrossfadeAfter)).ToList();
        return (segments, joins);
    }
}

/// <summary>Timeline math and validation of spec/59: pure, no I/O, tested without ffmpeg.</summary>
public static class CutTimelineBuilder
{
    public const string NoPart = "Mark a part to keep first: I at its start, O at its end.";

    /// <summary>Times are compared at a microsecond so that 2.5 + 2.5 fits a 5 s part exactly.</summary>
    private const double Tolerance = 1e-6;

    /// <param name="source">The file being cut.</param>
    /// <param name="parts">The kept parts in output order.</param>
    /// <param name="joins">Fades and the default join.</param>
    /// <param name="rate">The output frame rate for a video output (lengths go to whole frames), null for sound only.</param>
    /// <param name="eachPart">"Each part as its own file": no joins; every file gets the fades (decision M5f-5).</param>
    public static CutTimeline Build(CutSource source, IReadOnlyList<CutPart> parts, CutJoins joins, FrameRate? rate, bool eachPart)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(joins);

        var count = parts.Count;
        var lengths = parts.Select(p => OnFrames(p.Length, rate, down: false)).ToArray();
        var kinds = new CutJoinKind[count];
        var crossfades = new double[count];
        var fadeIns = new double[count];
        var fadeOuts = new double[count];
        for (var i = 0; i < count; i++)
        {
            if (eachPart)
            {
                fadeIns[i] = joins.FadeInSeconds;
                fadeOuts[i] = joins.FadeOutSeconds;
                continue;
            }

            if (i == 0)
            {
                fadeIns[i] = joins.FadeInSeconds;
            }

            if (i == count - 1)
            {
                fadeOuts[i] = joins.FadeOutSeconds;
                continue;
            }

            var join = parts[i].JoinAfter ?? joins.Default;
            kinds[i] = join.Kind;
            switch (join.Kind)
            {
                case CutJoinKind.Crossfade:
                    crossfades[i] = OnFrames(join.CrossfadeSeconds, rate, down: true);
                    break;
                case CutJoinKind.FadeOutIn:
                    fadeOuts[i] = join.FadeOutSeconds;
                    fadeIns[i + 1] = join.FadeInSeconds;
                    break;
            }
        }

        var entries = new List<CutEntry>();
        var clock = 0.0;
        for (var i = 0; i < count; i++)
        {
            var part = parts[i];
            var problems = new List<string>();
            var notes = new List<string>();
            var crossfadeIn = i > 0 ? crossfades[i - 1] : 0;
            Validate(part, lengths[i], fadeIns[i] + crossfadeIn, fadeOuts[i] + crossfades[i], source.DurationSeconds,
                [("Fade in", fadeIns[i]), ("Fade out", fadeOuts[i]), ("Crossfade", crossfades[i])], problems);
            var overlaps = CutParts.Overlaps(parts, i);
            if (overlaps.Count > 0)
            {
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"Overlaps part {string.Join(", ", overlaps)}: that section is in the result twice."));
            }

            entries.Add(new CutEntry(i, part.Start, eachPart ? 0 : clock, lengths[i], fadeIns[i], fadeOuts[i], crossfades[i], kinds[i], problems, notes));
            clock += lengths[i] - crossfades[i];
        }

        var total = eachPart ? lengths.Sum() : clock;
        var outputProblems = new List<string>();
        if (rate is { } r && (r.Value < FrameRate.MinCustom || r.Value > FrameRate.MaxCustom))
        {
            outputProblems.Add("The frame rate of this file is not known.");
        }

        return new CutTimeline(entries, total, eachPart, outputProblems);
    }

    /// <summary>A time on whole frames of the output rate (nearest, or the frame below for crossfades: never longer than typed).</summary>
    public static double OnFrames(double seconds, FrameRate? rate, bool down) =>
        rate is { } r && r.Value is >= FrameRate.MinCustom and <= FrameRate.MaxCustom
            ? SlideshowTimelineBuilder.OnFrames(seconds, r, down) ?? seconds
            : seconds;

    private static void Validate(CutPart part, double length, double lead, double tail, double? duration, (string Name, double Value)[] values, List<string> problems)
    {
        foreach (var (name, value) in values)
        {
            if (value < 0 || double.IsNaN(value))
            {
                problems.Add($"{name} cannot be negative.");
            }
        }

        if (length <= 0 || part.Length < CutParts.MinimumLength)
        {
            problems.Add("The part is empty: its end must come after its start.");
            return;
        }

        if (duration is { } d && part.End > d + Tolerance)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"It ends after the end of the file ({SlideshowTimelineBuilder.Seconds(d)})."));
        }

        // What comes in (fade in or the crossfade from before) and what goes out (fade out or the crossfade after) must both fit the part.
        if (lead + tail > length + Tolerance)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture,
                $"Transitions {SlideshowTimelineBuilder.Seconds(lead + tail)} are longer than the part ({SlideshowTimelineBuilder.Seconds(length)})."));
        }
    }
}
