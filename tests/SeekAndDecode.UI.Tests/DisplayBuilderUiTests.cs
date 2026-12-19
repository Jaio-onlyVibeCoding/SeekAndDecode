using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>M5b: the Display Builder page (spec/55, decision M5b-4): the pixl Grid layout, displays table, logos, colour dialog, save dialogs.</summary>
public class DisplayBuilderUiTests
{
    private static (TestHost Host, DisplayBuilderViewModel Display) Open(Func<AppSettings, AppSettings>? saved = null)
    {
        var host = new TestHost(savedSettings: saved);
        host.Window.Width = 1600;
        host.Window.Height = 1000;
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.MapBuilder);
        host.ViewModel.MapBuilder.SelectedTab = MapBuilderTab.Display;
        Pump();
        return (host, host.ViewModel.MapBuilder.Display);
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static T Named<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Run(Task task) => TestHost.RunUntil(() => task.IsCompleted);

    /// <summary>The PNG chunk CRC (CRC-32, polynomial 0xEDB88320) of the chunk type and data.</summary>
    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }

    private static Func<AppSettings, AppSettings> Displays(params LedDisplayLayout[] displays) =>
        s => s with { MapBuilder = s.MapBuilder with { DisplayCanvas = new LedCanvasLayout { Displays = [.. displays] } } };

    [AvaloniaFact]
    public void Page_shows_one_display_with_preview_table_and_data()
    {
        var (host, display) = Open();

        Assert.NotNull(display.Scene);
        Assert.Equal("1024x512 - 8x4 Tiles", display.DataText);
        Assert.Equal("1024x512 - 8x4 Tiles", Named<TextBlock>(host, "DataTextBar").Text);
        Assert.Empty(display.Problems);
        Assert.True(Named<PatternCanvas>(host, "PreviewCanvas").Bounds.Width > 300);
        Assert.StartsWith("Fit", Named<TextBlock>(host, "ZoomText").Text, StringComparison.Ordinal);
        Assert.Single(Named<ListBox>(host, "DisplaysList").Items);
        Assert.Equal("25% Colour", display.SelectedDisplay!.BackgroundChoice.Label);

        // The text is real (Arial), and the name is drawn last, on top of everything.
        var runs = display.Scene!.Shapes.OfType<GlyphRunShape>().ToList();
        Assert.Equal(32 + 1 + 1, runs.Count(r => r.Opacity == 1));
        Assert.IsType<GlyphRunShape>(display.Scene.Shapes[^1]);
        Assert.InRange(display.Scene.Shapes.OfType<GlyphRunShape>().Max(r => r.Ascent + r.Descent), LedCanvas.NameSize(512), LedCanvas.NameSize(512) * 1.4);

        // No side panel, no commands under Display in the sidebar (decision M5b-4).
        var mapBuilder = host.ViewModel.TopItems.Single(i => i.Title == "Pixelmap Builder");
        Assert.Equal(["Display", "Screen"], mapBuilder.SubItems.Select(s => s.Title));
    }

    [AvaloniaFact]
    public void Changes_rebuild_the_display_and_are_remembered_in_settings()
    {
        var (host, display) = Open();
        var row = display.SelectedDisplay!;

        row.TileWidth = 84;
        row.TileHeight = 168;
        row.Columns = 15;
        row.Rows = 4;
        row.Name = "Screen One";
        row.TileWidthMm = 500;
        row.TileHeightMm = 1000;
        Pump();

        Assert.Equal("1260x672 - 15x4 Tiles - 7.5x4 m - 5.95 PP", display.DataText);
        var saved = Assert.Single(host.Settings.Current.MapBuilder.DisplayCanvas.Displays);
        Assert.Equal((84, 168, 15, 4, "Screen One"), (saved.TileWidth, saved.TileHeight, saved.Columns, saved.Rows, saved.Name));

        // A new session starts from the remembered displays.
        var (_, again) = Open(_ => host.Settings.Current);
        Assert.Equal(15m, again.SelectedDisplay!.Columns);
        Assert.Equal("1260x672 - 15x4 Tiles - 7.5x4 m - 5.95 PP", again.DataText);
    }


    private static void ClickAt(TestHost host, Control control, Point? at = null)
    {
        var point = control.TranslatePoint(at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(point, MouseButton.Left);
        host.Window.MouseUp(point, MouseButton.Left);
        Pump();
    }

    private static ListBoxItem Row(TestHost host, int index) =>
        Named<ListBox>(host, "DisplaysList").GetVisualDescendants().OfType<ListBoxItem>().ElementAt(index);

    [AvaloniaFact]
    public void A_click_on_the_empty_table_clears_the_selection_and_the_preview()
    {
        var (host, display) = Open();
        var list = Named<ListBox>(host, "DisplaysList");

        ClickAt(host, list, new Point(200, list.Bounds.Height - 10));

        Assert.Null(display.SelectedDisplay);
        Assert.Null(display.Scene);
        Assert.Equal("", display.DataText);
        Assert.Equal("Select a display in the table to see it.", Named<TextBlock>(host, "PreviewHintText").Text);
        Assert.True(Named<TextBlock>(host, "PreviewHintText").IsVisible);
        Assert.False(Named<Button>(host, "SaveDisplayButton").IsEffectivelyEnabled);
        Assert.False(Named<Button>(host, "DuplicateDisplayButton").IsEffectivelyEnabled);
        Assert.False(Named<Button>(host, "DeleteDisplayButton").IsEffectivelyEnabled);
        Assert.True(Named<Button>(host, "SaveAllButton").IsEffectivelyEnabled);

        // A click on the row selects it again.
        ClickAt(host, Row(host, 0), new Point(20, 11));
        Assert.Same(display.Displays[0], display.SelectedDisplay);
        Assert.NotNull(display.Scene);
        Assert.True(Named<Button>(host, "SaveDisplayButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void The_first_click_selects_a_row_the_second_edits_and_check_boxes_change_at_once()
    {
        var (host, display) = Open();
        display.AddDisplayCommand.Execute(null);
        Pump();
        Assert.Same(display.Displays[1], display.SelectedDisplay);
        var nameBox = Row(host, 0).GetVisualDescendants().OfType<TextBox>().First(t => t.FindAncestorOfType<NumericUpDown>() is null);
        Assert.False(nameBox.IsHitTestVisible);

        ClickAt(host, nameBox);
        Assert.Same(display.Displays[0], display.SelectedDisplay);
        Assert.False(nameBox.IsFocused);
        Assert.True(nameBox.IsHitTestVisible);

        ClickAt(host, nameBox);
        Assert.True(nameBox.IsKeyboardFocusWithin);

        // A check box of the other row changes at the first click, without asking for a selection first.
        var gridBox = Row(host, 1).GetVisualDescendants().OfType<CheckBox>().First();
        Assert.True(display.Displays[1].Borders);
        ClickAt(host, gridBox);
        Assert.False(display.Displays[1].Borders);
        Assert.Equal(13, gridBox.GetVisualDescendants().OfType<Border>().First(b => b.Name == "Box").Bounds.Width);
    }

    [AvaloniaFact]
    public void Logo_columns_hold_the_check_box_and_the_size_next_to_it()
    {
        var (host, display) = Open();

        var heads = Named<Grid>(host, "DisplaysHeader").Children.OfType<TextBlock>().Select(t => t.Text).ToList();

        // Decision M5b-6: no separate % columns; each logo column holds its check box and its size.
        Assert.DoesNotContain("Logo Corner %", heads);
        Assert.DoesNotContain("Logo Centre %", heads);
        Assert.Contains("Logo Corner", heads);
        Assert.Contains("Logo Centre", heads);

        var row = Row(host, 0).GetVisualDescendants().ToList();
        foreach (var (box, scale, value) in new[] { ("CornerLogoBox", "CornerScaleBox", display.Displays[0].CornerScale), ("CenterLogoBox", "CenterScaleBox", display.Displays[0].CenterScale) })
        {
            var check = row.OfType<CheckBox>().Single(c => c.Name == box);
            var size = row.OfType<NumericUpDown>().Single(n => n.Name == scale);
            Assert.Same(check.Parent, size.Parent);
            var checkRight = check.TranslatePoint(new Point(check.Bounds.Width, 0), host.Window)!.Value.X;
            var sizeLeft = size.TranslatePoint(new Point(0, 0), host.Window)!.Value.X;
            Assert.InRange(sizeLeft - checkRight, 0, 4);
            Assert.Equal(value, size.Value);
        }

        // Narrow columns (decision M5b-7), yet the largest size, 1000 %, is read whole and the % stays inside the cell.
        display.Displays[0].CornerScale = 1000;
        Pump();
        var cell = (Grid)row.OfType<NumericUpDown>().Single(n => n.Name == "CornerScaleBox").Parent!;
        var presenter = cell.GetVisualDescendants().OfType<TextPresenter>().First();
        Assert.Equal("1000", presenter.Text);
        Assert.InRange(presenter.TextLayout!.Width, 1, presenter.FindAncestorOfType<ScrollViewer>()!.Bounds.Width);
        var percent = cell.Children.OfType<TextBlock>().Single();
        Assert.InRange(percent.Bounds.Right, 1, cell.Bounds.Width);
        Assert.InRange(cell.Bounds.Width, 60, 74); // 72 plus layout rounding
    }

    [AvaloniaFact]
    public void Edited_fields_stay_inside_their_column()
    {
        var (host, display) = Open();
        display.AddDisplayCommand.Execute(null);
        display.SelectedDisplay = display.Displays[0];
        Pump();
        var row = display.SelectedDisplay!;
        static List<NumericUpDown> Fields(ListBoxItem item) => item.GetVisualDescendants().OfType<NumericUpDown>().Take(4).ToList();
        static TextPresenter Presenter(NumericUpDown field) => field.GetVisualDescendants().OfType<TextPresenter>().First();
        var fields = Fields(Row(host, 0));

        // The user's screenshot displayWindow2: after an edit the first four columns were out of line (the Fluent text box is 64 px at least,
        // wider than these columns). Edit the four fields of the first row and keep the focus in one of them.
        foreach (var field in fields)
        {
            var text = field.GetVisualDescendants().OfType<TextBox>().First();
            text.Focus();
            text.SelectAll();
            host.Window.KeyTextInput("12");
            Pump();
        }

        Pump();
        var other = Fields(Row(host, 1));
        for (var i = 0; i < fields.Count; i++)
        {
            var cell = ((Grid)fields[i].Parent!).ColumnDefinitions[i + 1].ActualWidth;
            Assert.InRange(fields[i].Bounds.Width, 1, cell);
            Assert.InRange(fields[i].GetVisualDescendants().OfType<TextBox>().First().Bounds.Width, 1, cell + 2); // the theme's -1 margins
            var edited = Presenter(fields[i]).TranslatePoint(new Point(0, 0), host.Window)!.Value.X;
            var untouched = Presenter(other[i]).TranslatePoint(new Point(0, 0), host.Window)!.Value.X;
            Assert.InRange(edited - untouched, -0.5, 0.5);
        }

        Assert.Equal(12, row.Columns);
        Assert.Equal(12, row.Rows);
    }

    [AvaloniaFact]
    public void Tab_moves_to_the_next_field_and_into_the_next_row()
    {
        var (host, display) = Open();
        display.AddDisplayCommand.Execute(null);
        display.SelectedDisplay = display.Displays[0];
        Pump();
        var first = Row(host, 0).GetVisualDescendants().OfType<NumericUpDown>().First().GetVisualDescendants().OfType<TextBox>().First();
        first.Focus(NavigationMethod.Tab);
        Pump();

        var visited = new List<Control>();
        for (var i = 0; i < 40 && display.SelectedDisplay == display.Displays[0]; i++)
        {
            host.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Pump();
            visited.Add((Control)host.Window.FocusManager!.GetFocusedElement()!);
        }

        // Field by field: tileY next, then the following columns, never the row itself, and each field once.
        Assert.Same(Row(host, 0).GetVisualDescendants().OfType<NumericUpDown>().ElementAt(1),
            visited[0].FindAncestorOfType<NumericUpDown>(includeSelf: true));
        Assert.DoesNotContain(visited, c => c is ListBoxItem);
        Assert.Equal(visited.Count, visited.Select(c => c.FindAncestorOfType<NumericUpDown>() ?? c).Distinct().Count());
        Assert.Contains(visited, c => c.Name == "CornerLogoBox");

        // The last Tab went into the next row and selected it.
        Assert.Same(display.Displays[1], display.SelectedDisplay);
        Assert.NotNull(visited[^1].FindAncestorOfType<ListBoxItem>());
        Assert.Same(Row(host, 1), visited[^1].FindAncestorOfType<ListBoxItem>());
    }

    [AvaloniaFact]
    public void Values_out_of_the_limits_are_shown_and_stop_saving()
    {
        var (host, display) = Open();
        var row = display.SelectedDisplay!;

        row.Columns = 200;
        Pump();

        Assert.Null(display.Scene);
        Assert.True(row.HasProblem);
        Assert.Equal("", display.DataText);
        Assert.Contains(display.Problems, p => p.IsError && p.Message.Contains("16384", StringComparison.Ordinal));

        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));
        Assert.True(display.Notice.IsError);
        Assert.Empty(host.PixelmapDialogs.Saves);

        row.Columns = 8;
        Pump();
        Assert.NotNull(display.Scene);
        Assert.False(row.HasProblem);

        // An error of a display that is not selected names it once.
        display.AddDisplayCommand.Execute(null);
        Assert.NotSame(row, display.SelectedDisplay);
        row.Name = "Wall B";
        row.Columns = 200;
        Pump();
        var message = Assert.Single(display.Problems, p => p.IsError && p.Message.Contains("Wall B", StringComparison.Ordinal)).Message;
        Assert.StartsWith("Wall B: ", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Wall B: Wall B", message, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_large_display_being_built_shows_no_correct_the_values_hint()
    {
        var (host, display) = Open(Displays(new LedDisplayLayout { TileWidth = 16, TileHeight = 16, Columns = 100, Rows = 100 }));
        TestHost.RunUntil(() => !display.IsBuildingScene);
        display.SelectedDisplay!.Columns = 101;

        Assert.True(display.IsBuildingScene);
        Assert.False(display.ShowPreviewHint);
        TestHost.RunUntil(() => !display.IsBuildingScene);
        Pump();
        Assert.True(display.HasScene);
        Assert.False(Named<TextBlock>(host, "PreviewHintText").IsVisible);
    }

    [AvaloniaFact]
    public void Displays_can_be_added_copied_and_deleted_after_a_question()
    {
        var (host, display) = Open();
        display.SelectedDisplay!.TileWidth = 64;

        display.AddDisplayCommand.Execute(null);
        Pump();
        Assert.Equal(2, display.Displays.Count);
        Assert.Equal("Display 2", display.SelectedDisplay!.Name);
        Assert.Equal(64m, display.SelectedDisplay.TileWidth);
        Assert.Equal(2, Named<ListBox>(host, "DisplaysList").ItemCount);
        Assert.Equal(2, host.Settings.Current.MapBuilder.DisplayCanvas.Displays.Count);

        display.SelectedDisplay.Columns = 2;
        display.DuplicateDisplayCommand.Execute(null);
        Assert.Equal(3, display.Displays.Count);
        Assert.Equal((2m, "Display 3"), (display.SelectedDisplay.Columns, display.SelectedDisplay.Name));
        Assert.Equal([1, 2, 3], display.Displays.Select(d => d.Number));

        // The hidden canvas puts them side by side: 512 + 128 + 128.
        Assert.Equal((768, 512), (display.Canvas.Width, display.Canvas.Height));

        var third = display.SelectedDisplay;
        display.DeleteDisplayCommand.Execute(null);
        Pump();
        Assert.True(display.IsConfirming);
        Assert.True(Named<Border>(host, "ConfirmPanel").IsVisible);
        display.ConfirmNoCommand.Execute(null);
        Assert.Equal(3, display.Displays.Count);

        display.DeleteDisplayCommand.Execute(null);
        display.ConfirmYesCommand.Execute(null);
        Assert.Equal(2, display.Displays.Count);
        Assert.DoesNotContain(third, display.Displays);
        Assert.False(display.IsConfirming);
    }

    [AvaloniaFact]
    public void The_last_display_cannot_be_deleted()
    {
        var (_, display) = Open();

        display.DeleteDisplayCommand.Execute(null);

        Assert.False(display.IsConfirming);
        Assert.Single(display.Displays);
        Assert.Contains("At least one", display.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Dragging_the_preview_pans_without_changing_the_selection()
    {
        var (host, display) = Open();
        display.ZoomOneToOneCommand.Execute(null);
        Pump();
        var canvas = Named<PatternCanvas>(host, "PreviewCanvas");
        var from = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), host.Window)!.Value;

        host.Window.MouseDown(from, MouseButton.Left);
        host.Window.MouseMove(from + new Point(60, 0));
        host.Window.MouseUp(from + new Point(60, 0), MouseButton.Left);
        Pump();

        Assert.False(display.Zoom.IsFit);
        Assert.NotEqual(0.5, display.Zoom.CenterX);
        display.ZoomFitCommand.Execute(null);
        Assert.True(display.Zoom.IsFit);
    }

    [AvaloniaFact]
    public void Ticking_a_logo_asks_for_an_image_and_cancel_leaves_it_off()
    {
        var (host, display) = Open();
        var row = display.SelectedDisplay!;

        row.CornerLogoOn = true;
        Pump();

        Assert.Contains(host.PixelmapDialogs.Calls, c => c.StartsWith("open Choose the corner logo", StringComparison.Ordinal));
        Assert.False(row.CornerLogoOn);
        Assert.Null(row.CornerLogoPath);
        Assert.Empty(display.Scene!.Shapes.OfType<ImageShape>());
    }

    [AvaloniaFact]
    public void A_chosen_logo_is_drawn_scaled_and_its_path_is_in_the_tooltip()
    {
        var (host, display) = Open();
        var row = display.SelectedDisplay!;
        host.Logos.Images[@"D:\logos\pixl.png"] = FakeLogoLoader.Solid(80, 40, new PatternColor(255, 0, 0));
        host.PixelmapDialogs.OpenPath = @"D:\logos\pixl.png";

        row.CornerLogoOn = true;
        row.CenterLogoOn = true;
        Pump();

        Assert.True(row.CornerLogoOn && row.CenterLogoOn);
        Assert.Contains(@"D:\logos\pixl.png", row.CornerLogoTip, StringComparison.Ordinal);
        Assert.Contains(@"D:\logos\pixl.png", row.CenterLogoTip, StringComparison.Ordinal);
        Assert.Equal(@"D:\logos", host.Settings.Current.MapBuilder.LogoFolder);

        // Two corner logos (top-left, bottom-right) and the centre one, at 100% = the image's own pixels.
        var images = display.Scene!.Shapes.OfType<ImageShape>().ToList();
        Assert.Equal(3, images.Count);
        Assert.All(images, i => Assert.Equal(1, i.Scale));
        Assert.Contains(images, i => (i.X, i.Y) == (64, 64));
        Assert.Contains(images, i => (i.X, i.Y) == (1024 - 64 - 80, 512 - 64 - 40));

        // The scale fields (where the offsets were) scale the logo and keep its aspect.
        row.CornerScale = 50;
        Pump();
        Assert.Contains(display.Scene!.Shapes.OfType<ImageShape>(), i => i.Scale == 0.5 && (i.X, i.Y) == (1024 - 64 - 40, 512 - 64 - 20));
        Assert.Equal(50, host.Settings.Current.MapBuilder.DisplayCanvas.Displays[0].CornerLogo.Scale);

        // Unticking removes it.
        row.CenterLogoOn = false;
        Pump();
        Assert.Equal(2, display.Scene!.Shapes.OfType<ImageShape>().Count());
    }

    [AvaloniaFact]
    public void A_file_that_is_not_an_image_leaves_the_logo_off_with_an_error()
    {
        var (host, display) = Open();
        host.PixelmapDialogs.OpenPath = @"D:\logos\broken.png";

        display.SelectedDisplay!.CenterLogoOn = true;
        Pump();

        Assert.False(display.SelectedDisplay.CenterLogoOn);
        Assert.True(display.Notice.IsError);
        Assert.Contains("broken.png", display.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_logo_whose_file_is_missing_at_start_is_turned_off()
    {
        var (host, display) = Open(Displays(new LedDisplayLayout
        {
            CornerLogo = new DisplayLogo { On = true, Path = @"D:\gone\logo.png" },
        }));
        TestHost.RunUntil(() => !display.SelectedDisplay!.CornerLogoOn);

        Assert.False(display.SelectedDisplay!.CornerLogoOn);
        Assert.False(host.Settings.Current.MapBuilder.DisplayCanvas.Displays[0].CornerLogo.On);
        Assert.Contains("not found", display.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_logo_found_at_start_is_drawn()
    {
        var (host, display) = Open(Displays(new LedDisplayLayout
        {
            CenterLogo = new DisplayLogo { On = true, Path = FakeLogoLoader.PresentFolder + "logo.png", Scale = 200 },
        }));

        Assert.True(display.SelectedDisplay!.CenterLogoOn);
        Assert.Contains(display.Scene!.Shapes.OfType<ImageShape>(), i => i.Scale == 2);
        Assert.Empty(host.PixelmapDialogs.Calls);
    }

    [AvaloniaFact]
    public void Colours_are_chosen_in_the_windows_colour_dialog_and_its_custom_colours_are_kept()
    {
        var (host, display) = Open();
        host.PixelmapDialogs.Color = "#FF8000";
        host.PixelmapDialogs.CustomColors = [.. Enumerable.Repeat("#123456", 16)];

        Run(display.PickTextColorCommand.ExecuteAsync(null));

        Assert.Equal("#FF8000", display.TextColor);
        Assert.Equal("#FF8000", host.Settings.Current.MapBuilder.DisplayCanvas.TextColor);
        Assert.Equal(16, host.Settings.Current.MapBuilder.CustomColors.Count);
        Assert.Equal("#123456", host.Settings.Current.MapBuilder.CustomColors[0]);
        Assert.Contains("color #DCB422", host.PixelmapDialogs.Calls);

        // Cancel keeps the colour.
        host.PixelmapDialogs.Color = null;
        Run(display.PickTextColorCommand.ExecuteAsync(null));
        Assert.Equal("#FF8000", display.TextColor);

        // The solid background of a display and the one border colour use the same dialog.
        var row = display.SelectedDisplay!;
        row.BackgroundChoice = DisplayRowViewModel.BackgroundChoices.First(c => c.Value.Background == DisplayBackground.Solid);
        Pump();
        Assert.True(row.UsesSolid);
        host.PixelmapDialogs.Color = "#00FF00";
        row.PickSolidColorCommand.Execute(null);
        Pump();
        Assert.Equal("#00FF00", row.SolidColor);
        Assert.Equal("#00FF00", host.Settings.Current.MapBuilder.DisplayCanvas.Displays[0].SolidColor);

        display.BorderStyleChoice = DisplayBuilderViewModel.BorderStyleChoices.First(c => c.Value == BorderStyle.Color);
        Pump();
        Assert.True(Named<Button>(host, "BorderColorButton").IsVisible);
        host.PixelmapDialogs.Color = "#0000FF";
        Run(display.PickBorderColorCommand.ExecuteAsync(null));
        Assert.Equal("#0000FF", host.Settings.Current.MapBuilder.DisplayCanvas.BorderColor);
    }

    [AvaloniaFact]
    public void Start_corner_and_direction_show_only_for_sequential_and_serpentine()
    {
        var (host, display) = Open();
        Assert.False(Named<ComboBox>(host, "StartCornerBox").IsVisible);

        display.NumberingChoice = DisplayBuilderViewModel.NumberingChoices.First(c => c.Value == TileNumbering.Serpentine);
        display.StartCornerChoice = DisplayBuilderViewModel.StartCornerChoices.First(c => c.Value == StartCorner.BottomRight);
        Pump();

        Assert.True(Named<ComboBox>(host, "StartCornerBox").IsVisible);
        Assert.True(Named<ComboBox>(host, "DirectionBox").IsVisible);
        Assert.Equal(StartCorner.BottomRight, host.Settings.Current.MapBuilder.DisplayCanvas.StartCorner);
        Assert.Equal("1", display.Canvas.Selected.Tiles.Single(t => t.Ref == new TileRef(7, 3)).Number);
    }

    [AvaloniaFact]
    public void Save_display_as_uses_the_windows_save_dialog_and_remembers_the_folder()
    {
        var (host, display) = Open(s => s with { MapBuilder = s.MapBuilder with { ExportFolder = @"D:\maps" } });

        host.PixelmapDialogs.SavePath = null;
        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));
        Assert.Empty(host.PatternExporter.Exports);
        Assert.Equal(("Save display as", "Display 1_1024x512.png", @"D:\maps"), host.PixelmapDialogs.Saves[^1]);

        // Windows has asked about replacing an existing file, so the file is written with overwrite.
        host.PixelmapDialogs.SavePath = @"E:\out\wall";
        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));
        var export = Assert.Single(host.PatternExporter.Exports);
        Assert.Equal((@"E:\out\wall.png", false, 1024, 512), export);
        Assert.Equal(@"E:\out", host.Settings.Current.MapBuilder.ExportFolder);
        Assert.Contains("Saved wall.png", display.Notice.Text, StringComparison.Ordinal);
        Assert.True(Named<Button>(host, "ShowInFolderButton").IsVisible);
    }

    [AvaloniaFact]
    public void A_logo_is_read_up_to_64_million_pixels_and_refused_above_before_decoding()
    {
        Assert.True(App.Services.SkiaLogoLoader.FitsLimits(8192, 8192));
        Assert.True(App.Services.SkiaLogoLoader.FitsLimits(16384, 4096));
        Assert.False(App.Services.SkiaLogoLoader.FitsLimits(16384, 4097));
        Assert.False(App.Services.SkiaLogoLoader.FitsLimits(16385, 1));
        Assert.False(App.Services.SkiaLogoLoader.FitsLimits(0, 10));

        var folder = Path.Combine(Path.GetTempPath(), "sad-logo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var small = Path.Combine(folder, "small.png");
            using (var bitmap = new SkiaSharp.SKBitmap(40, 20))
            using (var file = File.Create(small))
            {
                bitmap.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 0);
            }

            var image = App.Services.SkiaLogoLoader.Load(small);
            Assert.Equal((40, 20), (image!.Width, image.Height));

            // The same PNG with a header that says 9000 x 9000 (valid CRC): Skia reads the header, and the loader refuses it there.
            var bytes = File.ReadAllBytes(small);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), 9000);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), 9000);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(29), Crc32(bytes.AsSpan(12, 17)));
            var big = Path.Combine(folder, "big.png");
            File.WriteAllBytes(big, bytes);
            using (var codec = SkiaSharp.SKCodec.Create(big))
            {
                Assert.Equal((9000, 9000), (codec.Info.Width, codec.Info.Height));
            }

            Assert.Null(App.Services.SkiaLogoLoader.Load(big));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [AvaloniaFact]
    public void A_tile_mm_too_large_for_the_table_in_settings_does_not_stop_the_start()
    {
        var (_, display) = Open(Displays(new LedDisplayLayout { TileWidthMm = 1e30, TileHeightMm = 500 }));

        var row = Assert.Single(display.Displays);
        Assert.Null(row.TileWidthMm);
        Assert.Equal(500m, row.TileHeightMm);
        Assert.Null(DisplayRowViewModel.ToDecimal(double.NaN));
        Assert.Null(DisplayRowViewModel.ToDecimal(1e30));
    }

    [AvaloniaFact]
    public void With_Allow_overwriting_files_off_a_save_never_replaces_a_file_and_gets_a_numbered_name()
    {
        var (host, display) = Open();
        host.PatternExporter.Existing.Add(@"D:\maps\Display 1_1024x512.png");

        // Decision R2-3: Windows does not ask "replace?", the taken name gets a number and the notice names the setting
        host.PixelmapDialogs.SavePath = @"D:\maps\display 1_1024x512.png";
        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));
        Assert.False(host.PixelmapDialogs.AskedToReplace[^1]);
        Assert.Equal((@"D:\maps\display 1_1024x512_2.png", false), host.PatternExporter.Exports.Select(e => (e.Path, e.Overwrite)).Single());

        // A warning that stays above the preview (decision R3-1): the file that exists, the name used, the folder apart and how to replace
        Pump();
        Assert.True(Named<Border>(host, "RenamedSavesPanel").IsEffectivelyVisible);
        Assert.Equal("Saved as display 1_1024x512_2.png: the name was taken", display.RenamedSavesTitle);
        Assert.Equal([new RenamedSave("display 1_1024x512.png", "display 1_1024x512_2.png")], display.RenamedSaves);
        Assert.Equal(@"D:\maps", display.RenamedSavesFolder);
        Assert.Equal(DisplayBuilderViewModel.NotReplacedNote, display.RenamedSavesReason);
        Assert.Contains("see the message above the preview", display.Notice.Text, StringComparison.Ordinal);
        display.CloseRenamedSavesCommand.Execute(null);
        Pump();
        Assert.False(Named<Border>(host, "RenamedSavesPanel").IsVisible);

        // Save All asks only Rename or Skip, and names the setting
        host.PixelmapDialogs.Folder = @"D:\maps";
        var running = display.SaveAllDisplaysCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => display.IsAskingConflict);
        Pump();
        Assert.False(display.IsOverwriteOffered);
        Assert.False(Named<Button>(host, "ConflictOverwriteButton").IsVisible);
        Assert.Contains("Settings > Storage > Allow overwriting files", display.ConflictQuestion, StringComparison.Ordinal);

        // An Overwrite that arrives anyway (a key, a remembered answer) still keeps the file
        display.ConflictOverwriteCommand.Execute(null);
        Run(running);
        Assert.Equal((@"D:\maps\Display 1_1024x512_3.png", false), (host.PatternExporter.Exports[^1].Path, host.PatternExporter.Exports[^1].Overwrite));

        // The user answered the question: no warning
        Assert.False(display.HasRenamedSaves);
    }

    [AvaloniaFact]
    public void With_Allow_overwriting_files_on_a_listed_png_may_be_replaced_and_is_analysed_again()
    {
        var (host, display) = Open(s => s with { AllowOverwritingFiles = true });
        host.Lister.File(@"D:\maps\Display 1_1024x512.png", 1000);
        host.Import(@"D:\maps");
        host.Settle();
        host.PatternExporter.Existing.Add(@"D:\maps\Display 1_1024x512.png");

        // Windows has asked "replace?" and the user said yes
        host.PixelmapDialogs.SavePath = @"D:\maps\Display 1_1024x512.png";
        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));
        Assert.True(host.PixelmapDialogs.AskedToReplace[^1]);
        Assert.Equal((@"D:\maps\Display 1_1024x512.png", true), host.PatternExporter.Exports.Select(e => (e.Path, e.Overwrite)).Single());
        Assert.Contains(host.Log.Entries, e => e.Message == @"Analyse again: D:\maps\Display 1_1024x512.png");

        // Save All offers Overwrite
        host.PixelmapDialogs.Folder = @"D:\maps";
        var running = display.SaveAllDisplaysCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => display.IsAskingConflict);
        Pump();
        Assert.True(display.IsOverwriteOffered);
        Assert.True(Named<Button>(host, "ConflictOverwriteButton").IsVisible);
        display.ConflictOverwriteCommand.Execute(null);
        Run(running);
        Assert.Equal((@"D:\maps\Display 1_1024x512.png", true), (host.PatternExporter.Exports[^1].Path, host.PatternExporter.Exports[^1].Overwrite));
    }

    [AvaloniaFact]
    public void Even_with_Allow_overwriting_files_on_a_file_used_by_the_render_queue_is_never_replaced()
    {
        var (host, display) = Open(s => s with { AllowOverwritingFiles = true });
        host.PatternExporter.Existing.Add(@"D:\maps\Display 1_1024x512.png");
        display.IsUsedByRenderQueue = p => p.EndsWith("Display 1_1024x512.png", StringComparison.OrdinalIgnoreCase);

        host.PixelmapDialogs.SavePath = @"D:\maps\Display 1_1024x512.png";
        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));

        Assert.Equal((@"D:\maps\Display 1_1024x512_2.png", false), host.PatternExporter.Exports.Select(e => (e.Path, e.Overwrite)).Single());
        Assert.True(display.HasRenamedSaves);
        Assert.Equal(DisplayBuilderViewModel.InUseKeptNote, display.RenamedSavesReason);
        Pump();
    }

    [AvaloniaFact]
    public void Save_canvas_as_writes_every_display_side_by_side()
    {
        var (host, display) = Open();
        display.AddDisplayCommand.Execute(null);
        host.PixelmapDialogs.SavePath = @"E:\out\Canvas_2048x512.png";

        Run(display.SaveCanvasAsCommand.ExecuteAsync(null));

        Assert.Equal("Canvas_2048x512.png", host.PixelmapDialogs.Saves[^1].Suggested);
        Assert.Equal((@"E:\out\Canvas_2048x512.png", false, 2048, 512), Assert.Single(host.PatternExporter.Exports));
    }

    [AvaloniaFact]
    public void Save_all_displays_asks_overwrite_rename_or_skip_with_apply_to_all()
    {
        var (host, display) = Open(s => s with { AllowOverwritingFiles = true });
        display.AddDisplayCommand.Execute(null);
        display.AddDisplayCommand.Execute(null);
        host.PixelmapDialogs.Folder = @"D:\maps";
        host.PatternExporter.Existing.Add(@"D:\maps\Display 1_1024x512.png");
        host.PatternExporter.Existing.Add(@"D:\maps\Display 2_1024x512.png");
        host.PatternExporter.Existing.Add(@"D:\maps\Display 3_1024x512.png");

        var running = display.SaveAllDisplaysCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => display.IsAskingConflict);
        Pump();
        Assert.True(Named<Border>(host, "ConflictPanel").IsVisible);
        display.ConflictRenameCommand.Execute(null);
        TestHost.RunUntil(() => display.IsAskingConflict);
        display.ApplyToAll = true;
        display.ConflictSkipCommand.Execute(null);
        Run(running);

        Assert.Equal([(@"D:\maps\Display 1_1024x512_2.png", false)], host.PatternExporter.Exports.Select(e => (e.Path, e.Overwrite)));
        Assert.Contains("2 skipped", display.Notice.Text, StringComparison.Ordinal);
        Assert.Equal(@"D:\maps", host.Settings.Current.MapBuilder.ExportFolder);

        // Overwrite replaces.
        var again = display.SaveAllDisplaysCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => display.IsAskingConflict);
        display.ApplyToAll = true;
        display.ConflictOverwriteCommand.Execute(null);
        Run(again);
        Assert.Equal(4, host.PatternExporter.Exports.Count);
        Assert.All(host.PatternExporter.Exports.Skip(1), e => Assert.True(e.Overwrite));
    }

    [AvaloniaFact]
    public void A_running_save_shows_its_progress_and_can_be_canceled()
    {
        var (host, display) = Open();
        host.PixelmapDialogs.SavePath = @"D:\maps\x.png";
        host.PatternExporter.Hold = new TaskCompletionSource<bool>();

        var running = display.SaveDisplayAsCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => display.IsExporting && display.ExportStatus.Contains("40%", StringComparison.Ordinal));
        Pump();
        Assert.True(Named<TextBlock>(host, "ExportStatusText").IsEffectivelyVisible);
        Assert.False(Named<Button>(host, "SaveDisplayButton").IsEffectivelyEnabled);
        Assert.False(Named<Button>(host, "SaveCanvasButton").IsEffectivelyEnabled);

        display.CancelExportCommand.Execute(null);
        Run(running);
        Assert.False(display.IsExporting);
        Assert.Empty(host.PatternExporter.Exports);
        Assert.Contains("canceled", display.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void An_unwritable_folder_is_an_error_message()
    {
        var (host, display) = Open();
        host.PixelmapDialogs.SavePath = @"D:\locked\x.png";
        host.PatternExporter.Unwritable.Add(@"D:\locked");

        Run(display.SaveDisplayAsCommand.ExecuteAsync(null));

        Assert.True(display.Notice.IsError);
        Assert.Empty(host.PatternExporter.Exports);
    }
}
