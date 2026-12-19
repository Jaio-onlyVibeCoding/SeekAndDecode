using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Settings > Versioning (spec/30, decision R5-2 after the file versioning of PIXERA, requests 6): the suffix begin, the suffix ends (one or
/// the other), the extensions kept apart, across folders, capital letters, and whether the Versioning button checks the older versions or the
/// latest. Saved at every change.
/// </summary>
public sealed partial class VersioningViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private bool _loading;

    public VersioningViewModel(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Load();
    }

    /// <summary>The choices of the button, in the order shown.</summary>
    public static IReadOnlyList<Choice<VersioningCheck>> CheckChoices { get; } =
    [
        new(VersioningCheck.Older, "Check the older versions"),
        new(VersioningCheck.Latest, "Check only the latest version"),
    ];

    public const string SuffixEndTip = "Text that may follow the number at the end of the name; <n> is any whole number (_frame<n>: _frame458, _frame1134). Empty: removed.";

    [ObservableProperty]
    public partial string SuffixBegin { get; set; } = VersioningSettings.DefaultSuffixBegin;

    /// <summary>The suffix ends, one box each; a name may end with one or the other, or with the number (requests 6).</summary>
    public ObservableCollection<SuffixEndItem> SuffixEnds { get; } = [];

    /// <summary>Extensions whose files are versions only of files with the same extension (requests 6), as typed: "wav, mp3".</summary>
    [ObservableProperty]
    public partial string SeparateExtensions { get; set; } = VersioningSettings.DefaultSeparateExtensions;

    [ObservableProperty]
    public partial bool AcrossFolders { get; set; }

    [ObservableProperty]
    public partial bool CaseSensitive { get; set; }

    [ObservableProperty]
    public partial Choice<VersioningCheck> SelectedCheck { get; set; } = CheckChoices[0];

    /// <summary>A file name to try the settings on; not saved.</summary>
    [ObservableProperty]
    public partial string TryName { get; set; } = "clip_v002.mov";

    /// <summary>What the settings make of <see cref="TryName"/>.</summary>
    [ObservableProperty]
    public partial string TryResult { get; private set; } = "";

    /// <summary>Add suffix end is enabled below the limit.</summary>
    public bool CanAddSuffixEnd => SuffixEnds.Count < VersioningSettings.MaxSuffixEnds;

    public void Load()
    {
        _loading = true;
        var current = _settings.Current.Versioning;
        SuffixBegin = current.SuffixBegin;
        SuffixEnds.Clear();
        foreach (var end in current.SuffixEnds)
        {
            SuffixEnds.Add(new SuffixEndItem(this, end));
        }

        SeparateExtensions = current.SeparateExtensions;
        AcrossFolders = current.AcrossFolders;
        CaseSensitive = current.CaseSensitive;
        SelectedCheck = CheckChoices.FirstOrDefault(c => c.Value == current.Check) ?? CheckChoices[0];
        _loading = false;
        OnPropertyChanged(nameof(CanAddSuffixEnd));
        RefreshTry();
    }

    [RelayCommand]
    private void ResetVersioning()
    {
        _settings.Update(s => s with { Versioning = new VersioningSettings() });
        Load();
    }

    /// <summary>Add suffix end: one more box, empty until typed in (an empty box is not saved).</summary>
    [RelayCommand]
    private void AddSuffixEnd()
    {
        if (CanAddSuffixEnd)
        {
            SuffixEnds.Add(new SuffixEndItem(this, ""));
            OnPropertyChanged(nameof(CanAddSuffixEnd));
        }
    }

    internal void RemoveSuffixEnd(SuffixEndItem item)
    {
        SuffixEnds.Remove(item);
        OnPropertyChanged(nameof(CanAddSuffixEnd));
        Save();
    }

    internal void Save()
    {
        if (_loading)
        {
            return;
        }

        var next = Current();
        if (next != _settings.Current.Versioning)
        {
            _settings.Update(s => s with { Versioning = next });
        }

        RefreshTry();
    }

    partial void OnSuffixBeginChanged(string value) => Save();

    partial void OnSeparateExtensionsChanged(string value) => Save();

    partial void OnAcrossFoldersChanged(bool value) => Save();

    partial void OnCaseSensitiveChanged(bool value) => Save();

    partial void OnSelectedCheckChanged(Choice<VersioningCheck> value) => Save();

    partial void OnTryNameChanged(string value) => RefreshTry();

    private VersioningSettings Current() => new VersioningSettings
    {
        SuffixBegin = SuffixBegin ?? "",
        SuffixEnds = [.. SuffixEnds.Select(e => e.Text ?? "")],
        SeparateExtensions = SeparateExtensions ?? "",
        AcrossFolders = AcrossFolders,
        CaseSensitive = CaseSensitive,
        Check = SelectedCheck?.Value ?? VersioningCheck.Older,
    }.Normalized();

    private void RefreshTry()
    {
        var options = Current();
        var name = (TryName ?? "").Trim();
        TryResult = !options.IsOn ? "Versioning is off: no suffix begin."
            : name.Length == 0 ? ""
            : VersionSearch.Parse(name, options) is { } parsed
                ? $"Version {parsed.Version} of \"{parsed.Base}\""
                : $"No {options.SuffixBegin}<number> tag at the end: version 0 of \"{VersionSearch.Stem(name)}\"";
    }
}

/// <summary>One suffix end box of Settings > Versioning, with its Remove button.</summary>
public sealed partial class SuffixEndItem : ObservableObject
{
    private readonly VersioningViewModel _owner;

    public SuffixEndItem(VersioningViewModel owner, string text)
    {
        _owner = owner;
        Text = text;
    }

    [ObservableProperty]
    public partial string Text { get; set; }

    partial void OnTextChanged(string value) => _owner?.Save();

    [RelayCommand]
    private void Remove() => _owner.RemoveSuffixEnd(this);
}
