namespace SeekAndDecode.Core.Settings.Transfer;

/// <summary>
/// File > Export settings / Import settings (spec/10 "Transfer between PCs", decisions M6-1 .. M6-3). The transfer file has the format of
/// settings.json (same version check and migrations), without the places and sizes of windows and panels, which belong to the monitors of a PC.
/// </summary>
public static class SettingsTransfer
{
    /// <summary>The name the export suggests, in the folder of the exe.</summary>
    public const string FileName = "SeekAndDecode-settings.json";

    /// <summary>The settings as they are written to the transfer file: window and panel places and sizes are left at their defaults.</summary>
    public static AppSettings ForExport(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var defaults = new UiSettings();
        return settings with
        {
            Ui = settings.Ui with
            {
                ConversionPanelHeight = defaults.ConversionPanelHeight,
                ConversionPanelExpanded = defaults.ConversionPanelExpanded,
                LogPanel = defaults.LogPanel,
                CollapsedSettingsSections = defaults.CollapsedSettingsSections,
            },
        };
    }

    /// <summary>The text of the transfer file.</summary>
    public static string Encode(AppSettings settings) => SettingsCodec.Encode(ForExport(settings));

    /// <summary>
    /// Reads a transfer file. A file that is not readable, or was written by a newer version of the app, is refused with a message for the user;
    /// a good one gives the groups of the Import dialog.
    /// </summary>
    public static SettingsImportReading Read(string? json, AppSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var decoded = SettingsCodec.Decode(json);
        return decoded.Status switch
        {
            SettingsDecodeStatus.Ok when decoded.Settings is { } imported =>
                new SettingsImportReading(imported, SettingsImportCatalog.Build(current, imported), null),
            SettingsDecodeStatus.TooNew =>
                new SettingsImportReading(null, [], "This settings file was written by a newer version of Seek and Decode. Update the app to import it."),
            _ => new SettingsImportReading(null, [], $"This is not a Seek and Decode settings file, or it is damaged. ({decoded.Error})"),
        };
    }

    /// <summary>
    /// The current settings with the checked items of the file applied in their order (values replace, list elements are added or replace the
    /// element with the same name), then normalised like a settings file. Unchecked settings stay as they are.
    /// </summary>
    public static AppSettings Apply(AppSettings current, IEnumerable<SettingsImportItem> checkedItems)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(checkedItems);
        var result = current;
        foreach (var item in checkedItems)
        {
            result = item.ApplyTo(result);
        }

        return SettingsCodec.Normalize(result);
    }

    /// <summary>The programs, files and folders the checked items bring, to check on this PC after the import (decision M6-3).</summary>
    public static IReadOnlyList<SettingsPath> PathsOf(IEnumerable<SettingsImportItem> checkedItems)
    {
        ArgumentNullException.ThrowIfNull(checkedItems);
        return [.. checkedItems.SelectMany(i => i.Paths).DistinctBy(p => (p.Kind, p.Path.ToUpperInvariant()))];
    }
}

/// <summary>A transfer file read for the Import dialog: the settings and their groups, or the reason it was refused.</summary>
public sealed record SettingsImportReading(AppSettings? Imported, IReadOnlyList<SettingsImportGroup> Groups, string? Problem)
{
    public bool IsOk => Problem is null;
}

/// <summary>A group of the Import dialog (one check box, opens to show its items).</summary>
public sealed record SettingsImportGroup(string Id, string Title, IReadOnlyList<SettingsImportItem> Items);

/// <summary>What a path in the settings points at, for the check after an import.</summary>
public enum SettingsPathKind
{
    Program,
    File,
    Folder,
}

/// <summary>A program, file or folder named by an imported setting.</summary>
public sealed record SettingsPath(string Label, string Path, SettingsPathKind Kind);

/// <summary>
/// One check box of the Import dialog: a setting (value) or one element of a list (a rule, a preset, a server...).
/// <see cref="Section"/> is the heading it is shown under inside its group.
/// </summary>
public sealed class SettingsImportItem
{
    private readonly Func<AppSettings, AppSettings> _apply;

    internal SettingsImportItem(string id, string section, string title, string? detail, bool isElement, bool followsGroup,
        IReadOnlyList<SettingsPath> paths, Func<AppSettings, AppSettings> apply, AppSettings current)
    {
        Id = id;
        Section = section;
        Title = title;
        Detail = detail;
        IsElement = isElement;
        FollowsGroup = followsGroup;
        Paths = paths;
        _apply = apply;
        Changed = !SettingsCodec.Normalize(apply(current)).Equals(SettingsCodec.Normalize(current));
        IsNew = isElement && Changed && NewElement(apply, current);
    }

    /// <summary>Unique in the file: group/section/name.</summary>
    public string Id { get; }

    public string Section { get; }

    public string Title { get; }

    /// <summary>A short text of the imported value, when it says more than the title (a path, a colour).</summary>
    public string? Detail { get; }

    public bool IsElement { get; }

    /// <summary>False only for "Allow overwriting files": checking its group leaves it unchecked (decision M6-2).</summary>
    public bool FollowsGroup { get; }

    /// <summary>Applying it changes something on this PC (false = the same as now).</summary>
    public bool Changed { get; }

    /// <summary>A list element this PC does not have yet (it would be added, not replace one).</summary>
    public bool IsNew { get; }

    public IReadOnlyList<SettingsPath> Paths { get; }

    public AppSettings ApplyTo(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return _apply(settings);
    }

    public override string ToString() => Id;

    private static bool NewElement(Func<AppSettings, AppSettings> apply, AppSettings current) =>
        ListCount(SettingsCodec.Normalize(apply(current))) > ListCount(SettingsCodec.Normalize(current));

    private static int ListCount(AppSettings s) =>
        s.Highlight.Rules.Count + s.Highlight.Groups.Count + s.Highlight.MasterRules.Count + s.Filters.Saved.Count + s.Import.SavedPaths.Count
        + s.NetworkShares.Servers.Count + s.Watch.Folders.Count + s.Players.Overrides.Count + s.MapBuilder.ProjectorPresets.Count + s.Slideshow.Presets.Count;
}

/// <summary>Why an imported path is listed after the import (decision M6-3).</summary>
public enum SettingsPathState
{
    /// <summary>Not on this PC.</summary>
    Missing,

    /// <summary>A folder or program on a network share (or a disk) that did not answer in time.</summary>
    NotReachable,
}

/// <summary>An imported path that does not work on this PC; the setting keeps it.</summary>
public sealed record SettingsPathProblem(SettingsPath Path, SettingsPathState State)
{
    public string Text => $"{Path.Label}: {Path.Path} ({(State == SettingsPathState.NotReachable ? "not reachable now" : Path.Kind switch
    {
        SettingsPathKind.Program => "program not found",
        SettingsPathKind.File => "file not found",
        _ => "folder not found",
    })})";
}
