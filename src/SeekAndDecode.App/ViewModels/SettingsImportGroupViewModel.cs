using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Settings.Transfer;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// A group of the Import settings dialog (decision M6-2): one check box for everything under it, an arrow that opens its settings. Checking the
/// group checks every item except "Allow overwriting files"; the box is half checked while only some items are.
/// </summary>
public sealed partial class SettingsImportGroupViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _syncing;

    public SettingsImportGroupViewModel(SettingsImportGroup group, Action changed)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(changed);
        _changed = changed;
        Id = group.Id;
        Title = group.Title;
        string? section = null;
        Items = [.. group.Items.Select(i =>
        {
            // A heading only when it says more than the group title
            var first = !string.Equals(i.Section, section, StringComparison.Ordinal) && !string.Equals(i.Section, group.Title, StringComparison.Ordinal);
            section = i.Section;
            return new SettingsImportItemViewModel(i, first ? i.Section : null, () =>
            {
                Sync();
                changed();
            });
        })];
        Sync();
    }

    public string Id { get; }

    public string Title { get; }

    public IReadOnlyList<SettingsImportItemViewModel> Items { get; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>True: every item that follows the group is checked; false: none; null: some.</summary>
    [ObservableProperty]
    public partial bool? IsChecked { get; set; }

    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    public string ExpandTip => IsExpanded ? "Hide the settings of this group" : "Show the settings of this group and choose one by one";

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandTip));

    partial void OnIsCheckedChanged(bool? value)
    {
        if (_syncing)
        {
            return;
        }

        // A click on a half checked box checks everything (the box is two-state for the user)
        var check = value != false;
        foreach (var item in Items.Where(i => i.FollowsGroup || !check))
        {
            item.SetChecked(check);
        }

        Sync();
        _changed();
    }

    /// <summary>Sets every item that follows the group (Check all / Uncheck all of the dialog).</summary>
    internal void SetAll(bool check) => IsChecked = check;

    private void Sync()
    {
        var follows = Items.Where(i => i.FollowsGroup).ToList();
        var checkedCount = follows.Count(i => i.IsChecked);
        _syncing = true;
        IsChecked = checkedCount == follows.Count && Items.All(i => i.FollowsGroup || !i.IsChecked) ? true
            : checkedCount == 0 && Items.All(i => !i.IsChecked) ? false
            : null;
        _syncing = false;
        CountText = $"{Items.Count(i => i.IsChecked)} of {Items.Count}";
    }
}

/// <summary>One check box of the Import settings dialog: a setting or one element of a list.</summary>
public sealed partial class SettingsImportItemViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _silent;

    public SettingsImportItemViewModel(SettingsImportItem item, string? heading, Action changed)
    {
        Item = item ?? throw new ArgumentNullException(nameof(item));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        Heading = heading;
        _silent = true;
        IsChecked = item.FollowsGroup; // decision M6-5: everything checked when the dialog opens, except "Allow overwriting files"
        _silent = false;
    }

    public SettingsImportItem Item { get; }

    public string Title => Item.Title;

    public string? Detail => Item.Detail;

    public bool HasDetail => !string.IsNullOrEmpty(Item.Detail);

    /// <summary>The section title shown above the first item of a section.</summary>
    public string? Heading { get; }

    public bool HasHeading => Heading is not null;

    public bool FollowsGroup => Item.FollowsGroup;

    /// <summary>Grey with "same as now": importing it changes nothing (decision M6-5).</summary>
    public bool IsSame => !Item.Changed;

    public bool IsNew => Item.IsNew;

    /// <summary>"Allow overwriting files": the amber warning next to it.</summary>
    public bool HasWarning => !Item.FollowsGroup;

    public string Tag => IsSame ? "same as now" : IsNew ? "new" : "";

    public bool HasTag => Tag.Length > 0;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    internal void SetChecked(bool value)
    {
        _silent = true;
        IsChecked = value;
        _silent = false;
    }

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_silent)
        {
            _changed();
        }
    }
}
