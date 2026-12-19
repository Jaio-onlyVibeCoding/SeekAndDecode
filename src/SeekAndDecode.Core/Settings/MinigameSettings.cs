namespace SeekAndDecode.Core.Settings;

/// <summary>
/// The minigame (spec/90): the state the game asks to keep, as JSON, given back to it at start. Old files with the records and the run of the
/// removed Corrupt Sector game (decision M6-12) still load: those keys are ignored.
/// </summary>
public sealed record MinigameSettings
{
    public const int MaxSavedStateLength = 64 * 1024;

    /// <summary>The game state as JSON; null = none.</summary>
    public string? SavedState { get; init; }

    public MinigameSettings Normalized() => this with
    {
        SavedState = SavedState is { Length: > 0 and <= MaxSavedStateLength } ? SavedState : null,
    };
}
