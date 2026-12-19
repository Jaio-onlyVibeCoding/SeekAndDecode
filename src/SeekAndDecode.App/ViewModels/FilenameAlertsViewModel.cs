using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.FileNames;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Settings > Filename alerts (spec/45): every change is saved and updates the rows at once.</summary>
public sealed partial class FilenameAlertsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private bool _loading;

    public FilenameAlertsViewModel(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        AlertColorPicker = new RgbPickerViewModel(settings.Current.FilenameAlerts.AlertColor, _ => Save());
        Load();

        // The toolbar has the same master switch
        settings.Changed += (_, _) =>
        {
            if (settings.Current.FilenameAlerts != BuildRules())
            {
                Load();
            }
        };
    }

    public RgbPickerViewModel AlertColorPicker { get; }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial bool CheckSpaces { get; set; }

    [ObservableProperty]
    public partial bool CheckNonAscii { get; set; }

    [ObservableProperty]
    public partial bool CheckDisallowedSymbols { get; set; }

    /// <summary>Symbols allowed besides letters and digits. Spaces typed here are ignored: spaces have their own check box.</summary>
    [ObservableProperty]
    public partial string AllowedSymbols { get; set; } = "";

    [ObservableProperty]
    public partial bool CheckMaxNameLength { get; set; }

    [ObservableProperty]
    public partial decimal? MaxNameLength { get; set; }

    [ObservableProperty]
    public partial bool CheckMaxPathLength { get; set; }

    [ObservableProperty]
    public partial decimal? MaxPathLength { get; set; }

    [ObservableProperty]
    public partial string ExtraForbiddenCharacters { get; set; } = "";

    /// <summary>The pattern as typed; only a valid one is applied.</summary>
    [ObservableProperty]
    public partial string CustomPattern { get; set; } = "";

    [ObservableProperty]
    public partial string CustomPatternError { get; private set; } = "";

    [ObservableProperty]
    public partial bool CheckFolderNames { get; set; }

    /// <summary>"Test a name": what is typed here is checked at once.</summary>
    [ObservableProperty]
    public partial string TestName { get; set; } = "";

    [ObservableProperty]
    public partial string TestResult { get; private set; } = "";

    [ObservableProperty]
    public partial bool TestHasAlerts { get; private set; }

    public void Load()
    {
        _loading = true;
        var rules = _settings.Current.FilenameAlerts;
        Enabled = rules.Enabled;
        CheckSpaces = rules.CheckSpaces;
        CheckNonAscii = rules.CheckNonAscii;
        CheckDisallowedSymbols = rules.CheckDisallowedSymbols;
        AllowedSymbols = rules.AllowedSymbols;
        CheckMaxNameLength = rules.CheckMaxNameLength;
        MaxNameLength = rules.MaxNameLength;
        CheckMaxPathLength = rules.CheckMaxPathLength;
        MaxPathLength = rules.MaxPathLength;
        ExtraForbiddenCharacters = rules.ExtraForbiddenCharacters;
        CustomPattern = rules.CustomPattern;
        CustomPatternError = "";
        CheckFolderNames = rules.CheckFolderNames;
        AlertColorPicker.Set(rules.AlertColor);
        _loading = false;
        RefreshTest();
    }

    [RelayCommand]
    private void ResetAllowedSymbols() => AllowedSymbols = FilenameAlertRules.DefaultAllowedSymbols;

    /// <summary>"Reset to defaults" of this section only.</summary>
    [RelayCommand]
    private void ResetSection()
    {
        _settings.Update(s => s with { FilenameAlerts = FilenameAlertRules.Defaults });
        Load();
    }

    partial void OnEnabledChanged(bool value) => Save();

    partial void OnCheckSpacesChanged(bool value) => Save();

    partial void OnCheckNonAsciiChanged(bool value) => Save();

    partial void OnCheckDisallowedSymbolsChanged(bool value) => Save();

    partial void OnAllowedSymbolsChanged(string value) => Save();

    partial void OnCheckMaxNameLengthChanged(bool value) => Save();

    partial void OnMaxNameLengthChanged(decimal? value) => Save();

    partial void OnCheckMaxPathLengthChanged(bool value) => Save();

    partial void OnMaxPathLengthChanged(decimal? value) => Save();

    partial void OnExtraForbiddenCharactersChanged(string value) => Save();

    partial void OnCheckFolderNamesChanged(bool value) => Save();

    partial void OnTestNameChanged(string value) => RefreshTest();

    partial void OnCustomPatternChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        CustomPatternError = FilenameChecker.IsValidPattern(value, out var error) ? "" : error ?? "The pattern is not valid.";
        Save();
    }

    private FilenameAlertRules BuildRules()
    {
        var current = _settings.Current.FilenameAlerts;
        return new FilenameAlertRules
        {
            Enabled = Enabled,
            CheckSpaces = CheckSpaces,
            CheckNonAscii = CheckNonAscii,
            CheckDisallowedSymbols = CheckDisallowedSymbols,
            AllowedSymbols = (AllowedSymbols ?? "").Replace(" ", "", StringComparison.Ordinal),
            CheckMaxNameLength = CheckMaxNameLength,
            MaxNameLength = LengthOr(MaxNameLength, current.MaxNameLength),
            CheckMaxPathLength = CheckMaxPathLength,
            MaxPathLength = LengthOr(MaxPathLength, current.MaxPathLength),
            ExtraForbiddenCharacters = ExtraForbiddenCharacters ?? "",

            // An invalid pattern is not applied: the last valid one stays in force until it is corrected
            CustomPattern = CustomPatternError.Length == 0 ? CustomPattern ?? "" : current.CustomPattern,
            CheckFolderNames = CheckFolderNames,
            AlertColor = AlertColorPicker.Color,
        };
    }

    private static int LengthOr(decimal? value, int fallback) =>
        value is { } number ? (int)Math.Clamp(number, FilenameAlertRules.MinLengthLimit, FilenameAlertRules.MaxLengthLimit) : fallback;

    private void Save()
    {
        if (_loading)
        {
            return;
        }

        var rules = BuildRules();
        if (rules != _settings.Current.FilenameAlerts)
        {
            _settings.Update(s => s with { FilenameAlerts = rules });
        }

        RefreshTest();
    }

    private void RefreshTest()
    {
        if (string.IsNullOrEmpty(TestName))
        {
            TestResult = "";
            TestHasAlerts = false;
            return;
        }

        var result = FilenameChecker.Check(TestName, _settings.Current.FilenameAlerts);
        TestHasAlerts = result.HasIssues;
        TestResult = result.HasIssues ? result.Describe() : "No alerts: this name is fine.";
    }
}
