using System.Text.Json.Serialization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Media;

/// <summary>A user rule (spec/40): when the condition holds, the cell of that field is drawn in the colour.</summary>
public sealed record HighlightRule(MediaField Field, FilterOperator Operator, string Value, string Value2, string Color)
{
    public string Describe() => RuleText.Describe(Field, Operator, Value, Value2);
}

/// <summary>A rule of a group of "Accepted files" (spec/40): a file belongs to the group when all its rules hold.</summary>
public sealed record AcceptedRule(MediaField Field, FilterOperator Operator, string Value, string Value2)
{
    public string Describe() => RuleText.Describe(Field, Operator, Value, Value2);
}

/// <summary>A group of "Accepted files" (spec/40): its rules decide which files belong to it, its colour colours their rows.</summary>
public sealed record AcceptedGroup(string Name, bool IsEnabled, string Color, EquatableArray<AcceptedRule> Rules)
{
    /// <summary>What the list and the tooltips call the group.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Unnamed group" : Name;
}

/// <summary>A colour groups and Field rules can use (spec/40): no custom colours.</summary>
public sealed record RuleColor(string Name, string Hex);

/// <summary>How a rule reads in a tooltip.</summary>
internal static class RuleText
{
    public static string Describe(MediaField field, FilterOperator op, string value, string value2)
    {
        var name = MediaValues.DisplayName(field);
        return op switch
        {
            FilterOperator.Yes => $"{name}: yes",
            FilterOperator.No => $"{name}: no",
            FilterOperator.Between => $"{name} {MediaCondition.OperatorLabel(op)} {value} and {value2}",
            _ => $"{name} {MediaCondition.OperatorLabel(op)} {value}",
        };
    }
}

/// <summary>Highlight rules in the settings; in Field rules and among the groups the first that matches wins, so the order matters.</summary>
public sealed record HighlightSettings
{
    public const int MaxRules = 100;

    public const int MaxGroups = 50;

    public const int MaxGroupNameLength = 60;

    public const string DefaultColor = "#4DD8FF";

    /// <summary>Opacity of a colour over a row (of 255): the selection shows through and the values stay readable.</summary>
    public const byte RowOpacity = 0x38;

    /// <summary>The row of a rejected file, in no group (spec/40): what it means is not on the list of colours.</summary>
    public const string RejectedRowColor = "#55C62828";

    /// <summary>The colour of a rejected file where it is drawn solid, in the title of its section.</summary>
    public const string RejectedColor = "#E53935";

    public EquatableArray<HighlightRule> Rules { get; init; }

    /// <summary>The groups of "Accepted files": they colour the rows; in order, the first group that matches wins.</summary>
    public EquatableArray<AcceptedGroup> Groups { get; init; }

    /// <summary>The rules of the Master group (spec/40): they apply to every group, unless the group has a rule of its own on the same column.</summary>
    public EquatableArray<AcceptedRule> MasterRules { get; init; }

    /// <summary>Only read from a settings file saved before the groups: they become one green group, see <see cref="NormalizeGroups"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public EquatableArray<AcceptedRule> AcceptedRules { get; init; }

    /// <summary>
    /// The colours of groups and Field rules: different hues, red left out as it means "rejected". Readable on the list and on a row of any
    /// colour (tested).
    /// </summary>
    public static IReadOnlyList<RuleColor> Colors { get; } =
    [
        new("Sky", "#4DD8FF"), new("Blue", "#7C9CFF"), new("Purple", "#C084FF"), new("Magenta", "#FF66CC"), new("Orange", "#FF9933"),
        new("Yellow", "#FFEB3B"), new("Green", "#66E04C"), new("Teal", "#20E3B2"), new("Tan", "#C9A27A"), new("Lime", "#B4F000"),
    ];

    /// <summary>Fields that can have rules: every media column (Audio and Audio channels exist only in the filter).</summary>
    public static IReadOnlyList<MediaField> RuleFields { get; } =
        [.. Enum.GetValues<MediaField>().Where(f => f is not MediaField.HasAudio and not MediaField.AudioChannels)];

    /// <summary>The preset closest to a colour saved before the presets changed.</summary>
    public static string NearestColor(string? color)
    {
        if (!Rgb.TryParseHex(color, out var rgb))
        {
            return DefaultColor;
        }

        return Colors.MinBy(c =>
        {
            _ = Rgb.TryParseHex(c.Hex, out var preset);
            int r = rgb.R - preset.R, g = rgb.G - preset.G, b = rgb.B - preset.B;
            return (r * r) + (g * g) + (b * b);
        })!.Hex;
    }

    /// <summary>The first colour no group uses, so a new group looks different from the others.</summary>
    public static string NextGroupColor(IEnumerable<string> used)
    {
        var taken = used.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Colors.FirstOrDefault(c => !taken.Contains(c.Hex))?.Hex ?? DefaultColor;
    }

    public static EquatableArray<AcceptedRule> NormalizeAccepted(IEnumerable<AcceptedRule?>? rules) =>
        new((rules ?? [])
            .Where(r => r is not null && RuleFields.Contains(r.Field))
            .Select(r => r! with
            {
                Value = r.Value ?? "",
                Value2 = r.Value2 ?? "",
                Operator = MediaCondition.RuleOperator(r.Field, r.Operator),
            })
            .Take(MaxRules));

    /// <summary>
    /// Drops broken entries, keeps the order. A settings file from before the groups has only <paramref name="oldRules"/>: they keep working as
    /// one green group.
    /// </summary>
    public static EquatableArray<AcceptedGroup> NormalizeGroups(IEnumerable<AcceptedGroup?>? groups, IEnumerable<AcceptedRule?>? oldRules = null)
    {
        var normalized = (groups ?? [])
            .Where(g => g is not null)
            .Select(g => g! with
            {
                Name = Shorten((g.Name ?? "").Trim()),
                Color = NearestColor(g.Color),
                Rules = NormalizeAccepted(g.Rules),
            })
            .Take(MaxGroups)
            .ToList();
        if (normalized.Count == 0 && NormalizeAccepted(oldRules) is { Count: > 0 } rules)
        {
            normalized.Add(new AcceptedGroup("Accepted", true, Colors.First(c => c.Name == "Green").Hex, rules));
        }

        return new(normalized);
    }

    /// <summary>Drops broken entries, keeps the order, at most <see cref="MaxRules"/>.</summary>
    public static EquatableArray<HighlightRule> Normalize(IEnumerable<HighlightRule?>? rules) =>
        new((rules ?? [])
            .Where(r => r is not null && RuleFields.Contains(r.Field))
            .Select(r => r! with
            {
                Value = r.Value ?? "",
                Value2 = r.Value2 ?? "",
                Operator = MediaCondition.RuleOperator(r.Field, r.Operator),
                Color = NearestColor(r.Color),
            })
            .Take(MaxRules));

    private static string Shorten(string name) => name.Length > MaxGroupNameLength ? name[..MaxGroupNameLength] : name;
}

/// <summary>The rules ready to test cells. Rules with an empty or unreadable value do nothing.</summary>
public sealed class HighlightMatcher
{
    private readonly Dictionary<MediaField, List<(Func<MediaInfo, bool> Test, HighlightRule Rule)>> _byField = [];

    private HighlightMatcher()
    {
    }

    public static HighlightMatcher Empty { get; } = new();

    public static HighlightMatcher Create(IEnumerable<HighlightRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var matcher = new HighlightMatcher();
        foreach (var rule in rules)
        {
            var test = MediaCondition.CompileRule(rule.Field, rule.Operator, rule.Value, rule.Value2, out _);
            if (test is null)
            {
                continue;
            }

            if (!matcher._byField.TryGetValue(rule.Field, out var list))
            {
                list = [];
                matcher._byField.Add(rule.Field, list);
            }

            list.Add((test, rule));
        }

        return matcher;
    }

    /// <summary>The colour of the first rule that matches this field, or null. An empty cell has nothing to colour.</summary>
    public string? ColorFor(MediaInfo info, MediaField field) => RuleFor(info, field)?.Color;

    /// <summary>The first rule that matches this field, or null: its colour and the reason in the tooltip. A cell with "-" or "?" is never coloured.</summary>
    public HighlightRule? RuleFor(MediaInfo info, MediaField field)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (!_byField.TryGetValue(field, out var list) || MediaValues.Read(info, field).IsEmpty || MediaValues.IsNotKnown(info, field))
        {
            return null;
        }

        foreach (var (test, rule) in list)
        {
            if (test(info))
            {
                return rule;
            }
        }

        return null;
    }
}

/// <summary>What "Accepted files" says about a file (spec/40).</summary>
public enum AcceptedVerdict
{
    /// <summary>No colour: no active group, no values yet, or a value the metadata cannot tell.</summary>
    Neutral,

    /// <summary>In a group: the row has its colour.</summary>
    Accepted,

    /// <summary>Rejected: in no group, with at least one active. The row is red.</summary>
    Rejected,
}

/// <summary>The verdict, the reason shown in the tooltip of the row and, for an accepted file, its group.</summary>
public sealed record AcceptedResult(AcceptedVerdict Verdict, string Reason, AcceptedGroup? Group = null)
{
    public static AcceptedResult None { get; } = new(AcceptedVerdict.Neutral, "");
}

/// <summary>The active groups of "Accepted files" ready to test files. Off groups and rules with an empty or unreadable value do nothing.</summary>
public sealed class AcceptedMatcher
{
    /// <summary>What <see cref="SectionOf"/> says for a rejected file: in no group.</summary>
    public const int Rejected = -1;

    /// <summary>What <see cref="SectionOf"/> says for a file that cannot be decided: no values yet, or a value the metadata cannot tell.</summary>
    public const int NotDecided = -2;

    /// <summary>How many groups a tooltip goes through: the reason of a rejected file has to fit on the screen.</summary>
    private const int MaxGroupsInReason = 5;

    private readonly List<ActiveGroup> _groups = [];

    private AcceptedMatcher()
    {
    }

    private enum Match
    {
        Yes,
        No,
        NotKnown,
    }

    public static AcceptedMatcher Empty { get; } = new();

    /// <summary>The groups in use, in order: on, with at least one usable rule.</summary>
    public IReadOnlyList<AcceptedGroup> ActiveGroups => [.. _groups.Select(g => g.Group)];

    public bool HasActiveGroups => _groups.Count > 0;

    /// <summary>
    /// Only a rule of its own makes a group active: <paramref name="masterRules"/> alone do nothing. They join every active group, except where
    /// the group has a usable rule on the same column, which then wins.
    /// </summary>
    public static AcceptedMatcher Create(IEnumerable<AcceptedGroup> groups, IEnumerable<AcceptedRule>? masterRules = null)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var master = Usable(masterRules ?? [], fromMaster: true);
        var matcher = new AcceptedMatcher();
        foreach (var group in groups.Where(g => g.IsEnabled))
        {
            var own = Usable(group.Rules, fromMaster: false);
            if (own.Count > 0)
            {
                var columns = own.Select(r => r.Rule.Field).ToHashSet();
                matcher._groups.Add(new ActiveGroup(group, [.. master.Where(r => !columns.Contains(r.Rule.Field)), .. own]));
            }
        }

        return matcher;
    }

    private static List<ActiveRule> Usable(IEnumerable<AcceptedRule> rules, bool fromMaster)
    {
        var usable = new List<ActiveRule>();
        foreach (var rule in rules)
        {
            if (MediaCondition.CompileRule(rule.Field, rule.Operator, rule.Value, rule.Value2, out _) is { } test)
            {
                usable.Add(new ActiveRule(rule, test, fromMaster));
            }
        }

        return usable;
    }

    /// <summary>The rules an active group really tests, its Master group rules included, as a tooltip reads them.</summary>
    public IEnumerable<string> RuleTexts(int activeGroup) => _groups[activeGroup].Rules.Select(r => r.Text);

    /// <summary>The groups a file failed, each with the rules it did not pass, all of them: what "Export rejected" writes.</summary>
    public IReadOnlyList<GroupFailure> FailuresOf(MediaInfo media)
    {
        ArgumentNullException.ThrowIfNull(media);
        return [.. _groups.Where(g => Test(g, media) == Match.No).Select(g => new GroupFailure(g.Group, [.. FailedRules(g, media)]))];
    }

    /// <summary>Whether a group holds a usable rule: without one it is not active, whatever its switch says.</summary>
    public static bool HasUsableRule(IEnumerable<AcceptedRule> rules) =>
        rules.Any(r => MediaCondition.CompileRule(r.Field, r.Operator, r.Value, r.Value2, out _) is not null);

    /// <summary>
    /// The index in <see cref="ActiveGroups"/> of the first group the file matches, else <see cref="Rejected"/> when a group really failed it and
    /// <see cref="NotDecided"/> when none could tell. Walks every file of the list in the "By group" view, so it builds no text.
    /// </summary>
    public int SectionOf(MediaInfo? media)
    {
        if (media is null)
        {
            return NotDecided;
        }

        var failed = false;
        for (var i = 0; i < _groups.Count; i++)
        {
            switch (Test(_groups[i], media))
            {
                case Match.Yes:
                    return i;
                case Match.No:
                    failed = true;
                    break;
            }
        }

        return failed ? Rejected : NotDecided;
    }

    /// <summary>
    /// The first group that matches colours the row; a file that only failed groups is red; one no group could test stays neutral. Null media
    /// (waiting, timeout, unreadable) is neutral.
    /// </summary>
    public AcceptedResult Evaluate(MediaInfo? media)
    {
        if (media is null || _groups.Count == 0)
        {
            return AcceptedResult.None;
        }

        var section = SectionOf(media);
        if (section >= 0)
        {
            var group = _groups[section].Group;
            var others = _groups.Skip(section + 1).Where(g => Test(g, media) == Match.Yes).Select(g => Quote(g.Group)).ToList();
            var also = others.Count > 0 ? $"{Environment.NewLine}It also matches {string.Join(", ", others)}: the first group in the list wins." : "";
            return new AcceptedResult(AcceptedVerdict.Accepted, $"In the group {Quote(group)}: every rule matches.{also}", group);
        }

        return section == NotDecided
            ? new AcceptedResult(AcceptedVerdict.Neutral, "Not decided: on this file the values the rules test are - or ?.")
            : new AcceptedResult(AcceptedVerdict.Rejected, "Rejected:" + Reasons(media, Match.No));
    }

    /// <summary>
    /// A field the file does not have ("-") or the metadata cannot tell ("?") is left out (spec/40). Rules on the same column are alternatives:
    /// one of them is enough ("is HAP" or "is HAP Alpha"), except "is not" rules, which must all pass; different columns must all pass
    /// (decision M5-9). With no rule left the group cannot tell, it neither takes the file nor fails it.
    /// </summary>
    private static Match Test(ActiveGroup group, MediaInfo media)
    {
        var tested = false;
        foreach (var column in group.Columns)
        {
            if (Counts(column.Field, media))
            {
                tested = true;
                if (!column.Passes(media))
                {
                    return Match.No;
                }
            }
        }

        return tested ? Match.Yes : Match.NotKnown;
    }

    private static bool Counts(MediaField field, MediaInfo media) => !MediaValues.Read(media, field).IsEmpty && !MediaValues.IsNotKnown(media, field);

    /// <summary>The failed "is not" rules one by one, and the alternatives of a column as one line ("Video codec is HAP or is HAP Alpha").</summary>
    private static IEnumerable<RuleFailure> FailedRules(ActiveGroup group, MediaInfo media)
    {
        foreach (var column in group.Columns.Where(c => Counts(c.Field, media)))
        {
            var actual = MediaValues.Read(media, column.Field).Text;
            foreach (var rule in column.Required.Where(r => !r.Test(media)))
            {
                yield return new RuleFailure(rule.Rule, rule.Text, actual, rule.Rule.Describe());
            }

            if (column.Alternatives.Count > 0 && !column.Alternatives.Any(r => r.Test(media)))
            {
                yield return new RuleFailure(
                    column.Alternatives[0].Rule,
                    JoinAlternatives(column.Field, column.Alternatives.Select(r => r.Text)),
                    actual,
                    JoinAlternatives(column.Field, column.Alternatives.Select(r => r.Rule.Describe())));
            }
        }
    }

    /// <summary>"Video codec is HAP or is HAP Alpha": the column name is written once.</summary>
    private static string JoinAlternatives(MediaField field, IEnumerable<string> texts)
    {
        var prefix = MediaValues.DisplayName(field) + " ";
        var list = texts.ToList();
        return list[0] + string.Concat(list.Skip(1).Select(t => " or " + (t.StartsWith(prefix, StringComparison.Ordinal) ? t[prefix.Length..] : t)));
    }

    private static IEnumerable<string> GroupLines(ActiveGroup group, MediaInfo media) =>
        FailedRules(group, media).Select(f => f.Line).Prepend(Quote(group.Group));

    private static string Quote(AcceptedGroup group) => $"\"{group.DisplayName}\"";

    private string Reasons(MediaInfo media, Match wanted)
    {
        var groups = _groups.Where(g => Test(g, media) == wanted).ToList();
        var lines = groups.Take(MaxGroupsInReason).SelectMany(g => GroupLines(g, media));
        string[] more = groups.Count > MaxGroupsInReason ? [$"and {groups.Count - MaxGroupsInReason} more groups"] : [];
        return string.Concat(lines.Concat(more).Select(l => Environment.NewLine + l));
    }

    private sealed record ActiveRule(AcceptedRule Rule, Func<MediaInfo, bool> Test, bool FromMaster)
    {
        public string Text => FromMaster ? $"{Rule.Describe()} (Master group)" : Rule.Describe();
    }

    private sealed record ActiveGroup(AcceptedGroup Group, List<ActiveRule> Rules)
    {
        public IReadOnlyList<ActiveColumn> Columns { get; } = [.. Rules.GroupBy(r => r.Rule.Field).Select(g => new ActiveColumn(
            g.Key,
            [.. g.Where(r => r.Rule.Operator == FilterOperator.IsNot)],
            [.. g.Where(r => r.Rule.Operator != FilterOperator.IsNot)]))];
    }

    /// <summary>The rules of one column: every "is not" must pass, and one of the others when there are any.</summary>
    private sealed record ActiveColumn(MediaField Field, List<ActiveRule> Required, List<ActiveRule> Alternatives)
    {
        public bool Passes(MediaInfo media) => Required.All(r => r.Test(media)) && (Alternatives.Count == 0 || Alternatives.Any(r => r.Test(media)));
    }
}

/// <summary>A rule a file did not pass (or the alternatives of a column, none passed): <see cref="Actual"/> is what the file has, <see cref="Required"/> the rule naming no group.</summary>
public sealed record RuleFailure(AcceptedRule Rule, string RuleText, string Actual, string Required)
{
    /// <summary>How the row tooltip reads it.</summary>
    public string Line => $"- {Reason}";

    /// <summary>The rule and what the file has instead.</summary>
    public string Reason => $"{RuleText}: this file has {Actual}";

    /// <summary>The rule and what the file has, naming no group: how Export rejected writes it.</summary>
    public string ExportReason => $"{Required}: this file has {Actual}";
}

/// <summary>A group a file failed and the rules that made it fail.</summary>
public sealed record GroupFailure(AcceptedGroup Group, IReadOnlyList<RuleFailure> Rules);
