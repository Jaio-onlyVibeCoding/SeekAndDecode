using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.App.ViewModels;

/// <summary>An item of a choice list: the value and the text shown for it.</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One line of the advanced filter (spec/30): field, operator and value(s). Every change re-applies the filter.</summary>
public sealed partial class FilterConditionViewModel : ObservableObject
{
    public static IReadOnlyList<Choice<FilterField>> FieldChoices { get; } =
    [
        new(FilterField.Name, "Name"),
        new(FilterField.Extension, "Extension"),
        new(FilterField.Type, "Type"),
        new(FilterField.Folder, "Folder"),
        new(FilterField.Size, "Size"),
        new(FilterField.NameAlerts, "Name alerts"),
        new(FilterField.Checked, "Checked"),
        new(FilterField.VideoCodec, "Video codec"),
        new(FilterField.AlphaChannel, "Alpha channel"),
        new(FilterField.HasAudio, "Audio"),
        new(FilterField.AudioChannels, "Audio channels"),
        new(FilterField.AudioCodec, "Audio codec"),
        new(FilterField.Resolution, "Resolution"),
        new(FilterField.Width, "Width (px)"),
        new(FilterField.Height, "Height (px)"),
        new(FilterField.TotalPixels, "Total pixels"),
        new(FilterField.AspectRatio, "Aspect ratio"),
        new(FilterField.FrameRate, "Frame rate"),
        new(FilterField.Bitrate, "Bitrate"),
        new(FilterField.SampleRate, "Sample rate"),
        new(FilterField.BitDepth, "Bit depth"),
        new(FilterField.Interlaced, "Interlaced"),
        new(FilterField.DurationSeconds, "Duration"),
        new(FilterField.DurationFrames, "Duration (frames)"),
    ];

    public static IReadOnlyList<Choice<string>> TypeChoices { get; } =
        [new("Video", "video"), new("Image", "image"), new("Audio", "audio")];

    private readonly Action _changed;
    private readonly bool _loading;

    /// <param name="changed">Called after every change.</param>
    /// <param name="condition">The condition to load; null for a new one on the first field offered.</param>
    /// <param name="shownFields">The fields offered (Settings > Filter fields); null for all of them.</param>
    public FilterConditionViewModel(Action changed, FilterCondition? condition = null, IReadOnlyList<FilterField>? shownFields = null)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        var first = FieldChoices.First(c => shownFields is null || shownFields.Contains(c.Value)).Value;
        condition ??= new FilterCondition(first, ListFilter.OperatorsFor(first)[0]);
        _loading = true;
        _shownFields = shownFields;
        ShownFieldChoices = [.. FieldChoices.Where(c => c.Value == condition.Field || IsOffered(c.Value))];
        SelectedField = FieldChoices.First(c => c.Value == condition.Field);
        SelectedOperator = OperatorChoices.FirstOrDefault(c => c.Value == condition.Operator) ?? OperatorChoices[0];
        Value = condition.Value ?? "";
        Value2 = condition.Value2 ?? "";
        SelectedType = TypeChoices.FirstOrDefault(c => string.Equals(c.Value, Value, StringComparison.OrdinalIgnoreCase));
        _loading = false;
    }

    private IReadOnlyList<FilterField>? _shownFields;

    /// <summary>What the field box lists: the fields offered, plus the field of this condition when it is turned off, so that a saved filter keeps working.</summary>
    public System.Collections.ObjectModel.ObservableCollection<Choice<FilterField>> ShownFieldChoices { get; }

    private bool IsOffered(FilterField field) => _shownFields is null || _shownFields.Contains(field);

    /// <summary>Settings > Filter fields changed. Edits the list in place: the selected item stays in it, so the box keeps its selection.</summary>
    public void UpdateShownFields(IReadOnlyList<FilterField> shownFields)
    {
        _shownFields = shownFields;
        foreach (var stale in ShownFieldChoices.Where(c => c != SelectedField && !IsOffered(c.Value)).ToList())
        {
            ShownFieldChoices.Remove(stale);
        }

        foreach (var choice in FieldChoices.Where(c => IsOffered(c.Value)))
        {
            AddInOrder(choice);
        }
    }

    private void AddInOrder(Choice<FilterField> choice)
    {
        if (ShownFieldChoices.Contains(choice))
        {
            return;
        }

        var order = FieldChoices.ToList();
        var index = ShownFieldChoices.Count(c => order.IndexOf(c) < order.IndexOf(choice));
        ShownFieldChoices.Insert(index, choice);
    }

    [ObservableProperty]
    public partial Choice<FilterField> SelectedField { get; set; }

    /// <summary>Before the box hears of the new value: it must already be in the list.</summary>
    partial void OnSelectedFieldChanging(Choice<FilterField> value) => AddInOrder(value);

    [ObservableProperty]
    public partial IReadOnlyList<Choice<FilterOperator>> OperatorChoices { get; private set; } = [];

    [ObservableProperty]
    public partial Choice<FilterOperator>? SelectedOperator { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    public partial string Value2 { get; set; } = "";

    /// <summary>The Type field picks from a list instead of a text box.</summary>
    [ObservableProperty]
    public partial Choice<string>? SelectedType { get; set; }

    public bool IsTypeField => SelectedField.Value == FilterField.Type;

    public bool ShowValue => !IsTypeField && SelectedOperator?.Value is not (FilterOperator.Yes or FilterOperator.No);

    public bool ShowValue2 => SelectedOperator?.Value == FilterOperator.Between;

    public string ValueHint => (SelectedField.Value, SelectedOperator?.Value) switch
    {
        (_, FilterOperator.MatchesPattern) => "e.g. clip_*.mp4",
        (_, FilterOperator.MatchesRegex) => "regular expression",
        (FilterField.Extension, _) => "e.g. mp4, mov",
        (FilterField.Folder, _) => "part of the folder path",
        (FilterField.Size, FilterOperator.Between) => "from, e.g. 100 MB",
        (FilterField.Size, _) => "e.g. 700 MB",
        (FilterField.VideoCodec, _) => "e.g. HAP Q, ProRes 4444, H.264",
        (FilterField.AudioCodec, _) => "e.g. AAC, PCM 16-bit",
        (FilterField.Resolution, _) => "e.g. 1920x1080",
        (FilterField.AspectRatio, _) => "e.g. 16:9",
        (FilterField.FrameRate, _) => "e.g. 29.97",
        (FilterField.Bitrate, _) => "e.g. 8 Mb/s",
        (FilterField.SampleRate, _) => "e.g. 48 kHz",
        (FilterField.DurationSeconds, _) => "e.g. 00:04:31",
        (FilterField.Width or FilterField.Height or FilterField.TotalPixels or FilterField.BitDepth or FilterField.DurationFrames or FilterField.AudioChannels, _) => "number",
        _ => "text",
    };

    /// <summary>The tooltip of the value box: on a text value, * stands for any characters (user 2026-11-16); null elsewhere.</summary>
    public string? ValueTip => SelectedOperator?.Value is FilterOperator.MatchesPattern or FilterOperator.MatchesRegex || !IsTextField ? null
        : "* stands for any characters, also none: NotchLC* or clip_*_v2.";

    private bool IsTextField => SelectedField.Value is FilterField.Name or FilterField.Extension or FilterField.Folder
        || (ListFilter.MediaFieldOf(SelectedField.Value) is { } media && SeekAndDecode.Core.Media.MediaValues.KindOf(media) == SeekAndDecode.Core.Media.MediaValueKind.Text);

    public FilterCondition ToCondition() => new(
        SelectedField.Value,
        SelectedOperator?.Value ?? OperatorChoices[0].Value,
        IsTypeField ? SelectedType?.Value ?? "" : Value.Trim(),
        Value2.Trim());

    public static string OperatorLabel(FilterOperator op) => Core.Media.MediaCondition.OperatorLabel(op);

    partial void OnSelectedFieldChanged(Choice<FilterField> value)
    {
        var previous = SelectedOperator?.Value;
        OperatorChoices = [.. ListFilter.OperatorsFor(value.Value).Select(o => new Choice<FilterOperator>(o, OperatorLabel(o)))];
        SelectedOperator = OperatorChoices.FirstOrDefault(c => c.Value == previous) ?? OperatorChoices[0];
        if (IsTypeField && SelectedType is null && !_loading)
        {
            SelectedType = TypeChoices[0];
        }

        OnPropertyChanged(nameof(IsTypeField));
        Changed();
    }

    partial void OnSelectedOperatorChanged(Choice<FilterOperator>? value) => Changed();

    partial void OnValueChanged(string value) => Changed();

    partial void OnValue2Changed(string value) => Changed();

    partial void OnSelectedTypeChanged(Choice<string>? value) => Changed();

    private void Changed()
    {
        OnPropertyChanged(nameof(ShowValue));
        OnPropertyChanged(nameof(ShowValue2));
        OnPropertyChanged(nameof(ValueHint));
        OnPropertyChanged(nameof(ValueTip));
        if (!_loading)
        {
            _changed();
        }
    }
}
