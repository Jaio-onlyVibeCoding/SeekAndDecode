using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Settings > Highlight rules (spec/40): the groups of Accepted files and the Field rules. Add, edit, remove and reorder.
/// Every change is saved and shows in the list at once.
/// </summary>
public sealed partial class HighlightRulesViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private bool _loading;

    public HighlightRulesViewModel(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Load();
    }

    public ObservableCollection<HighlightRuleViewModel> Rules { get; } = [];

    /// <summary>The Master group (spec/40): always first, only its rules count, so name, colour and switch are not used.</summary>
    [ObservableProperty]
    public partial AcceptedGroupViewModel Master { get; private set; } = null!;

    public ObservableCollection<AcceptedGroupViewModel> Groups { get; } = [];

    public bool HasRules => Rules.Count > 0;

    public bool CanAddRule => Rules.Count < HighlightSettings.MaxRules;

    public bool HasGroups => Groups.Count > 0;

    public bool CanAddGroup => Groups.Count < HighlightSettings.MaxGroups;

    public void Load()
    {
        _loading = true;
        Rules.Clear();
        foreach (var rule in _settings.Current.Highlight.Rules)
        {
            Rules.Add(new HighlightRuleViewModel(rule, Save));
        }

        Master = new AcceptedGroupViewModel(new AcceptedGroup("Master group", true, HighlightSettings.DefaultColor, _settings.Current.Highlight.MasterRules), Save);
        Groups.Clear();
        foreach (var group in _settings.Current.Highlight.Groups)
        {
            Groups.Add(new AcceptedGroupViewModel(group, Save));
        }

        _loading = false;
        RaiseChanged();
    }

    [RelayCommand]
    private void AddRule()
    {
        if (CanAddRule)
        {
            var rule = new HighlightRuleViewModel(new HighlightRule(MediaField.VideoCodec, FilterOperator.Is, "", "", HighlightSettings.DefaultColor), Save);
            Rules.Add(rule);
            Save();
        }
    }

    [RelayCommand]
    private void RemoveRule(HighlightRuleViewModel? rule)
    {
        if (rule is not null && Rules.Remove(rule))
        {
            Save();
        }
    }

    [RelayCommand]
    private void MoveRuleUp(HighlightRuleViewModel? rule) => Move(Rules, rule, -1);

    [RelayCommand]
    private void MoveRuleDown(HighlightRuleViewModel? rule) => Move(Rules, rule, 1);

    /// <summary>A new group has a name of its own, a colour no other group uses and a rule ready to be written.</summary>
    [RelayCommand]
    private void AddGroup()
    {
        if (CanAddGroup)
        {
            var number = Groups.Count + 1;
            while (Groups.Any(g => g.Name == $"Group {number}"))
            {
                number++;
            }

            var color = HighlightSettings.NextGroupColor(Groups.Select(g => g.Colors.Selected.Hex));
            var rule = new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, "", "");
            Groups.Add(new AcceptedGroupViewModel(new AcceptedGroup($"Group {number}", true, color, new([rule])), Save));
            Save();
        }
    }

    [RelayCommand]
    private void RemoveGroup(AcceptedGroupViewModel? group)
    {
        if (group is not null && Groups.Remove(group))
        {
            Save();
        }
    }

    [RelayCommand]
    private void MoveGroupUp(AcceptedGroupViewModel? group) => Move(Groups, group, -1);

    [RelayCommand]
    private void MoveGroupDown(AcceptedGroupViewModel? group) => Move(Groups, group, 1);

    private void Move<T>(ObservableCollection<T> list, T? item, int delta)
        where T : class
    {
        var index = item is null ? -1 : list.IndexOf(item);
        if (index >= 0 && index + delta >= 0 && index + delta < list.Count)
        {
            list.Move(index, index + delta);
            Save();
        }
    }

    private void Save()
    {
        if (_loading)
        {
            return;
        }

        var rules = HighlightSettings.Normalize(Rules.Select(r => r.ToRule()));
        var groups = HighlightSettings.NormalizeGroups(Groups.Select(g => g.ToGroup()));
        var master = HighlightSettings.NormalizeAccepted(Master.Rules.Select(r => r.ToRule()));
        _settings.Update(s => s with { Highlight = s.Highlight with { Rules = rules, Groups = groups, MasterRules = master } });
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        OnPropertyChanged(nameof(HasRules));
        OnPropertyChanged(nameof(CanAddRule));
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(CanAddGroup));
        for (var i = 0; i < Rules.Count; i++)
        {
            Rules[i].SetPosition(i > 0, i < Rules.Count - 1);
        }

        for (var i = 0; i < Groups.Count; i++)
        {
            Groups[i].SetPosition(i > 0, i < Groups.Count - 1);
        }
    }
}

/// <summary>One group of Accepted files: name, on or off, colour and its rules.</summary>
public sealed partial class AcceptedGroupViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly bool _loading;

    public AcceptedGroupViewModel(AcceptedGroup group, Action changed)
    {
        ArgumentNullException.ThrowIfNull(group);
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _loading = true;
        Name = group.Name;
        IsEnabled = group.IsEnabled;
        Colors = new ColorChoiceViewModel(group.Color, Changed);
        foreach (var rule in group.Rules)
        {
            Rules.Add(new AcceptedRuleViewModel(rule, Changed));
        }

        _loading = false;
    }

    public ColorChoiceViewModel Colors { get; }

    public ObservableCollection<AcceptedRuleViewModel> Rules { get; } = [];

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>A group switched off is ignored and stays in the list.</summary>
    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; private set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; private set; }

    public bool CanAddRule => Rules.Count < HighlightSettings.MaxRules;

    /// <summary>Why the group does nothing: it takes no files and does not turn the others red.</summary>
    public string StatusText =>
        !IsEnabled ? "Off: this group is ignored."
        : !AcceptedMatcher.HasUsableRule(Rules.Select(r => r.ToRule())) ? "Not active yet: write a value in a rule."
        : "";

    public AcceptedGroup ToGroup() => new(Name, IsEnabled, Colors.Selected.Hex, new(Rules.Select(r => r.ToRule())));

    internal void SetPosition(bool canMoveUp, bool canMoveDown)
    {
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
    }

    partial void OnNameChanged(string value) => Changed();

    partial void OnIsEnabledChanged(bool value) => Changed();

    [RelayCommand]
    private void AddRule()
    {
        if (CanAddRule)
        {
            Rules.Add(new AcceptedRuleViewModel(new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, "", ""), Changed));
            Changed();
        }
    }

    [RelayCommand]
    private void RemoveRule(AcceptedRuleViewModel? rule)
    {
        if (rule is not null && Rules.Remove(rule))
        {
            Changed();
        }
    }

    private void Changed()
    {
        if (_loading)
        {
            return;
        }

        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(CanAddRule));
        _changed();
    }
}

/// <summary>What a line of Accepted files and a line of Field rules share: column, comparison and value(s).</summary>
public abstract partial class MediaRuleViewModel : ObservableObject
{
    public static IReadOnlyList<Choice<MediaField>> FieldChoices { get; } =
        [.. HighlightSettings.RuleFields.Select(f => new Choice<MediaField>(f, MediaValues.DisplayName(f)))];

    private readonly Action _changed;
    private readonly bool _loading;

    protected MediaRuleViewModel(MediaField field, FilterOperator op, string value, string value2, Action changed)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _loading = true;
        SelectedField = FieldChoices.First(c => c.Value == field);
        SelectedOperator = OperatorChoices.FirstOrDefault(c => c.Value == op) ?? OperatorChoices[0];
        Value = value;
        Value2 = value2;
        _loading = false;
        RaiseShown();
    }

    [ObservableProperty]
    public partial Choice<MediaField> SelectedField { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice<FilterOperator>> OperatorChoices { get; private set; } = [];

    [ObservableProperty]
    public partial Choice<FilterOperator>? SelectedOperator { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    public partial string Value2 { get; set; } = "";

    /// <summary>A number that cannot be read: the rule does nothing until it is corrected.</summary>
    [ObservableProperty]
    public partial string ValueError { get; private set; } = "";

    public bool ShowValue => SelectedOperator?.Value is not (FilterOperator.Yes or FilterOperator.No);

    public bool ShowValue2 => SelectedOperator?.Value == FilterOperator.Between;

    public string ValueHint => SelectedField.Value switch
    {
        MediaField.VideoCodec => "e.g. HAP Q",
        MediaField.AudioCodec => "e.g. AAC",
        MediaField.Resolution => "e.g. 1920x1080",
        MediaField.AspectRatio => "e.g. 16:9",
        MediaField.Type => "Video, Image or Audio",
        MediaField.FrameRate => "e.g. 29.97",
        MediaField.Bitrate => "e.g. 8 Mb/s",
        MediaField.SampleRate => "e.g. 48 kHz",
        MediaField.DurationSeconds => "e.g. 00:04:31",
        _ => "number",
    };

    protected FilterOperator CurrentOperator => SelectedOperator?.Value ?? OperatorChoices[0].Value;

    partial void OnSelectedFieldChanged(Choice<MediaField> value)
    {
        var previous = SelectedOperator?.Value;
        OperatorChoices = [.. MediaCondition.RuleOperatorsFor(value.Value).Select(o => new Choice<FilterOperator>(o, FilterConditionViewModel.OperatorLabel(o)))];
        SelectedOperator = OperatorChoices.FirstOrDefault(c => c.Value == previous) ?? OperatorChoices[0];
        Changed();
    }

    partial void OnSelectedOperatorChanged(Choice<FilterOperator>? value) => Changed();

    partial void OnValueChanged(string value) => Changed();

    partial void OnValue2Changed(string value) => Changed();

    private void RaiseShown()
    {
        OnPropertyChanged(nameof(ShowValue));
        OnPropertyChanged(nameof(ShowValue2));
        OnPropertyChanged(nameof(ValueHint));
        MediaCondition.CompileRule(SelectedField.Value, CurrentOperator, Value.Trim(), Value2.Trim(), out var error);
        ValueError = error ?? "";
    }

    protected void Changed()
    {
        if (_loading)
        {
            return;
        }

        RaiseShown();
        _changed();
    }
}

/// <summary>One rule of a group of Accepted files.</summary>
public sealed class AcceptedRuleViewModel : MediaRuleViewModel
{
    public AcceptedRuleViewModel(AcceptedRule rule, Action changed)
        : base(rule?.Field ?? throw new ArgumentNullException(nameof(rule)), rule.Operator, rule.Value, rule.Value2, changed)
    {
    }

    public AcceptedRule ToRule() => new(SelectedField.Value, CurrentOperator, Value.Trim(), Value2.Trim());
}

/// <summary>One line of Field rules: the comparison and one of the preset colours.</summary>
public sealed partial class HighlightRuleViewModel : MediaRuleViewModel
{
    public HighlightRuleViewModel(HighlightRule rule, Action changed)
        : base(rule?.Field ?? throw new ArgumentNullException(nameof(rule)), rule.Operator, rule.Value, rule.Value2, changed)
    {
        Colors = new ColorChoiceViewModel(rule.Color, Changed);
    }

    public ColorChoiceViewModel Colors { get; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; private set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; private set; }

    public HighlightRule ToRule() => new(SelectedField.Value, CurrentOperator, Value.Trim(), Value2.Trim(), Colors.Selected.Hex);

    internal void SetPosition(bool canMoveUp, bool canMoveDown)
    {
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
    }
}

/// <summary>The choice among the preset colours of a group or a Field rule: it opens inside its line and a choice closes it.</summary>
public sealed partial class ColorChoiceViewModel : ObservableObject
{
    private readonly Action _changed;

    public ColorChoiceViewModel(string color, Action changed)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        Choices = [.. HighlightSettings.Colors.Select(c => new RuleColorSwatch(c))];
        Selected = Show(HighlightSettings.NearestColor(color));
    }

    public IReadOnlyList<RuleColorSwatch> Choices { get; }

    /// <summary>The colours are open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial RuleColorSwatch Selected { get; private set; }

    [RelayCommand]
    private void Select(RuleColorSwatch? swatch)
    {
        if (swatch is not null)
        {
            Selected = Show(swatch.Hex);
            IsOpen = false;
            _changed();
        }
    }

    private RuleColorSwatch Show(string hex)
    {
        foreach (var choice in Choices)
        {
            choice.IsSelected = choice.Hex == hex;
        }

        return Choices.First(c => c.IsSelected);
    }
}

/// <summary>A preset colour in the choice of a group or a Field rule.</summary>
public sealed partial class RuleColorSwatch(RuleColor color) : ObservableObject
{
    public string Name { get; } = color.Name;

    public string Hex { get; } = color.Hex;

    public IBrush Brush { get; } = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(color.Hex));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
