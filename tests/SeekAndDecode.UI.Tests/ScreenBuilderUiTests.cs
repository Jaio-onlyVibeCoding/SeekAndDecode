using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>M5c: the Screen Builder page (spec/56, decision M5c-1): fields, preview and data, best fit, presets, saves of canvas, crops and masks.</summary>
public class ScreenBuilderUiTests
{
    private static (TestHost Host, ScreenBuilderViewModel Screen) Open(Func<AppSettings, AppSettings>? saved = null)
    {
        var host = new TestHost(savedSettings: saved);
        host.Window.Width = 1600;
        host.Window.Height = 1000;
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.MapBuilder);
        host.ViewModel.MapBuilder.SelectedTab = MapBuilderTab.Screen;
        Pump();
        return (host, host.ViewModel.MapBuilder.Screen);
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A control of the Screen Builder (the Display Builder has controls with the same names in the shared panels).</summary>
    private static T Named<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "ScreenBuilderRoot")
            .GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Run(Task task) => TestHost.RunUntil(() => task.IsCompleted);

    [AvaloniaFact]
    public void Opens_with_two_projectors_and_shows_the_canvas_and_its_data()
    {
        var (host, screen) = Open();

        Assert.True(host.Window.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "ScreenBuilderRoot").IsEffectivelyVisible);
        Assert.Equal("Screen Builder", Named<TextBlock>(host, "ToolTitleText").Text);
        Assert.NotNull(screen.Scene);
        Assert.Equal((3552, 1080), (screen.Scene!.Width, screen.Scene.Height));
        Assert.Equal("3552x1080 - 2x1 Projectors 1920x1080 - Overlap 288x0 px", Named<TextBlock>(host, "ScreenDataText").Text);
        Assert.Equal("= 288 x 0 px (15% x 0%)", Named<TextBlock>(host, "OverlapText").Text);
        Assert.Equal("Canvas 3552x1080", Named<TextBlock>(host, "CanvasText").Text);
        Assert.Equal("1920x1080", screen.SelectedPreset!.Label);
        Assert.True(Named<Button>(host, "SaveProjectorsButton").IsEffectivelyEnabled);
        Assert.False(Named<TextBlock>(host, "ScreenPreviewHintText").IsVisible);
    }

    [AvaloniaFact]
    public void Fields_have_a_visible_background_on_the_page()
    {
        var (host, _) = Open();

        var field = Named<NumericUpDown>(host, "ProjectorWidthBox");
        // The spinner border paints the field (the page itself is #1E1F22)
        var spinner = field.GetVisualDescendants().OfType<ButtonSpinner>().First();
        Assert.Equal(Color.Parse("#26282C"), Assert.IsAssignableFrom<ISolidColorBrush>(spinner.Background).Color);
        var name = Named<TextBox>(host, "ScreenNameBox");
        Assert.Equal(Color.Parse("#26282C"), Assert.IsAssignableFrom<ISolidColorBrush>(name.Background).Color);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_screen_width_field_is_grey_like_the_other_fields_also_while_typing_in_it(bool empty)
    {
        // User 2026-12-08: the Screen (metres) field looked as dark as the page, not grey like the other fields
        var (host, screen) = Open();
        screen.ScreenWidthM = empty ? null : 12m;
        Pump();

        Color At(string name)
        {
            var box = Named<Control>(host, name);
            var point = box.TranslatePoint(new Point(2, box.Bounds.Height / 2), host.Window)!.Value;
            using var frame = host.Window.CaptureRenderedFrame()!;
            using var png = new MemoryStream();
            frame.Save(png, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            png.Position = 0;
            using var pixels = SkiaSharp.SKBitmap.Decode(png);
            var c = pixels.GetPixel((int)point.X, (int)point.Y);
            return Color.FromRgb(c.Red, c.Green, c.Blue);
        }

        var grey = At("CellSizeBox");
        Assert.Equal(Color.Parse("#26282C"), grey);
        Assert.Equal(grey, At("ScreenWidthBox"));

        // Typing in it (keyboard focus) keeps it grey, like any field of the page
        Named<NumericUpDown>(host, "ScreenWidthBox").GetVisualDescendants().OfType<TextBox>().First().Focus();
        Pump();
        Assert.Equal(grey, At("ScreenWidthBox"));
        Named<TextBox>(host, "ScreenNameBox").Focus();
        Pump();
        Assert.Equal(grey, At("ScreenNameBox"));
    }

    [AvaloniaFact]
    public void A_change_rebuilds_the_preview_and_is_remembered()
    {
        var (host, screen) = Open();

        screen.Columns = 3;
        screen.Rows = 2;
        Pump();

        Assert.Equal((5184, 1998), (screen.Scene!.Width, screen.Scene.Height));
        Assert.Equal(6, screen.Scene.Areas.Count);
        var saved = host.Settings.Current.MapBuilder.ScreenCanvas;
        Assert.Equal((3, 2), (saved.Columns, saved.Rows));

        // A new start reads it back
        var (again, screen2) = Open(_ => host.Settings.Current);
        Assert.Equal((3m, 2m), (screen2.Columns, screen2.Rows));
        Assert.Equal(5184, screen2.Canvas.Width);
        _ = again;
    }

    [AvaloniaFact]
    public void Fit_to_target_shows_the_solved_overlap_and_the_residual()
    {
        var (host, screen) = Open();

        screen.Columns = 3;
        screen.ModeChoice = ScreenBuilderViewModel.ModeChoices[1];
        screen.TargetWidth = 5377;
        Pump();

        Assert.True(screen.IsFit);
        Assert.True(Named<NumericUpDown>(host, "TargetWidthBox").IsEffectivelyVisible);
        Assert.False(Named<NumericUpDown>(host, "OverlapHBox").IsEffectivelyVisible);
        Assert.Equal("= 192 x 0 px (10% x 0%)", screen.OverlapText);
        Assert.Equal("Canvas 5376x1080 - 1 px missing across", Named<TextBlock>(host, "CanvasText").Text);
        Assert.Contains(screen.Problems, p => !p.IsError && p.Message.Contains("1 px less than the target", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void An_impossible_overlap_is_an_error_the_preview_explains_and_saving_waits()
    {
        var (host, screen) = Open();

        screen.OverlapH = 1000;
        Pump();

        Assert.Null(screen.Scene);
        Assert.True(Named<TextBlock>(host, "ScreenPreviewHintText").IsVisible);
        Assert.Contains(screen.Problems, p => p.IsError && p.Message.Contains("0 to 960 px", StringComparison.Ordinal));
        Assert.False(screen.SaveProjectorsCommand.CanExecute(null));
        Assert.False(Named<Button>(host, "SaveProjectorsButton").IsEffectivelyEnabled);
        Assert.False(Named<Button>(host, "SaveMasksButton").IsEffectivelyEnabled);
        Assert.False(Named<Button>(host, "SaveScreenCanvasButton").IsEffectivelyEnabled);
        Assert.Equal("", screen.DataText);
    }

    [AvaloniaTheory]
    [InlineData(1600)]
    [InlineData(1280)]
    [InlineData(1100)]
    [InlineData(960)]
    public void The_blend_masks_list_keeps_its_place_and_width_between_gamma_and_linear(int windowWidth)
    {
        // User 2026-12-08 (R10-2): the gamma box showed and hid, the row changed length and the list moved; its room is now kept empty
        var (host, screen) = Open();
        host.Window.Width = windowWidth;
        Pump();
        var root = host.Window.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "ScreenBuilderRoot");
        var curve = Named<ComboBox>(host, "CurveBox");
        var gamma = Named<NumericUpDown>(host, "GammaBox");
        Rect Place(Control c) => new(c.TranslatePoint(default, root)!.Value, c.Bounds.Size);
        Rect RowPlace() => Place(curve.GetVisualParent<StackPanel>()!);

        Assert.True(screen.UsesGamma);
        var curveWithGamma = Place(curve);
        var rowWithGamma = RowPlace();
        var saveWithGamma = Place(Named<Button>(host, "SaveScreenCanvasButton"));
        Assert.True(gamma.IsEffectivelyVisible);

        screen.CurveChoice = ScreenBuilderViewModel.CurveChoices[1];
        Pump();
        Assert.False(gamma.IsEffectivelyVisible);
        Assert.Equal(curveWithGamma, Place(curve));
        Assert.Equal(rowWithGamma, RowPlace());
        Assert.Equal(saveWithGamma, Place(Named<Button>(host, "SaveScreenCanvasButton")));

        screen.CurveChoice = ScreenBuilderViewModel.CurveChoices[0];
        Pump();
        Assert.True(gamma.IsEffectivelyVisible);
        Assert.Equal(curveWithGamma, Place(curve));
        Assert.Equal(rowWithGamma, RowPlace());
    }

    [AvaloniaTheory]
    [InlineData(1920, 191, "9.95")]
    [InlineData(3840, 383, "9.97")]
    public void Overlap_unit_switch_keeps_every_pixel(int projectorWidth, int pixels, string percent)
    {
        var (_, screen) = Open();
        screen.ProjectorWidth = projectorWidth;
        screen.OverlapH = pixels;
        Pump();
        var width = screen.Canvas.Width;

        screen.OverlapUnitChoice = ScreenBuilderViewModel.OverlapUnitChoices[1];
        Pump();
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), screen.OverlapH);
        Assert.Equal((pixels, width), (screen.Canvas.Horizontal.Overlap, screen.Canvas.Width));

        screen.OverlapUnitChoice = ScreenBuilderViewModel.OverlapUnitChoices[0];
        Pump();
        Assert.Equal(pixels, screen.OverlapH);
        Assert.Equal(width, screen.Canvas.Width);
    }

    [AvaloniaFact]
    public void Overlap_unit_switch_converts_the_typed_values_also_on_one_row_in_fit_to_target_and_in_error()
    {
        // Reviewer: the switch used the overlap the canvas worked out, so these values were lost
        var (_, screen) = Open();
        Assert.Equal(1m, screen.Rows);
        screen.OverlapV = 162;
        screen.OverlapH = 1200; // over half the image: an error that must stay
        Pump();
        Assert.Contains(screen.Canvas.Problems, p => p.IsError);

        screen.OverlapUnitChoice = ScreenBuilderViewModel.OverlapUnitChoices[1];
        Pump();
        Assert.Equal(15m, screen.OverlapV);
        Assert.Equal(62.5m, screen.OverlapH);
        Assert.Contains(screen.Canvas.Problems, p => p.IsError);

        screen.OverlapH = 15;
        screen.ModeChoice = ScreenBuilderViewModel.ModeChoices[1];
        screen.TargetWidth = 3500;
        Pump();
        screen.OverlapUnitChoice = ScreenBuilderViewModel.OverlapUnitChoices[0];
        Pump();
        Assert.Equal((288m, 162m), (screen.OverlapH, screen.OverlapV));
    }

    [AvaloniaFact]
    public void Overlap_unit_switch_keeps_the_overlap()
    {
        var (_, screen) = Open();

        screen.OverlapUnitChoice = ScreenBuilderViewModel.OverlapUnitChoices[1];
        Pump();
        Assert.Equal(15m, screen.OverlapH);
        Assert.Equal(288, screen.Canvas.Horizontal.Overlap);

        screen.OverlapH = 12.5m;
        Pump();
        Assert.Equal(240, screen.Canvas.Horizontal.Overlap);

        screen.OverlapUnitChoice = ScreenBuilderViewModel.OverlapUnitChoices[0];
        Pump();
        Assert.Equal(240m, screen.OverlapH);
        Assert.Equal(240, screen.Canvas.Horizontal.Overlap);
    }

    [AvaloniaFact]
    public void Presets_fill_the_size_and_user_presets_are_saved_and_removed()
    {
        var (host, screen) = Open();

        screen.SelectedPreset = screen.Presets.First(p => p.Width == 3840);
        Pump();
        Assert.Equal((3840m, 2160m), (screen.ProjectorWidth, screen.ProjectorHeight));
        Assert.False(screen.RemovePresetCommand.CanExecute(null));

        screen.ProjectorWidth = 2560;
        screen.ProjectorHeight = 1600;
        Pump();
        Assert.Null(screen.SelectedPreset);
        Assert.Equal("Custom", Named<ComboBox>(host, "PresetBox").PlaceholderText);

        screen.SavePresetCommand.Execute(null);
        Pump();
        Assert.Equal("2560x1600 (saved)", screen.SelectedPreset!.Label);
        Assert.Equal([new ProjectorPreset(2560, 1600)], host.Settings.Current.MapBuilder.ProjectorPresets);
        Assert.True(screen.RemovePresetCommand.CanExecute(null));

        // Saved again: already there
        screen.SavePresetCommand.Execute(null);
        Assert.Contains("already in the list", screen.Notice.Text, StringComparison.Ordinal);
        Assert.Single(host.Settings.Current.MapBuilder.ProjectorPresets);

        screen.RemovePresetCommand.Execute(null);
        Pump();
        Assert.Empty(host.Settings.Current.MapBuilder.ProjectorPresets);
        Assert.DoesNotContain(screen.Presets, p => p.IsUser);
        Assert.Equal((2560m, 1600m), (screen.ProjectorWidth, screen.ProjectorHeight));
    }

    [AvaloniaFact]
    public void Save_projectors_and_masks_write_one_png_per_projector_at_its_size()
    {
        var (host, screen) = Open();
        screen.ScreenName = "Hall";
        screen.Rows = 2;
        Pump();
        host.PixelmapDialogs.Folder = @"D:\maps";

        Run(screen.SaveProjectorsCommand.ExecuteAsync(null));
        Run(screen.SaveMasksCommand.ExecuteAsync(null));

        Assert.Equal(
            [@"D:\maps\Hall_P01.png", @"D:\maps\Hall_P02.png", @"D:\maps\Hall_P03.png", @"D:\maps\Hall_P04.png",
             @"D:\maps\Hall_P01_mask.png", @"D:\maps\Hall_P02_mask.png", @"D:\maps\Hall_P03_mask.png", @"D:\maps\Hall_P04_mask.png"],
            host.PatternExporter.Exports.Select(e => e.Path));
        Assert.All(host.PatternExporter.Exports, e => Assert.Equal((1920, 1080), (e.Width, e.Height)));
        Assert.Equal(new PatternView(1, 1632, 918, 1920, 1080), host.PatternExporter.Pngs[3].View);
        Assert.Null(host.PatternExporter.Pngs[4].Scene); // a mask is not a scene
        Assert.Equal(@"D:\maps", host.Settings.Current.MapBuilder.ExportFolder);
        Assert.Contains("Saved 4 files.", screen.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Save_canvas_proposes_the_name_and_size()
    {
        var (host, screen) = Open();
        host.PixelmapDialogs.SavePath = @"D:\maps\wall";

        Run(screen.SaveCanvasAsCommand.ExecuteAsync(null));

        Assert.Equal("Screen 1_3552x1080.png", host.PixelmapDialogs.Saves[^1].Suggested);
        var export = Assert.Single(host.PatternExporter.Exports);
        Assert.Equal((@"D:\maps\wall.png", 3552, 1080), (export.Path, export.Width, export.Height));
    }

    [AvaloniaFact]
    public void An_existing_projector_file_asks_and_skip_keeps_it()
    {
        var (host, screen) = Open();
        host.PatternExporter.Existing.Add(@"D:\maps\Screen 1_P02.png");
        host.PixelmapDialogs.Folder = @"D:\maps";

        var running = screen.SaveProjectorsCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => screen.IsAskingConflict);
        Pump();
        Assert.Contains("Screen 1_P02.png", screen.ConflictQuestion, StringComparison.Ordinal);
        Assert.True(Named<Border>(host, "ConflictPanel").IsEffectivelyVisible);
        screen.ConflictSkipCommand.Execute(null);
        Run(running);

        Assert.Equal([@"D:\maps\Screen 1_P01.png"], host.PatternExporter.Exports.Select(e => e.Path));
        Assert.Contains("1 skipped", screen.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_tall_canvas_is_built_in_the_background_with_a_busy_line()
    {
        var (host, screen) = Open();
        screen.Rows = 3; // 1080 * 3 - 2 * 162 = 2916 px high: off the UI thread
        Assert.True(screen.IsBuildingScene);
        Pump();
        TestHost.RunUntil(() => !screen.IsBuildingScene);
        Pump();
        Assert.Equal(2916, screen.Scene!.Height);
        Assert.False(Named<StackPanel>(host, "ScreenSceneBusy").IsVisible);
    }
}
