namespace SeekAndDecode.App.ViewModels;

/// <summary>A sidebar page whose function is planned but not built yet: says what it will do (spec/20, user 2026-11-05).</summary>
public sealed class PlannedPageViewModel(string title, string description) : PageViewModel
{
    public override string Title { get; } = title;

    public string Description { get; } = description;

    public static string Milestone => "This function is not built yet. It is planned after the conversion features.";
}
