using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Minigame;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// The minigame panel (spec/90, decisions M6-8, M6-12) with a fake game process and a counting test game. The app hides the panel while no game
/// exists; these tests give it a host, as a future game will.
/// </summary>
public class MinigamePanelTests
{
    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static TestHost Shown()
    {
        var host = new TestHost(minigame: true);
        host.Minigame.CreateGame = saved => new CountingGame(saved);
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static CountingGame Game(TestHost host) => Assert.IsType<CountingGame>(host.Minigame.Game);

    private static void Open(TestHost host)
    {
        Find<ToggleButton>(host, "MinigameToggle").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A click on a point of the game design, through the real panel: design units to device pixels to layout units.</summary>
    private static void ClickGame(TestHost host, float designX, float designY)
    {
        var image = Find<Image>(host, "MinigameImage");
        var scale = Find<MinigamePanelView>(host, "MinigamePanel").Scale;
        var (x, y) = host.Minigame.ToPicture(designX, designY);
        var point = image.TranslatePoint(new Point((x + 0.5) / scale, (y + 0.5) / scale), host.Window)!.Value;
        host.Window.MouseDown(point, MouseButton.Left);
        host.Window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void DismissNote(TestHost host)
    {
        host.ViewModel.Minigame.DismissNoteCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_panel_is_closed_at_first_and_nothing_runs()
    {
        var host = Shown();
        Assert.False(Find<MinigamePanelView>(host, "MinigamePanel").IsVisible);
        Assert.False(Find<GridSplitter>(host, "MinigameSplitter").IsVisible);
        Assert.Equal(0, Find<Grid>(host, "ContentArea").ColumnDefinitions[2].Width.Value);
        Assert.Equal(0, host.Minigame.Starts);
        Assert.True(Find<ToggleButton>(host, "MinigameToggle").IsVisible);
    }

    [AvaloniaFact]
    public void The_sidebar_button_opens_the_panel_inside_the_window_and_starts_the_game()
    {
        var host = Shown();
        Open(host);

        Assert.True(Find<MinigamePanelView>(host, "MinigamePanel").IsVisible);
        Assert.Equal(400, Find<Grid>(host, "ContentArea").ColumnDefinitions[2].Width.Value);
        Assert.Equal(1, host.Minigame.Starts);
        Assert.Equal(MinigameMessage.Start, host.Minigame.Sent[0].Type);
        Assert.Equal(MinigameState.Running, host.ViewModel.Minigame.State);
        Assert.NotNull(host.ViewModel.Minigame.Frame);
        Assert.True(Find<ToggleButton>(host, "MinigameToggle").IsChecked);
    }

    [AvaloniaFact]
    public void The_first_opening_shows_the_separate_process_note_over_the_blurred_game_until_OK()
    {
        var host = Shown();
        Open(host);
        var note = Find<Border>(host, "MinigameNote");
        Assert.True(note.IsVisible);
        Assert.Contains("own process", Find<TextBlock>(host, "MinigameNoteText").Text, StringComparison.Ordinal);
        Assert.IsType<BlurEffect>(Find<Border>(host, "MinigameSurface").Effect);
        Assert.Equal(Find<Border>(host, "MinigameSurface").Bounds.Size, note.Bounds.Size); // the whole game

        ClickGame(host, 180, 330); // under the note: nothing reaches the game
        Assert.Equal(0, Game(host).Clicks);

        Find<Button>(host, "MinigameNoteOkButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(note.IsVisible);
        Assert.Null(Find<Border>(host, "MinigameSurface").Effect);

        Open(host); // closed and opened again: no note
        Open(host);
        Assert.False(note.IsVisible);
    }

    [AvaloniaFact]
    public void Closing_pauses_and_opening_again_resumes_the_same_game()
    {
        var host = Shown();
        Open(host);
        Open(host); // close
        Assert.False(Find<MinigamePanelView>(host, "MinigamePanel").IsVisible);
        Assert.Equal(MinigameMessage.Pause, host.Minigame.Sent[^1].Type);

        Open(host);
        Assert.Equal(MinigameMessage.Resume, host.Minigame.Sent[^1].Type);
        Assert.Equal(1, host.Minigame.Starts); // the process stayed alive: immediate
    }

    [AvaloniaFact]
    public void The_game_pauses_while_the_window_is_not_active()
    {
        var host = Shown();
        Open(host);
        host.ViewModel.Minigame.SetWindowActive(false);
        Assert.Equal(MinigameMessage.Pause, host.Minigame.Sent[^1].Type);
        host.ViewModel.Minigame.SetWindowActive(true);
        Assert.Equal(MinigameMessage.Resume, host.Minigame.Sent[^1].Type);
    }

    [AvaloniaFact]
    public void Clicks_on_the_picture_reach_the_game_in_design_units_and_its_saves_reach_the_settings()
    {
        var host = Shown();
        Open(host);
        DismissNote(host);
        ClickGame(host, 100, 200);
        ClickGame(host, 300, 600);

        var game = Game(host);
        Assert.Equal(2, game.Clicks);
        // Back in design units, within a unit (pixel rounding of the scaled picture)
        foreach (var ((x, y), at) in new[] { (100, 200), (300, 600) }.Zip(game.ClickedAt))
        {
            Assert.InRange(at.X, x - 1, x + 1);
            Assert.InRange(at.Y, y - 1, y + 1);
        }

        Assert.Equal("2", host.Settings.Current.Minigame.SavedState);
        Assert.All(host.Minigame.Sent.Where(m => m.Type == MinigameMessage.Click), m => Assert.InRange(m.X, 0, host.Minigame.Size.Width - 1));
    }

    [AvaloniaFact]
    public void The_game_draws_at_the_panel_size_and_the_picture_is_shown_one_to_one()
    {
        var host = Shown();
        Open(host);
        var surface = Find<Border>(host, "MinigameSurface");
        var image = Find<Image>(host, "MinigameImage");
        Assert.Contains(host.Minigame.Sent, m => m.Type == MinigameMessage.Start && m.Width > 0 && m.Height > 0);
        Assert.Equal((int)Math.Floor(surface.Bounds.Width), host.Minigame.Size.Width); // the panel size, once laid out
        Assert.Equal(host.Minigame.Size, (host.ViewModel.Minigame.Frame!.PixelSize.Width, host.ViewModel.Minigame.Frame.PixelSize.Height));
        Assert.Equal(host.Minigame.Size.Width, image.Bounds.Width, 1);

        // A wider panel: the game is told and draws again at the new size
        host.Window.Width += 200;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var resize = host.Minigame.Sent.LastOrDefault(m => m.Type == MinigameMessage.Resize);
        Assert.NotNull(resize);
        Assert.Equal((resize.Width, resize.Height), host.Minigame.Size);
        Assert.Equal(resize.Width, host.ViewModel.Minigame.Frame!.PixelSize.Width);
    }

    [AvaloniaFact]
    public void The_saved_state_goes_to_the_game_at_start()
    {
        var host = Shown();
        host.Settings.Update(s => s with { Minigame = s.Minigame with { SavedState = "5" } });
        Open(host);

        Assert.Equal("5", host.Minigame.Sent[0].Text);
        Assert.Equal(5, Game(host).Clicks);
    }

    [AvaloniaFact]
    public void A_game_that_stops_shows_Minigame_stopped_and_Restart_starts_it_again()
    {
        var host = Shown();
        Open(host);
        host.Minigame.Crash();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<Border>(host, "MinigameMessage").IsVisible);
        Assert.Contains("Minigame stopped", Find<TextBlock>(host, "MinigameMessageText").Text, StringComparison.Ordinal);
        var restart = Find<Button>(host, "MinigameRestartButton");
        Assert.True(restart.IsVisible);
        Assert.Equal(MinigameState.Stopped, host.ViewModel.Minigame.State);
        Assert.True(Find<ToggleButton>(host, "MinigameToggle").IsEnabled); // the rest of the app goes on

        restart.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, host.Minigame.Starts);
        Assert.False(Find<Border>(host, "MinigameMessage").IsVisible);
    }

    [AvaloniaFact]
    public void A_game_that_cannot_start_offers_Restart()
    {
        var host = Shown();
        host.Minigame.StartWorks = false;
        Open(host);
        Assert.Equal(MinigameState.Stopped, host.ViewModel.Minigame.State);
        Assert.Contains("could not start", host.ViewModel.Minigame.Message, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Ctrl_7_opens_and_closes_the_panel()
    {
        var host = Shown();
        host.Window.KeyPressQwerty(PhysicalKey.Digit7, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(host.ViewModel.Minigame.IsOpen);
        host.Window.KeyPressQwerty(PhysicalKey.Digit7, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.False(host.ViewModel.Minigame.IsOpen);
    }

    [AvaloniaFact]
    public void With_the_focus_the_game_takes_the_keys_and_Esc_gives_the_focus_back()
    {
        var host = Shown();
        host.Lister.File(@"D:\M\clip.mov");
        host.Import(@"D:\M");
        host.SettleAnalysis();
        Open(host);
        DismissNote(host);
        var surface = Find<Border>(host, "MinigameSurface");
        surface.Focus();
        Dispatcher.UIThread.RunJobs();

        host.Window.KeyPressQwerty(PhysicalKey.Digit2, RawInputModifiers.Control); // Pixelmap Builder, but the game has the keys
        Dispatcher.UIThread.RunJobs();
        Assert.Same(host.ViewModel.Files, host.ViewModel.CurrentPage);
        Assert.Equal(MinigameMessage.Key, host.Minigame.Sent[^1].Type);

        host.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(surface.IsFocused);
        Assert.True(Find<FileListBox>(host, "FileList").IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public void Without_a_game_the_button_the_menu_entry_and_Ctrl_7_are_gone()
    {
        // As the app is now (decision M6-12): MinigameFeature is off, so no host is given
        Assert.False(MinigameFeature.Enabled);
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.False(host.ViewModel.Minigame.IsAvailable);
        Assert.False(Find<ToggleButton>(host, "MinigameToggle").IsVisible);
        Assert.DoesNotContain(host.Window.KeyBindings, b => b.Gesture.Key == Key.D7);
        host.Window.KeyPressQwerty(PhysicalKey.Digit7, RawInputModifiers.Control);
        host.ViewModel.Minigame.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(host.ViewModel.Minigame.IsOpen);
        Assert.False(Find<MinigamePanelView>(host, "MinigamePanel").IsVisible);
        Assert.Equal(0, host.Minigame.Starts);
    }

    [AvaloniaFact]
    public void At_start_the_panel_is_always_closed_and_nothing_runs_until_the_button_but_its_width_comes_back()
    {
        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { MinigameWidth = 520 } }, minigame: true);
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();
        Assert.False(Find<MinigamePanelView>(host, "MinigamePanel").IsVisible);
        Assert.Equal(0, host.Minigame.Starts);

        Open(host);
        Assert.Equal(520, Find<Grid>(host, "ContentArea").ColumnDefinitions[2].Width.Value);
        Assert.Equal(1, host.Minigame.Starts);
    }
}
