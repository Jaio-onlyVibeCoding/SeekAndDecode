using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Settings > Filter fields (spec/30): which fields the filter of the Files page offers. At least one always stays on.</summary>
public sealed partial class FilterFieldsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private bool _loading;

    public FilterFieldsViewModel(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Fields = [.. FilterConditionViewModel.FieldChoices.Select(c => new FilterFieldItem(c.Value, c.Label, Save))];
        Load();
    }

    public IReadOnlyList<FilterFieldItem> Fields { get; }

    public void Load()
    {
        _loading = true;
        var shown = FilterSettings.Shown(_settings.Current.Filters);
        foreach (var item in Fields)
        {
            item.IsOn = shown.Contains(item.Field);
        }

        _loading = false;
        RefreshLastOne();
    }

    /// <summary>Back to the fields shown on first run.</summary>
    [RelayCommand]
    private void DefaultFields()
    {
        _settings.Update(s => s with { Filters = s.Filters with { ShownFields = default } });
        Load();
    }

    private void Save()
    {
        if (_loading)
        {
            return;
        }

        var shown = FilterSettings.NormalizeShownFields(Fields.Where(f => f.IsOn).Select(f => f.Field));
        _settings.Update(s => s with { Filters = s.Filters with { ShownFields = shown } });
        RefreshLastOne();
    }

    private void RefreshLastOne()
    {
        var on = Fields.Count(f => f.IsOn);
        foreach (var item in Fields)
        {
            item.CanChange = !(item.IsOn && on == 1);
        }
    }
}

/// <summary>One check box of Settings > Filter fields.</summary>
public sealed partial class FilterFieldItem(FilterField field, string title, Action changed) : ObservableObject
{
    public FilterField Field { get; } = field;

    public string Title { get; } = title;

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>False for the last field left on.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; set; } = true;

    partial void OnIsOnChanged(bool value) => changed();
}
