using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// One kept part of the Cutter table (spec/59): start, end and length in the source, the problem or note of the part, and the "Join after" override
/// of decision M5f-7 (Default follows the Joins card).
/// </summary>
public sealed partial class CutterPartRowViewModel : ObservableObject
{
    /// <summary>The "Join after" choices: -1 follows the Joins card.</summary>
    public static IReadOnlyList<Choice<int>> JoinChoices { get; } =
    [
        new(-1, "Default"), new((int)CutJoinKind.Cut, "Cut"), new((int)CutJoinKind.Crossfade, "Crossfade"), new((int)CutJoinKind.FadeOutIn, "Fade out + fade in"),
    ];

    private readonly Action<CutterPartRowViewModel> _changed;
    private readonly Func<CutterPartRowViewModel, CutPartField, string, string?>? _check;
    private readonly bool _loading;
    private string _editOriginal = "";

    /// <param name="index">The row, from 0.</param>
    /// <param name="part">Its part.</param>
    /// <param name="changed">Called when its join changes.</param>
    /// <param name="check">Why a typed time cannot be used, or null (decision M5f-11); null = no check while typing.</param>
    public CutterPartRowViewModel(int index, CutPart part, Action<CutterPartRowViewModel> changed, Func<CutterPartRowViewModel, CutPartField, string, string?>? check = null)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _check = check;
        Index = index;
        Part = part ?? throw new ArgumentNullException(nameof(part));
        _loading = true;
        var join = part.JoinAfter;
        SelectedJoin = join is null ? JoinChoices[0] : JoinChoices.First(c => c.Value == (int)join.Kind);
        CrossfadeSeconds = (decimal)(join ?? CutJoin.Cut).CrossfadeSeconds;
        FadeOutSeconds = (decimal)(join ?? CutJoin.Cut).FadeOutSeconds;
        FadeInSeconds = (decimal)(join ?? CutJoin.Cut).FadeInSeconds;
        _loading = false;
    }

    public int Index { get; }

    public CutPart Part { get; private set; }

    /// <summary>A time of the part was typed in: the row shows the new part at the next <see cref="Show"/>.</summary>
    public void Update(CutPart part) => Part = part ?? throw new ArgumentNullException(nameof(part));

    public string Number => (Index + 1).ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string StartText { get; private set; } = "";

    [ObservableProperty]
    public partial string EndText { get; private set; } = "";

    [ObservableProperty]
    public partial string LengthText { get; private set; } = "";

    /// <summary>The first problem (red), or the notes (grey): overlap with another part, a rounded crossfade.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string NoteText { get; private set; } = "";

    public bool HasNote => NoteText.Length > 0;

    [ObservableProperty]
    public partial bool HasProblem { get; private set; }

    /// <summary>Every problem and note, for the row's tooltip.</summary>
    [ObservableProperty]
    public partial string? Tip { get; private set; }

    /// <summary>The last part (or each part as its own file) has no join after it.</summary>
    [ObservableProperty]
    public partial bool HasJoin { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCrossfade), nameof(ShowFades))]
    public partial Choice<int> SelectedJoin { get; set; }

    public bool ShowCrossfade => HasJoin && SelectedJoin.Value == (int)CutJoinKind.Crossfade;

    public bool ShowFades => HasJoin && SelectedJoin.Value == (int)CutJoinKind.FadeOutIn;

    [ObservableProperty]
    public partial decimal? CrossfadeSeconds { get; set; }

    [ObservableProperty]
    public partial decimal? FadeOutSeconds { get; set; }

    [ObservableProperty]
    public partial decimal? FadeInSeconds { get; set; }

    /// <summary>The override of this row; null = the Joins card.</summary>
    public CutJoin? Join => SelectedJoin.Value < 0 ? null : CutterSettings.Normalize(new CutJoin(
        (CutJoinKind)SelectedJoin.Value, (double)(CrossfadeSeconds ?? 0), (double)(FadeOutSeconds ?? 0), (double)(FadeInSeconds ?? 0)));

    // ---------- Typing a start, end or length (decision M5f-11) ----------

    public const string EditHelp = "Enter applies, Escape cancels. " + CutTime.Help;

    /// <summary>The field being typed in; None when the row only shows its times.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingStart), nameof(IsEditingEnd), nameof(IsEditingLength))]
    public partial CutPartField Editing { get; private set; }

    public bool IsEditingStart => Editing == CutPartField.Start;

    public bool IsEditingEnd => Editing == CutPartField.End;

    public bool IsEditingLength => Editing == CutPartField.Length;

    [ObservableProperty]
    public partial string EditText { get; set; } = "";

    /// <summary>Why the typed time cannot be used (the field turns red); null when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditTip))]
    public partial string? EditError { get; private set; }

    public string EditTip => EditError ?? EditHelp;

    /// <summary>The typed text is the time shown: nothing to change.</summary>
    public bool EditUnchanged => string.Equals(EditText.Trim(), _editOriginal, StringComparison.Ordinal);

    /// <summary>Starts typing in a field, with its time as it is shown.</summary>
    public void BeginEdit(CutPartField field)
    {
        Editing = CutPartField.None;
        _editOriginal = field switch
        {
            CutPartField.Start => StartText,
            CutPartField.End => EndText,
            CutPartField.Length => LengthText,
            _ => "",
        };
        EditText = _editOriginal;
        EditError = null;
        Editing = field;
    }

    /// <summary>Leaves the field: its time stays as it was.</summary>
    public void EndEdit()
    {
        Editing = CutPartField.None;
        EditError = null;
    }

    /// <summary>Shows why the typed time was refused.</summary>
    public void Refuse(string error) => EditError = error;

    partial void OnEditTextChanged(string value) =>
        EditError = Editing == CutPartField.None || EditUnchanged ? null : _check?.Invoke(this, Editing, value);

    /// <summary>Shows where the part is and what the timeline says about it.</summary>
    public void Show(CutEntry? entry, CutSource source, bool hasJoin, IReadOnlyList<int> overlaps)
    {
        ArgumentNullException.ThrowIfNull(overlaps);
        StartText = CutterPage.Time(Part.Start, source);
        EndText = CutterPage.Time(Part.End, source);
        LengthText = CutterPage.Length(entry?.Length ?? Part.Length, source);
        HasJoin = hasJoin;
        OnPropertyChanged(nameof(ShowCrossfade));
        OnPropertyChanged(nameof(ShowFades));

        var problems = entry?.Problems ?? [];
        var notes = new List<string>(entry?.Notes ?? []);
        if (overlaps.Count > 0)
        {
            notes.Insert(0, string.Create(CultureInfo.InvariantCulture,
                $"Overlaps part {string.Join(", ", overlaps)}: that section is in the result twice"));
        }

        HasProblem = problems.Count > 0;
        NoteText = HasProblem ? problems[0] : notes.FirstOrDefault() ?? "";
        var all = problems.Concat(notes).ToList();
        Tip = all.Count == 0 ? null : string.Join(Environment.NewLine, all);
    }

    partial void OnSelectedJoinChanged(Choice<int> value) => Changed();

    partial void OnCrossfadeSecondsChanged(decimal? value) => Changed();

    partial void OnFadeOutSecondsChanged(decimal? value) => Changed();

    partial void OnFadeInSecondsChanged(decimal? value) => Changed();

    private void Changed()
    {
        if (!_loading)
        {
            _changed(this);
        }
    }
}
