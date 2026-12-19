using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.App.ViewModels;

/// <summary>One row of the Slideshow table (spec/57): the file, what its analysis found, its own settings and its place in the output.</summary>
public sealed partial class SlideshowRowViewModel : ObservableObject
{
    public SlideshowRowViewModel(string path, MediaProbeState state = MediaProbeState.Pending, MediaInfo? info = null, SlideshowOverrides? own = null)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Name = System.IO.Path.GetFileName(path);
        State = state;
        Info = info;
        Own = own;
    }

    public string Path { get; }

    public string Name { get; }

    public MediaProbeState State { get; set; }

    public MediaInfo? Info { get; set; }

    /// <summary>The item's own settings; null or empty = all from the sequence.</summary>
    public SlideshowOverrides? Own { get; set; }

    public SlideshowItem Item => new(Path, State, Info, Own is { IsEmpty: false } ? Own : null);

    [ObservableProperty]
    public partial string Number { get; private set; } = "";

    [ObservableProperty]
    public partial string KindText { get; private set; } = "";

    [ObservableProperty]
    public partial string LengthText { get; private set; } = "";

    [ObservableProperty]
    public partial string StartText { get; private set; } = "";

    /// <summary>The first problem of the row (all of them in <see cref="Tip"/>); empty when none.</summary>
    [ObservableProperty]
    public partial string ProblemText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasProblem { get; private set; }

    [ObservableProperty]
    public partial bool HasOwn { get; private set; }

    /// <summary>An audio export without "Skip items without audio" off: this item is not played.</summary>
    [ObservableProperty]
    public partial bool IsSkipped { get; private set; }

    [ObservableProperty]
    public partial string Tip { get; private set; } = "";

    /// <summary>Shows where the timeline placed this item: times as hh:mm:ss:ff at <paramref name="rate"/>, and the join used after it (spec/57).</summary>
    public void Show(TimelineEntry entry, FrameRate rate, SlideshowDefaults sequence)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Number = (entry.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        KindText = SlideshowPage.KindLabel(Item);
        ArgumentNullException.ThrowIfNull(sequence);
        LengthText = SlideshowPage.Time(entry.Length, rate);
        StartText = entry.Skipped ? "skipped" : SlideshowPage.Time(entry.Start, rate);
        var rounding = SlideshowPage.RoundingNote(entry, Own?.CrossfadeSeconds ?? sequence.CrossfadeSeconds, Own?.GapSeconds ?? sequence.GapSeconds);
        HasProblem = entry.Problems.Count > 0;
        ProblemText = HasProblem ? entry.Problems[0] : entry.Notes.Count > 0 ? entry.Notes[0] : rounding ?? "";
        HasOwn = Own is { IsEmpty: false };
        IsSkipped = entry.Skipped;
        var lines = new List<string> { Path };
        lines.AddRange(entry.Problems);
        lines.AddRange(entry.Notes);
        if (SlideshowPage.JoinText(entry) is { } join)
        {
            lines.Add(join);
        }

        if (rounding is not null)
        {
            lines.Add(rounding + ".");
        }

        if (entry.Skipped)
        {
            lines.Add("No sound: skipped in this audio export.");
        }

        if (HasOwn)
        {
            lines.Add("Has own settings.");
        }

        Tip = string.Join(Environment.NewLine, lines);
    }
}

/// <summary>A number of the Own settings card: off = the sequence value (shown, greyed); on = the item's own value.</summary>
public sealed partial class OwnNumberField : ObservableObject
{
    private readonly Action _changed;
    private bool _loading;
    private decimal _sequence;

    public OwnNumberField(string label, string tip, Action changed)
    {
        Label = label;
        ToolTip = tip;
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
    }

    public string Label { get; }

    public string ToolTip { get; }

    [ObservableProperty]
    public partial bool IsOwn { get; set; }

    [ObservableProperty]
    public partial decimal? Value { get; set; }

    /// <summary>What the sequence gives when <see cref="IsOwn"/> is off ("5 s", "from the file").</summary>
    [ObservableProperty]
    public partial string SequenceText { get; set; } = "";

    /// <summary>The own value; null when off. An empty box counts as 0.</summary>
    public double? Own => IsOwn ? (double)(Value ?? 0) : null;

    partial void OnIsOwnChanged(bool value)
    {
        if (!_loading)
        {
            if (!value)
            {
                // Off: the box shows the sequence value again, the own value is dropped
                _loading = true;
                Value = _sequence;
                _loading = false;
            }

            _changed();
        }
    }

    partial void OnValueChanged(decimal? value)
    {
        if (!_loading)
        {
            _changed();
        }
    }

    /// <summary>Shows an item's value without reporting a change; off shows the sequence value in the box.</summary>
    public void Load(double? own, double sequence, string sequenceText)
    {
        _loading = true;
        try
        {
            IsOwn = own is not null;
            _sequence = (decimal)Math.Round(sequence, 3);
            Value = (decimal)Math.Round(own ?? sequence, 3);
            SequenceText = sequenceText;
        }
        finally
        {
            _loading = false;
        }
    }
}

/// <summary>A choice of the Own settings card (shape, fill, fades to): off = the sequence value.</summary>
public sealed partial class OwnChoiceField : ObservableObject
{
    private readonly Action _changed;
    private bool _loading;
    private int _sequence;

    public OwnChoiceField(string label, string tip, IReadOnlyList<Choice<int>> choices, Action changed)
    {
        Label = label;
        ToolTip = tip;
        Choices = choices;
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _loading = true;
        Selected = choices[0];
        _loading = false;
    }

    public string Label { get; }

    public string ToolTip { get; }

    public IReadOnlyList<Choice<int>> Choices { get; }

    [ObservableProperty]
    public partial bool IsOwn { get; set; }

    [ObservableProperty]
    public partial Choice<int> Selected { get; set; }

    public int? Own => IsOwn ? Selected.Value : null;

    partial void OnIsOwnChanged(bool value)
    {
        if (!_loading)
        {
            if (!value)
            {
                // Off: the sequence choice again
                _loading = true;
                Selected = Choices.FirstOrDefault(c => c.Value == _sequence) ?? Choices[0];
                _loading = false;
            }

            _changed();
        }
    }

    partial void OnSelectedChanged(Choice<int> value)
    {
        if (!_loading)
        {
            _changed();
        }
    }

    public void Load(int? own, int sequence)
    {
        _loading = true;
        try
        {
            IsOwn = own is not null;
            _sequence = sequence;
            Selected = Choices.FirstOrDefault(c => c.Value == (own ?? sequence)) ?? Choices[0];
        }
        finally
        {
            _loading = false;
        }
    }
}
