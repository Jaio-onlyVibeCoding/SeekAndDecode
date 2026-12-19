using System.Globalization;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.Core.Conversion;

/// <summary>
/// Where outputs go and how they are named (spec/60 "Output rules", spec/65 rule 6). Serialisable; the template is ready for more tokens and
/// for keeping the source folder hierarchy later.
/// </summary>
public sealed record OutputRules
{
    public const string DefaultTemplate = "{name}";

    /// <summary>On by default (decision M5-2).</summary>
    public bool SaveInSourceFolder { get; init; } = true;

    /// <summary>The chosen output folder, used when <see cref="SaveInSourceFolder"/> is off.</summary>
    public string? Folder { get; init; }

    /// <summary>Appended to the name, before the extension.</summary>
    public string Suffix { get; init; } = "";

    /// <summary>Tokens: <c>{name}</c> (the source name without extension). Only the default is used for now.</summary>
    public string Template { get; init; } = DefaultTemplate;
}

/// <summary>Where one output goes, or why it cannot be planned (then <see cref="Path"/> is null).</summary>
public sealed record OutputTarget(string? Path, string? Problem)
{
    public bool IsValid => Path is not null;
}

/// <summary>The answer to "the output file already exists" (spec/60).</summary>
public enum ConflictChoice
{
    Overwrite,
    RenameAutomatically,
    Skip,
}

/// <summary>What happens to one output after the conflict rules: its final path, or skipped.</summary>
public sealed record ConflictOutcome(string? Path, bool Skipped, string? Note);

public static class OutputNaming
{
    public const string NoFolder = "Choose an output folder, or check \"Save in the source file's folder\".";
    public const string SameAsSource = "The output would replace the source file: add a suffix or choose another folder.";
    public const string ProtectedNote = "Not overwritten: the file is a source of a conversion, so the output got a new name.";
    public const string PartExtension = ".part";

    /// <summary>The template with its tokens replaced, plus the suffix. Unknown tokens stay as they are typed.</summary>
    public static string ApplyTemplate(string template, string sourceName, string suffix)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        var text = string.IsNullOrEmpty(template) ? OutputRules.DefaultTemplate : template;
        return text.Replace("{name}", sourceName, StringComparison.OrdinalIgnoreCase) + (suffix ?? "");
    }

    /// <summary>The output path of one source with these rules: same name, the function's extension, the part's suffix (_a1 ...).</summary>
    public static OutputTarget Target(string sourcePath, ConversionFunction function, OutputPart part, OutputRules rules)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(rules);
        var folder = rules.SaveInSourceFolder ? Path.GetDirectoryName(sourcePath) : rules.Folder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            return new OutputTarget(null, NoFolder);
        }

        var stem = ApplyTemplate(rules.Template, Path.GetFileNameWithoutExtension(sourcePath), rules.Suffix) + part.NameSuffix;
        var name = stem + function.Extension;
        if (RenamePlanner.ValidateName(name) is { } problem)
        {
            return new OutputTarget(null, $"The output name \"{name}\" is not valid: {LowerFirst(problem)}.");
        }

        var path = Path.Combine(folder, name);
        return PathKey.AreEqual(path, sourcePath) ? new OutputTarget(null, SameAsSource) : new OutputTarget(path, null);
    }

    /// <summary>The numbered form of a taken name, the same for every feature: "clip" + 2 + ".mov" = "clip_2.mov" (decision R3-1).</summary>
    public static string NumberedName(string stem, int number, string extension) =>
        string.Create(CultureInfo.InvariantCulture, $"{stem}_{number}{extension}");

    /// <summary>"clip_2.mov", "clip_3.mov"...: the first name not taken (on disk or by another output of the queue; decision R3-1).</summary>
    public static string NumberedPath(string path, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(taken);
        var folder = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var n = 2; ; n++)
        {
            var candidate = Path.Combine(folder, NumberedName(stem, n, extension));
            if (!taken(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// Applies the user's answer to an output whose name is taken. Overwrite never touches a protected file (a source of a conversion,
    /// or an output another job of the queue will write): that output gets a numbered name instead, with a note.
    /// </summary>
    public static ConflictOutcome Resolve(string path, ConflictChoice choice, Func<string, bool> taken, Func<string, bool> isProtected)
    {
        ArgumentNullException.ThrowIfNull(isProtected);
        return choice switch
        {
            ConflictChoice.Skip => new ConflictOutcome(null, true, null),
            ConflictChoice.Overwrite when !isProtected(path) => new ConflictOutcome(path, false, null),
            ConflictChoice.Overwrite => new ConflictOutcome(NumberedPath(path, p => taken(p) || isProtected(p)), false, ProtectedNote),
            _ => new ConflictOutcome(NumberedPath(path, p => taken(p) || isProtected(p)), false, null),
        };
    }

    /// <summary>The temporary name ffmpeg writes in the destination folder: "clip.mov.part", else "clip.mov.2.part" and so on.</summary>
    public static string TemporaryPath(string finalPath, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(finalPath);
        ArgumentNullException.ThrowIfNull(taken);
        var first = finalPath + PartExtension;
        if (!taken(first))
        {
            return first;
        }

        for (var n = 2; ; n++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{finalPath}.{n}{PartExtension}");
            if (!taken(candidate))
            {
                return candidate;
            }
        }
    }

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];
}

/// <summary>
/// The "Apply to all" memory of the conflict question for one Convert action: once answered with Apply to all, the same choice
/// is used for the next conflicts without asking.
/// </summary>
public sealed class ConflictAnswers
{
    public ConflictChoice? Remembered { get; private set; }

    public void Answer(ConflictChoice choice, bool applyToAll)
    {
        if (applyToAll)
        {
            Remembered = choice;
        }
    }
}
