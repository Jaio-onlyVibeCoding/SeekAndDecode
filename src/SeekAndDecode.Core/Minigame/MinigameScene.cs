namespace SeekAndDecode.Core.Minigame;

/// <summary>Something to draw, in design units of the game picture. The game process draws it at the real panel size (decision M6-10).</summary>
public abstract record SceneItem;

/// <summary>A filled box, with an optional border of <paramref name="Border"/> units.</summary>
public sealed record RectItem(float X, float Y, float W, float H, uint Fill, uint Stroke = 0, float Border = 0, float Radius = 0) : SceneItem;

public enum TextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>
/// Text, <paramref name="Size"/> design units high. With a <paramref name="Width"/> it is aligned in the box that starts at <paramref name="X"/>
/// and, with <paramref name="Wrap"/>, goes on new lines (the renderer measures). <paramref name="Bold"/> for titles.
/// </summary>
public sealed record TextItem(float X, float Y, string Text, float Size, uint Color, TextAlign Align = TextAlign.Left, float Width = 0, bool Wrap = false,
    bool Bold = false) : SceneItem;

/// <summary>
/// A whole picture: a background colour and the items, in drawing order, on a <see cref="Width"/> x <see cref="Height"/> design area.
/// A future game adds its own item kinds here and draws them in the renderer of the game process (spec/90).
/// </summary>
public sealed class MinigameScene
{
    public const float Width = 360;
    public const float Height = 660;

    public uint Background { get; init; } = Palette.Background;

    public List<SceneItem> Items { get; } = [];

    public void Add(SceneItem item) => Items.Add(item);
}

/// <summary>Where the design area goes on a picture of the real panel size: the largest uniform scale that fits, centred.</summary>
public readonly record struct SceneViewport(float Scale, float OffsetX, float OffsetY)
{
    public static SceneViewport Fit(int width, int height)
    {
        var scale = Math.Max(0.05f, Math.Min(width / MinigameScene.Width, height / MinigameScene.Height));
        return new SceneViewport(scale, MathF.Floor((width - (MinigameScene.Width * scale)) / 2), MathF.Floor((height - (MinigameScene.Height * scale)) / 2));
    }

    /// <summary>A point of the picture (device pixels) in design units.</summary>
    public (int X, int Y) ToDesign(int x, int y) => ((int)MathF.Floor((x - OffsetX) / Scale), (int)MathF.Floor((y - OffsetY) / Scale));
}

/// <summary>Draws a scene into a BGRA picture (rows of <c>width</c> pixels, no padding). The game process gets the Skia one from the app.</summary>
public interface ISceneRenderer
{
    void Render(MinigameScene scene, int width, int height, byte[] target);
}
