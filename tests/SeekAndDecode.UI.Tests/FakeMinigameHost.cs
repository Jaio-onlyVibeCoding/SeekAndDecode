using SeekAndDecode.Core.Minigame;
using SeekAndDecode.Infrastructure.Minigame;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// The minigame process for the UI tests: it records what the app sends and draws the game (by default the real placeholder, with the same Skia
/// renderer) at the size the panel asks, so screenshots show the true picture. Tests can give their own game and make it fail or stop.
/// </summary>
public sealed class FakeMinigameHost : IMinigameHost
{
    private readonly SeekAndDecode.App.Minigame.SkiaSceneRenderer _renderer = new();
    private byte[] _pixels = [];
    private (int Width, int Height) _size = (360, 660);
    private int _frame;

    public event EventHandler<MinigameMessage>? Received;

    public event EventHandler<string>? Stopped;

    public List<MinigameMessage> Sent { get; } = [];

    public int Starts { get; private set; }

    public bool StartWorks { get; set; } = true;

    public bool IsRunning { get; private set; }

    /// <summary>Makes the game at Start from the saved state, as the game process does.</summary>
    public Func<string?, IMinigameGame> CreateGame { get; set; } = saved => MinigameFeature.Create(saved, 7);

    public IMinigameGame? Game { get; private set; }

    public Task<bool> StartAsync(MinigameMessage start, CancellationToken cancellation)
    {
        Starts++;
        Sent.Add(start);
        if (!StartWorks)
        {
            return Task.FromResult(false);
        }

        IsRunning = true;
        Game = CreateGame(start.Text);
        _size = MinigameProtocol.Clamp(start.Width, start.Height);
        Draw();
        return Task.FromResult(true);
    }

    public void Send(MinigameMessage message)
    {
        Sent.Add(message);
        if (Game is null)
        {
            return;
        }

        if (message.Type == MinigameMessage.Resize)
        {
            _size = MinigameProtocol.Clamp(message.Width, message.Height);
        }

        var design = SceneViewport.Fit(_size.Width, _size.Height).ToDesign(message.X, message.Y);
        var changed = message.Type switch
        {
            MinigameMessage.Resize => true,
            MinigameMessage.Click => Game.Click(design.X, design.Y),
            MinigameMessage.Key when message.Text is { } key => Game.Key(key),
            _ => false,
        };
        if (changed)
        {
            Draw();
        }

        if (Game.TakeSave() is { } save)
        {
            Received?.Invoke(this, new MinigameMessage { Type = MinigameMessage.Save, Text = save });
        }
    }

    /// <summary>The size of the last picture drawn, in device pixels.</summary>
    public (int Width, int Height) Size => _size;

    /// <summary>Where a point of the game design lands on the picture, in device pixels (for tests that click on the game).</summary>
    public (int X, int Y) ToPicture(float x, float y)
    {
        var viewport = SceneViewport.Fit(_size.Width, _size.Height);
        return ((int)MathF.Round(viewport.OffsetX + (x * viewport.Scale)), (int)MathF.Round(viewport.OffsetY + (y * viewport.Scale)));
    }

    public bool CopyFrame(int index, int width, int height, byte[] target)
    {
        if (!IsRunning || (width, height) != _size || target is null || target.Length < width * height * 4)
        {
            return false;
        }

        Buffer.BlockCopy(_pixels, 0, target, 0, width * height * 4);
        return true;
    }

    /// <summary>The game crashed or hung (what the watchdog reports).</summary>
    public void Crash(string reason = "The minigame stopped answering.")
    {
        IsRunning = false;
        Game = null;
        Stopped?.Invoke(this, reason);
    }

    public void Shutdown()
    {
        IsRunning = false;
        Game = null;
    }

    public void Dispose()
    {
        Shutdown();
        _renderer.Dispose();
    }

    private void Draw()
    {
        if (_pixels.Length != _size.Width * _size.Height * 4)
        {
            _pixels = new byte[_size.Width * _size.Height * 4];
        }

        _renderer.Render(Game!.Render(), _size.Width, _size.Height, _pixels);
        Received?.Invoke(this, new MinigameMessage { Type = MinigameMessage.Frame, X = 0, Y = ++_frame, Width = _size.Width, Height = _size.Height });
    }
}

/// <summary>A game for the tests: it remembers the clicks and keys it gets and saves how many clicks it had.</summary>
public sealed class CountingGame(string? saved) : IMinigameGame
{
    private bool _changed;

    public int Clicks { get; private set; } = int.TryParse(saved, out var clicks) ? clicks : 0;

    public List<(int X, int Y)> ClickedAt { get; } = [];

    public List<string> Keys { get; } = [];

    public bool Click(int x, int y)
    {
        Clicks++;
        ClickedAt.Add((x, y));
        _changed = true;
        return true;
    }

    public bool Key(string key)
    {
        Keys.Add(key);
        return false;
    }

    public bool Tick() => false;

    public string? TakeSave()
    {
        if (!_changed)
        {
            return null;
        }

        _changed = false;
        return Clicks.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void SaveNow() => _changed = true;

    public MinigameScene Render()
    {
        var scene = new MinigameScene();
        scene.Add(new TextItem(0, 300, "Clicks " + Clicks, 20, Palette.Text, TextAlign.Center, MinigameScene.Width));
        return scene;
    }
}
