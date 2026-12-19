namespace SeekAndDecode.Core.Minigame;

/// <summary>
/// A game for the minigame panel (spec/90, decision M6-12). It runs inside the game process, which hands it the clicks and keys and draws its
/// scene; it never touches files, the network or the app. Clicks are in design units of <see cref="MinigameScene"/>.
/// </summary>
public interface IMinigameGame
{
    /// <summary>A click on the picture; true when the picture changed.</summary>
    bool Click(int x, int y);

    /// <summary>A key while the panel has the focus (Avalonia key name); true when the picture changed.</summary>
    bool Key(string key);

    /// <summary>About 30 times a second while the panel is open and the window active; true when the picture changed (animations).</summary>
    bool Tick();

    MinigameScene Render();

    /// <summary>The game state to keep in the settings, as JSON, when it changed since the last call (null = nothing new, "" = forget it).</summary>
    string? TakeSave();

    /// <summary>The game pauses or ends: the next <see cref="TakeSave"/> gives the state as it is now.</summary>
    void SaveNow();
}

/// <summary>Turns the minigame panel on (spec/90). Off since decision M6-12: no game exists yet, so the panel and its entries are hidden.</summary>
public static class MinigameFeature
{
    public const bool Enabled = false;

    /// <summary>The game the process runs, from the state the app saved (null = none).</summary>
    public static IMinigameGame Create(string? saved, uint seed) => new PlaceholderGame();
}

/// <summary>The screen shown until a real game is written: a title and a line, no input.</summary>
public sealed class PlaceholderGame : IMinigameGame
{
    public const string Title = "Minigame";
    public const string Line = "No game yet.";

    public bool Click(int x, int y) => false;

    public bool Key(string key) => false;

    public bool Tick() => false;

    public string? TakeSave() => null;

    public void SaveNow()
    {
    }

    public MinigameScene Render()
    {
        var scene = new MinigameScene();
        scene.Add(new RectItem(20, 250, MinigameScene.Width - 40, 140, Palette.Panel, Palette.Border, 2, 8));
        scene.Add(new TextItem(20, 280, Title, 30, Palette.Gold, TextAlign.Center, MinigameScene.Width - 40, Bold: true));
        scene.Add(new TextItem(20, 335, Line, 16, Palette.Grey, TextAlign.Center, MinigameScene.Width - 40));
        return scene;
    }
}
