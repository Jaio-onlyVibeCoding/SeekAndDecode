namespace SeekAndDecode.Core.Help;

/// <summary>Author credits (About) and the address bug reports are sent to (Bug Report page). The app never sends anything itself.</summary>
public static class AppCredits
{
    public const string Author = "Jacopo Tavianucci";

    public const string LinkedInUrl = "https://www.linkedin.com/in/jacopo-tavianucci-767b16179/";

    public const string Email = "jacopotavianucci@gmail.com";

    /// <summary>
    /// Where the source of this version is published (decisions V-3, M6-13); empty would mean "sent on request" (<see cref="SourceText"/>).
    /// scripts/package.ps1 writes the same text into READ-ME-FIRST.txt.
    /// </summary>
    public const string SourceUrl = "https://github.com/Jaio-onlyVibeCoding/SeekAndDecode";

    /// <summary>How the app was made (About).</summary>
    public const string BuiltWith =
        "Built with Claude Code, Anthropic's AI coding assistant: code, tests and documentation were written by Claude "
        + "under the direction of the author, who designed the app, chose every feature and tested it.";


    /// <summary>The license of the app itself (About).</summary>
    public const string LicenseNotice =
        "Copyright (C) 2026 " + Author + ". Free software under the GNU General Public License, version 3: you may use, share and change it "
        + "under its terms. It comes with NO WARRANTY.";

    /// <summary>Where to get the source code of the app (About, READ-ME-FIRST.txt).</summary>
    public static string SourceText => SourceUrl.Length > 0
        ? $"Source code: {SourceUrl}"
        : $"Source code: write to the author at {Email} and you get the complete source of this version.";

    /// <summary>Sidebar pages that only say what they will do (spec/90).</summary>
    public const string PlannedPages = "Slideshow Builder and Cutter";

    private const string PreviewNote = "Preview version, for feedback: " + PlannedPages + " are not ready yet.";

    /// <summary>True for a version such as "0.6.0-preview.1" (the current version, 1.0.0, is not one: decisions V-1, M6-4).</summary>
    public static bool IsPreview(string version) => version.Contains("-preview", StringComparison.OrdinalIgnoreCase);

    /// <summary>The title of the main window: a preview says so, so that a screenshot or a report shows it.</summary>
    public static string WindowTitle(string version) => IsPreview(version) ? "Seek and Decode - preview" : "Seek and Decode";

    /// <summary>First lines of About.</summary>
    public static string AboutText(string version)
    {
        var text = $"Seek and Decode {version}\nPortable media inspector and converter for Windows 10/11.";
        return IsPreview(version) ? $"{text}\n{PreviewNote}" : text;
    }
}
