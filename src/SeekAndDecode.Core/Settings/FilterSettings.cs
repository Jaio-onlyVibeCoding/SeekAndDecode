using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Settings;

/// <summary>Filters of the Files page saved with a name (spec/30), newest first.</summary>
public sealed record FilterSettings
{
    public const int MaxSaved = 50;
    public const int MaxConditions = 20;

    public EquatableArray<SavedFilter> Saved { get; init; }

    /// <summary>Fields offered when adding a filter condition (Settings > Filter fields, spec/30). Empty, as in a file that never set them, means <see cref="DefaultShownFields"/>.</summary>
    public EquatableArray<FilterField> ShownFields { get; init; }

    /// <summary>What the list of fields shows on first run (user 2026-11-06).</summary>
    public static IReadOnlyList<FilterField> DefaultShownFields { get; } =
        [FilterField.Name, FilterField.Extension, FilterField.Resolution, FilterField.FrameRate, FilterField.VideoCodec, FilterField.Size];

    /// <summary>The fields to offer: never empty.</summary>
    public static IReadOnlyList<FilterField> Shown(FilterSettings filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        return filters.ShownFields.Count == 0 ? DefaultShownFields : [.. filters.ShownFields];
    }

    /// <summary>Known fields, each once.</summary>
    public static EquatableArray<FilterField> NormalizeShownFields(IEnumerable<FilterField>? fields) =>
        new((fields ?? []).Where(Enum.IsDefined).Distinct());

    /// <summary>Trimmed names, no blank or duplicate names (case-insensitive, first kept), only known fields and operators, at most 50.</summary>
    public static EquatableArray<SavedFilter> NormalizeSaved(IEnumerable<SavedFilter?>? saved) =>
        new((saved ?? [])
            .Where(s => s is not null)
            .Select(s => new SavedFilter((s!.Name ?? "").Trim(), NormalizeFilter(s.Filter)))
            .Where(s => s.Name.Length > 0)
            .DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSaved));

    public static ListFilter NormalizeFilter(ListFilter? filter)
    {
        filter ??= ListFilter.Empty;
        return filter with
        {
            Match = Enum.IsDefined(filter.Match) ? filter.Match : FilterMatch.All,
            Conditions = new(filter.Conditions
                .Where(c => c is not null && Enum.IsDefined(c.Field) && ListFilter.OperatorsFor(c.Field).Contains(c.Operator))
                .Select(c => c with { Value = c.Value ?? "", Value2 = c.Value2 ?? "" })
                .Take(MaxConditions)),
        };
    }
}
