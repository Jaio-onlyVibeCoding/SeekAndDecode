using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Slideshow;

/// <summary>
/// One item placed in the output (spec/57): its length and start, the transitions it really gets, and what is wrong with it.
/// Seconds are null while they are not known (an item not analysed yet, or after one).
/// </summary>
public sealed record TimelineEntry(
    int Index,
    MediaKind? Kind,
    bool Skipped,
    double? Length,
    double? Start,
    double FadeIn,
    double FadeOut,
    double CrossfadeAfter,
    CrossfadeShape ShapeAfter,
    double GapAfter,
    CanvasFill Fill,
    FadeTarget FadesTo,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Notes)
{
    /// <summary>The audio of this item: a video or audio file with sound; anything else plays silence.</summary>
    public bool HasSound { get; init; }

    /// <summary>The end of the item in the output (its crossfade after it included).</summary>
    public double? End => Start + Length;
}

/// <summary>The whole sequence placed in time, with every problem that blocks "Add to queue".</summary>
public sealed record SlideshowTimeline(IReadOnlyList<TimelineEntry> Entries, double? TotalSeconds, IReadOnlyList<string> OutputProblems, IReadOnlyList<string> OutputNotes)
{
    /// <summary>The items that are in the output (an audio export may skip items without sound).</summary>
    public IEnumerable<TimelineEntry> Played => Entries.Where(e => !e.Skipped);

    public bool CanExport => OutputProblems.Count == 0 && Entries.All(e => e.Problems.Count == 0) && Played.Any();

    /// <summary>The first reason "Add to queue" is blocked, for its tooltip; null when it is not.</summary>
    public string? Blocker => (OutputProblems.Count > 0 ? OutputProblems[0] : null)
        ?? Entries.Where(e => e.Problems.Count > 0).Select(e => string.Create(CultureInfo.InvariantCulture, $"Item {e.Index + 1}: {e.Problems[0]}")).FirstOrDefault()
        ?? (Played.Any() ? null : Entries.Count == 0 ? SlideshowTimelineBuilder.Empty : SlideshowTimelineBuilder.NothingToPlay);
}

/// <summary>Timeline math and validation of spec/57: pure, no I/O, tested without ffmpeg.</summary>
public static class SlideshowTimelineBuilder
{
    public const string Empty = "Add files to the slideshow.";
    public const string NothingToPlay = "No item has sound: turn off \"Skip items without audio\" or add files with sound.";
    public const string NotAnalysed = "Not analysed yet: wait for the analysis to finish.";
    public const string Unreadable = "This file could not be analysed, so it cannot be used.";
    public const string NoLength = "Its length is not known.";
    public const string CrossfadeWithGap = "Gap set: no crossfade at this join.";

    /// <summary>Times are compared at a microsecond so that 2.5 + 2.5 fits a 5 s item exactly.</summary>
    private const double Tolerance = 1e-6;

    public static SlideshowTimeline Build(IReadOnlyList<SlideshowItem> items, SlideshowDefaults defaults, SlideshowOutput output)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(output);

        // First what each item is and how long; then the joins between the items that play.
        var drafts = items.Select((item, i) => Place(i, item, defaults, output)).ToList();
        if (output.Kind == SlideshowOutputKind.Video && output.Rate.Value is >= FrameRate.MinCustom and <= FrameRate.MaxCustom)
        {
            // A video output is made of whole frames: lengths, gaps and crossfades on frames, so the sound (exact) never drifts from the picture.
            foreach (var d in drafts)
            {
                d.Length = OnFrames(d.Length, output.Rate);
                d.Gap = OnFrames(d.Gap, output.Rate) ?? 0;
                d.Crossfade = OnFrames(d.Crossfade, output.Rate, down: true) ?? 0;
            }
        }

        var played = drafts.Where(d => !d.Skipped).ToList();
        for (var p = 0; p < played.Count; p++)
        {
            var d = played[p];
            if (p == played.Count - 1)
            {
                // The last item has no join after it: its own crossfade and gap are not used.
                d.Crossfade = 0;
                d.Gap = 0;
                continue;
            }

            if (d.Gap > 0 && d.Crossfade > 0)
            {
                d.Notes.Add(CrossfadeWithGap);
                d.Crossfade = 0;
            }

            if (d.Crossfade > 0)
            {
                var next = played[p + 1];
                if (d.FadeOut > 0)
                {
                    d.Notes.Add("Fade out not used: the crossfade to the next item replaces it.");
                    d.FadeOut = 0;
                }

                if (next.FadeIn > 0)
                {
                    next.Notes.Add("Fade in not used: the crossfade from the item before replaces it.");
                    next.FadeIn = 0;
                }

                next.CrossfadeIn = d.Crossfade;
            }
        }

        foreach (var d in played)
        {
            Validate(d);
        }

        // Starts: each item starts where the one before ends, plus its gap, minus its crossfade.
        double? clock = 0;
        foreach (var d in played)
        {
            d.Start = clock;
            clock = d.Length is { } length ? clock + length + d.Gap - d.Crossfade : null;
        }

        var total = played.Count == 0 ? 0 : clock;
        var (problems, notes) = CheckOutput(output, played);
        var entries = drafts.Select(d => new TimelineEntry(d.Index, d.Kind, d.Skipped, d.Length, d.Start, d.FadeIn, d.FadeOut, d.Crossfade, d.Shape, d.Gap, d.Fill, d.FadesTo, d.Problems, d.Notes)
        {
            HasSound = d.HasSound,
        }).ToList();
        return new SlideshowTimeline(entries, total, problems, notes);
    }

    private static Draft Place(int index, SlideshowItem item, SlideshowDefaults defaults, SlideshowOutput output)
    {
        var own = item.Settings;
        var d = new Draft
        {
            Index = index,
            Kind = item.Kind,
            FadeIn = own.FadeInSeconds ?? defaults.FadeInSeconds,
            FadeOut = own.FadeOutSeconds ?? defaults.FadeOutSeconds,
            Crossfade = own.CrossfadeSeconds ?? defaults.CrossfadeSeconds,
            Shape = own.CrossfadeShape ?? defaults.CrossfadeShape,
            Gap = own.GapSeconds ?? defaults.GapSeconds,
            Fill = own.Fill ?? defaults.Fill,
            FadesTo = own.FadesTo ?? defaults.FadesTo,
        };

        switch (item.State)
        {
            case MediaProbeState.Done when item.Info is not null:
                break;
            case MediaProbeState.Failed or MediaProbeState.TimedOut:
                d.Problems.Add(Unreadable);
                return d;
            default:
                d.Problems.Add(NotAnalysed);
                return d;
        }

        var info = item.Info;
        d.HasSound = info.Kind != MediaKind.Image && info.HasAudio;
        if (output.Kind == SlideshowOutputKind.Audio && output.SkipItemsWithoutAudio && !d.HasSound)
        {
            d.Skipped = true;
            d.Notes.Add("Skipped: no sound (\"Skip items without audio\" is on).");
            return d;
        }

        if (info.Kind == MediaKind.Image)
        {
            d.Length = own.LengthSeconds ?? defaults.ImageSeconds;
            return d;
        }

        if (info.DurationSeconds is not { } fileLength || fileLength <= 0)
        {
            d.Problems.Add(NoLength);
            return d;
        }

        d.Length = fileLength;
        if (own.LengthSeconds is { } chosen)
        {
            if (chosen > fileLength + Tolerance)
            {
                d.Problems.Add(string.Create(CultureInfo.InvariantCulture, $"Length {Seconds(chosen)} is longer than the file ({Seconds(fileLength)})."));
            }
            else
            {
                d.Length = chosen;
            }
        }

        return d;
    }

    private static void Validate(Draft d)
    {
        if (d.Problems.Count > 0 || d.Length is not { } length)
        {
            return;
        }

        if (length <= 0)
        {
            d.Problems.Add("The length must be more than 0 s.");
            return;
        }

        foreach (var (name, value) in new[] { ("Fade in", d.FadeIn), ("Fade out", d.FadeOut), ("Crossfade", d.Crossfade), ("Gap", d.Gap) })
        {
            if (value < 0 || double.IsNaN(value))
            {
                d.Problems.Add($"{name} cannot be negative.");
            }
        }

        // What comes in (fade in or the crossfade from before) and what goes out (fade out or the crossfade after) must both fit the item.
        var lead = d.FadeIn + d.CrossfadeIn;
        var tail = d.FadeOut + d.Crossfade;
        if (lead + tail > length + Tolerance)
        {
            d.Problems.Add(string.Create(CultureInfo.InvariantCulture,
                $"Transitions {Seconds(lead + tail)} are longer than the item ({Seconds(length)}): {Describe(d)}."));
        }
    }

    private static string Describe(Draft d)
    {
        var parts = new List<string>();
        void Add(string name, double value)
        {
            if (value > 0)
            {
                parts.Add($"{name} {Seconds(value)}");
            }
        }

        Add("crossfade in", d.CrossfadeIn);
        Add("fade in", d.FadeIn);
        Add("fade out", d.FadeOut);
        Add("crossfade out", d.Crossfade);
        return string.Join(", ", parts);
    }

    private static (List<string> Problems, List<string> Notes) CheckOutput(SlideshowOutput output, List<Draft> played)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        if (output.Kind == SlideshowOutputKind.Audio)
        {
            if (output.SampleRate is < 8_000 or > 192_000)
            {
                problems.Add("The sample rate must be from 8000 to 192000 Hz.");
            }

            return (problems, notes);
        }

        if (SlideshowCodecs.Find(output.VideoFunction) is not { } function)
        {
            problems.Add($"Unknown codec {output.VideoFunction}.");
            return (problems, notes);
        }

        if (output.Width is < SlideshowOutput.MinCanvas or > SlideshowOutput.MaxCanvas || output.Height is < SlideshowOutput.MinCanvas or > SlideshowOutput.MaxCanvas)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"The canvas must be from {SlideshowOutput.MinCanvas} to {SlideshowOutput.MaxCanvas} pixels a side."));
        }
        else if (SlideshowCodecs.SizeProblem(output) is { } sizeProblem)
        {
            problems.Add(sizeProblem);
        }

        if (output.Rate.Value is < FrameRate.MinCustom or > FrameRate.MaxCustom)
        {
            problems.Add("The frame rate must be from 1 to 240 fps.");
        }

        if (output.IsTransparent && !SlideshowCodecs.KeepsAlpha(output))
        {
            notes.Add($"{function.Label} has no alpha: the transparent background becomes black.");
        }

        if (output.EmbedAudio && played.Any(d => d.HasSound) && !SlideshowCodecs.CarriesAudio(output))
        {
            notes.Add($"{function.Label} cannot carry audio: the output has no sound.");
        }

        return (problems, notes);
    }

    /// <summary>
    /// A time on whole frames, at least one when it is more than 0: the nearest, or the one below for a crossfade (it never gets longer than
    /// typed, so 0.5 s at 25 fps is 12 frames and still fits). 0, negative and unknown stay as they are.
    /// </summary>
    public static double? OnFrames(double? seconds, FrameRate rate, bool down = false)
    {
        if (seconds is not { } value || value <= 0 || double.IsNaN(value))
        {
            return seconds;
        }

        var exact = value * rate.Numerator / rate.Denominator;
        var frames = Math.Max(1, down ? Math.Floor(exact + Tolerance) : Math.Round(exact, MidpointRounding.AwayFromZero));
        return frames * rate.Denominator / rate.Numerator;
    }

    public static string Seconds(double value) => string.Create(CultureInfo.InvariantCulture, $"{value:0.###} s");

    private sealed class Draft
    {
        public int Index { get; init; }

        public MediaKind? Kind { get; init; }

        public bool Skipped { get; set; }

        public bool HasSound { get; set; }

        public double? Length { get; set; }

        public double? Start { get; set; }

        public double FadeIn { get; set; }

        public double FadeOut { get; set; }

        public double Crossfade { get; set; }

        public double CrossfadeIn { get; set; }

        public CrossfadeShape Shape { get; set; }

        public double Gap { get; set; }

        public CanvasFill Fill { get; set; }

        public FadeTarget FadesTo { get; set; }

        public List<string> Problems { get; } = [];

        public List<string> Notes { get; } = [];
    }
}
