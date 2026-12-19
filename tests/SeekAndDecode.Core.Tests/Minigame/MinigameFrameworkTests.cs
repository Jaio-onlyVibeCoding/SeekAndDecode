using SeekAndDecode.Core.Minigame;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Minigame;

/// <summary>What stays of the minigame for a future game (spec/90, decision M6-12): the placeholder, the picture fit, the messages, the settings.</summary>
public class MinigameFrameworkTests
{
    [Fact]
    public void The_feature_is_off_and_the_game_is_the_placeholder()
    {
        Assert.False(MinigameFeature.Enabled);
        var game = Assert.IsType<PlaceholderGame>(MinigameFeature.Create("{\"old\":1}", 3));
        Assert.False(game.Click(180, 300));
        Assert.False(game.Key("Space"));
        Assert.False(game.Tick());
        game.SaveNow();
        Assert.Null(game.TakeSave()); // it never touches the state a future game saved

        var texts = game.Render().Items.OfType<TextItem>().Select(t => t.Text).ToList();
        Assert.Equal([PlaceholderGame.Title, PlaceholderGame.Line], texts);
        Assert.All(game.Render().Items.OfType<TextItem>(), t => Assert.InRange(t.X + t.Width, 0, MinigameScene.Width));
    }

    [Fact]
    public void The_picture_keeps_its_shape_at_every_panel_size()
    {
        var narrow = SceneViewport.Fit(360, 2000);
        Assert.Equal((1f, 0f, 670f), (narrow.Scale, narrow.OffsetX, narrow.OffsetY)); // centred down
        var wide = SceneViewport.Fit(1000, 1320);
        Assert.Equal(2f, wide.Scale);
        Assert.Equal(140f, wide.OffsetX); // centred across
        Assert.Equal((10, 20), wide.ToDesign(160, 40));
        Assert.Equal((2048, 2400), MinigameProtocol.Clamp(5000, 9000));
        Assert.Equal((16, 16), MinigameProtocol.Clamp(0, -3));
    }

    [Fact]
    public void Messages_go_through_with_a_length_and_too_long_ones_are_refused()
    {
        var message = new MinigameMessage { Type = MinigameMessage.Save, X = 40, Y = 90, Width = 720, Height = 1320, Text = "{\"level\":2}" };
        var bytes = MinigameProtocol.Encode(message);
        var length = MinigameProtocol.BodyLength(bytes.AsSpan(0, 4));
        Assert.Equal(bytes.Length - 4, length);
        Assert.Equal(message, MinigameProtocol.Decode(bytes.AsSpan(4, length)));

        Assert.Equal(-1, MinigameProtocol.BodyLength(BitConverter.GetBytes(MinigameProtocol.MaxMessageBytes + 1)));
        Assert.Equal(-1, MinigameProtocol.BodyLength(BitConverter.GetBytes(-5)));
        Assert.Null(MinigameProtocol.Decode("{not json"u8));
    }

    [Fact]
    public void Settings_saved_with_the_removed_game_still_load()
    {
        var old = SettingsCodec.Decode("""
            {"version": 1, "ui": {"hideMinigame": true, "minigameWidth": 500},
             "minigame": {"best": [{"hero": "Codec", "sectors": 4}], "savedRun": "{\"sector\":3}"}}
            """);
        Assert.Equal(SettingsDecodeStatus.Ok, old.Status);
        Assert.Null(old.Settings!.Minigame.SavedState);
        Assert.Equal(500, old.Settings.Ui.MinigameWidth);

        var state = new AppSettings { Minigame = new MinigameSettings { SavedState = "{\"level\":2}" } };
        Assert.Equal("{\"level\":2}", SettingsCodec.Decode(SettingsCodec.Encode(state)).Settings!.Minigame.SavedState);
        var tooLong = new MinigameSettings { SavedState = new string('x', MinigameSettings.MaxSavedStateLength + 1) };
        Assert.Null(tooLong.Normalized().SavedState);
    }
}
