using System.Globalization;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Tools;

namespace SeekAndDecode.Core.Frames;

/// <summary>When the Frame viewer can be opened from the list, and what its labels say (spec/50).</summary>
public static class FrameViewerTexts
{
    public const string InspectTip = "Inspect frames: step through the frames one by one";
    public const string NoPictureTip = "No picture in this file";
    public const string CheckTwoTip = "Check two video or image files to compare their frames";
    public const string NoAlphaTip = "No alpha channel";
    public const string AlphaNotKnownTip = "This codec does not say whether the file has transparency: it may be opaque";
    public const string EndOfFile = "end of file";
    public const string BeforeStart = "before start";

    /// <summary>The Actions column and the right click item: video and image files.</summary>
    public static ToolAction Row(MediaKind kind) =>
        kind == MediaKind.Audio ? new ToolAction(false, NoPictureTip) : new ToolAction(true, InspectTip);

    /// <summary>"Compare frames": exactly two checked picture files.</summary>
    public static ToolAction CompareChecked(IReadOnlyCollection<MediaKind> checkedKinds)
    {
        ArgumentNullException.ThrowIfNull(checkedKinds);
        return checkedKinds.Count == 2 && checkedKinds.All(k => k != MediaKind.Audio)
            ? new ToolAction(true, "Compare the frames of the two checked files (A/B)")
            : new ToolAction(false, CheckTwoTip);
    }

    /// <summary>
    /// "F 150/2400" (decision M4b-14; no thousands separator, decision M4b-16). "~" marks a number not confirmed by the index yet, and a total still being counted (decision M4b-4).
    /// </summary>
    public static string FrameLabel(int? frameNumber, int? estimatedNumber, int? total, int? estimatedTotal)
    {
        var number = frameNumber is { } n ? N(n) : estimatedNumber is { } e ? "~" + N(e) : "-";
        var of = total is { } t ? N(t) : estimatedTotal is { } et ? "~" + N(et) : null;
        return of is null ? $"F {number}" : $"F {number}/{of}";
    }

    /// <summary>View on list (decision M4b-11): the file has been removed from the list.</summary>
    public const string NotInList = "This file is no longer in the list.";

    /// <summary>View on list: a filter, the search or a switch of the list hides the file; it stays hidden.</summary>
    public static string HiddenInList(string name) => $"{name} is hidden by the filter or the search: clear them to see it in the list.";

    /// <summary>An image in a comparison has one frame: no timeline and no buttons (decision M4b-7).</summary>
    public const string ImageNoTimeline = "Image: no timeline";

    /// <summary>The tooltip of the Go to fields (decision M4b-5).</summary>
    public const string GoToTip = "A time (hh:mm:ss, hhmmss, or seconds: 5, 250 = 2:50) or a frame number after f (f250), then Enter";

    /// <summary>The status of the index while it is read.</summary>
    public static string IndexProgress(int settledFrames, int? estimatedTotal) =>
        estimatedTotal is { } total && total > 0
            ? $"Counting frames: {N(settledFrames)} of ~{N(total)}"
            : $"Counting frames: {N(settledFrames)}";

    /// <summary>Different frame rates in A/B (spec/50): navigation stays by frame number, a warning shows both.</summary>
    public static string? FrameRateWarning(double? rateA, double? rateB) =>
        rateA is { } a && rateB is { } b && Math.Abs(a - b) > 0.001 * Math.Max(a, b)
            ? string.Create(CultureInfo.InvariantCulture, $"Different frame rates: A {a:0.###} fps, B {b:0.###} fps. Navigation stays by frame number.")
            : null;

    /// <summary>Difference with files of different sizes: B is scaled to A's size (spec/50).</summary>
    public static string? ScaledNotice(PixelSize a, PixelSize b) => a == b ? null : $"B scaled from {b}";

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
}
