using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// The Slideshow Builder page (spec/57, decisions M5e-5, M5e-6): items from the Files list and from the page, their analysis, order, own
/// settings, problems, the Sequence and Output settings remembered, presets, Add to queue and the output joining the Files list.
/// </summary>
public class SlideshowUiTests
{
    private const string Folder = @"D:\Out";
    private const string Media = @"D:\M";

    private static TestHost Open(string? folder = Folder)
    {
        var host = new TestHost();
        host.Lister.Dir(Folder);
        foreach (var (name, info) in Files)
        {
            host.Lister.File(Path.Combine(Media, name));
            host.Prober.Results[Path.Combine(Media, name)] = info;
        }

        host.Window.Show();
        var vm = host.ViewModel;
        vm.NavigateCommand.Execute(vm.Slideshow);
        if (folder is not null)
        {
            vm.Slideshow.OutputFolder = folder;
        }

        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static readonly (string Name, MediaInfo Info)[] Files =
    [
        ("a.png", new MediaInfo { Kind = MediaKind.Image, Width = 1920, Height = 1080 }),
        ("b.mov", new MediaInfo { Kind = MediaKind.Video, Width = 1280, Height = 720, DurationSeconds = 3, HasAudio = true }),
        ("c.wav", new MediaInfo { Kind = MediaKind.Audio, DurationSeconds = 2, HasAudio = true }),
    ];

    private static string M(string name) => Path.Combine(Media, name);

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    /// <summary>Adds files on the page and waits for their import and analysis.</summary>
    private static SlideshowPageViewModel AddAnalysed(TestHost host, params string[] names)
    {
        var page = host.ViewModel.Slideshow;
        page.AddPaths([.. names.Select(M)]);
        host.WaitForImport();
        host.SettleAnalysis();
        TestHost.RunUntil(() => page.Items.All(r => r.State == MediaProbeState.Done));
        return page;
    }

    [AvaloniaFact]
    public void The_page_starts_empty_with_the_defaults()
    {
        var host = Open(folder: null);
        var page = host.ViewModel.Slideshow;
        host.Window.UpdateLayout();

        Assert.Equal("Slideshow Builder", host.ViewModel.CurrentPage.Title);
        Assert.True(Find<TextBlock>(host, "EmptyTableText").IsEffectivelyVisible);
        Assert.Equal("1920 x 1080 (Full HD)", page.SelectedCanvas.Label);
        Assert.Equal("25 fps", page.SelectedRate.Label);
        Assert.Equal("HAP", page.SelectedCodec.Label);
        Assert.Equal(".mov", page.Extension);
        Assert.Equal(5m, page.ImageSeconds);
        Assert.Equal("slideshow", Find<TextBox>(host, "FileNameBox").Text);
        Assert.False(Find<Button>(host, "SlideshowAddButton").IsEnabled);
        Assert.Equal(SlideshowTimelineBuilder.Empty, page.AddTip);
        Assert.False(Find<Border>(host, "OwnCard").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Files_added_on_the_page_join_the_files_list_and_show_their_place()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "b.mov", "c.wav");
        host.Window.UpdateLayout();

        Assert.NotNull(host.ViewModel.Files.List.FindFile(M("b.mov")));
        Assert.Equal(["Image", "Video", "Audio"], page.Items.Select(r => r.KindText));
        Assert.Equal(["00:00:00:00", "00:00:05:00", "00:00:08:00"], page.Items.Select(r => r.StartText));
        Assert.Equal("3 items  ·  total 00:00:10:00", page.Summary.Split("  ·  about")[0]);
        Assert.Contains("about", page.Summary, StringComparison.Ordinal);
        Assert.True(page.CanAddToQueue);
        Assert.False(Find<TextBlock>(host, "EmptyTableText").IsEffectivelyVisible);
        Assert.Equal("Own settings of a.png", Find<TextBlock>(host, "OwnTitleText").Text);
    }

    [AvaloniaFact]
    public void Add_to_slideshow_on_the_files_page_takes_the_checked_files_in_list_order_and_the_row_button_one_file()
    {
        var host = Open();
        host.Import(Media);
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        files.List.SetChecked(files.List.FindFile(M("c.wav"))!, true);
        files.List.SetChecked(files.List.FindFile(M("a.png"))!, true);
        host.ViewModel.NavigateCommand.Execute(files);
        Dispatcher.UIThread.RunJobs();

        files.AddCheckedToSlideshowCommand.Execute(null);
        var page = host.ViewModel.Slideshow;
        Assert.Equal(["a.png", "c.wav"], page.Items.Select(r => r.Name));
        Assert.Equal("2 files added to the Slideshow Builder", files.Notice.Text);
        Assert.Equal(MediaProbeState.Done, page.Items[0].State);

        files.AddRowToSlideshowCommand.Execute(files.Rows.First(r => r.Name == "a.png"));
        Assert.Equal(["a.png", "c.wav", "a.png"], page.Items.Select(r => r.Name));

        files.Notice.RunAction();
        Assert.Same(page, host.ViewModel.CurrentPage);
    }

    [AvaloniaFact]
    public void Rows_move_with_alt_arrows_and_are_removed_with_the_minus_button()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "b.mov", "c.wav");
        page.SelectedItem = page.Items[2];

        page.MoveUpCommand.Execute(null);
        Assert.Equal(["a.png", "c.wav", "b.mov"], page.Items.Select(r => r.Name));
        Assert.Equal(["00:00:00:00", "00:00:05:00", "00:00:07:00"], page.Items.Select(r => r.StartText));
        Assert.Same(page.Items[1], page.SelectedItem);
        Assert.True(page.MoveUpCommand.CanExecute(null));

        page.MoveItem(1, 0);
        Assert.False(page.MoveUpCommand.CanExecute(null));

        page.RemoveCommand.Execute(page.Items[0]);
        Assert.Equal(["a.png", "b.mov"], page.Items.Select(r => r.Name));
        Assert.Same(page.Items[0], page.SelectedItem);
    }

    [AvaloniaFact]
    public void Own_settings_change_only_the_selected_row_and_show_the_sequence_value_while_off()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "b.mov");
        page.SelectedItem = page.Items[0];

        Assert.False(page.OwnLength.IsOwn);
        Assert.Equal("5 s (Image duration)", page.OwnLength.SequenceText);
        Assert.Equal(5m, page.OwnLength.Value);

        page.OwnLength.IsOwn = true;
        page.OwnLength.Value = 2;
        Assert.True(page.Items[0].HasOwn);
        Assert.Equal("00:00:02:00", page.Items[1].StartText);

        page.SelectedItem = page.Items[1];
        Assert.False(page.OwnLength.IsOwn);
        Assert.Equal("3 s (the whole file)", page.OwnLength.SequenceText);

        page.ImageSeconds = 4;
        page.SelectedItem = page.Items[0];
        Assert.True(page.OwnLength.IsOwn);
        Assert.Equal(2m, page.OwnLength.Value);
        Assert.Equal("4 s (Image duration)", page.OwnLength.SequenceText);

        page.OwnLength.IsOwn = false;
        Assert.False(page.Items[0].HasOwn);
        Assert.Equal("00:00:04:00", page.Items[1].StartText);
    }

    [AvaloniaFact]
    public void Rows_show_times_in_frames_and_the_crossfade_used_when_whole_frames_change_it()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "b.mov");
        page.ImageSeconds = 2.52m;
        page.CrossfadeSeconds = 0.5m;

        Assert.Equal("00:00:02:13", page.Items[0].LengthText);
        Assert.Equal("00:00:02:01", page.Items[1].StartText);
        Assert.Equal("Crossfade 0.48 s used (typed 0.5 s): whole frames", page.Items[0].ProblemText);
        Assert.False(page.Items[0].HasProblem);
        Assert.Contains("Join after it: crossfade 0.48 s (dissolve).", page.Items[0].Tip, StringComparison.Ordinal);
        Assert.Equal("", page.Items[1].ProblemText);

        page.CrossfadeSeconds = 0.4m;
        Assert.Equal("", page.Items[0].ProblemText);
        Assert.Contains("Join after it: crossfade 0.4 s (dissolve).", page.Items[0].Tip, StringComparison.Ordinal);

        page.SelectedRate = SlideshowPageViewModel.Rates.First(r => r.Value == new FrameRate(50, 1));
        Assert.Equal("00:00:02:26", page.Items[0].LengthText);
        Assert.Equal("00:00:02:06", page.Items[1].StartText);
    }

    [AvaloniaFact]
    public void A_setting_too_long_for_an_item_is_shown_on_its_row_and_blocks_add_to_queue()
    {
        var host = Open();
        var page = AddAnalysed(host, "b.mov", "c.wav");

        page.FadeInSeconds = 2;
        page.FadeOutSeconds = 2;
        host.Window.UpdateLayout();

        Assert.True(page.Items[0].HasProblem);
        Assert.False(page.CanAddToQueue);
        Assert.StartsWith("Item 1: ", page.AddTip, StringComparison.Ordinal);
        Assert.True(Find<TextBlock>(host, "AddBlockerText").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Output_fields_say_why_they_are_refused()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png");

        page.CanvasWidth = 1922;
        Assert.Equal("Custom", page.SelectedCanvas.Label);
        Assert.Equal("HAP needs width and height in multiples of 4: use 1924 x 1080.", page.CanvasError);
        Assert.False(page.CanAddToQueue);

        page.SelectedCanvas = SlideshowPage.CanvasPresets[0];
        Assert.Equal(1280m, page.CanvasWidth);
        Assert.Null(page.CanvasError);

        page.SelectedRate = SlideshowPageViewModel.Rates[^1];
        page.CustomRateText = "999";
        Assert.NotNull(page.RateError);
        page.CustomRateText = "12.5";
        Assert.Null(page.RateError);
        Assert.Equal(new Core.Conversion.FrameRate(25, 2), page.Output().Rate);

        page.FileName = "a:b";
        Assert.NotNull(page.NameError);
        Assert.False(page.CanAddToQueue);
    }

    [AvaloniaFact]
    public void An_output_with_the_path_of_an_item_keeps_add_to_queue_off()
    {
        var host = Open();
        host.Lister.Dir(Media);
        var page = AddAnalysed(host, "a.png", "b.mov");
        page.OutputFolder = Media;
        page.RecheckFolder();
        TestHost.RunUntil(() => page.FolderError is null && page.CanAddToQueue);

        page.FileName = "B";
        Assert.False(page.CanAddToQueue);
        Assert.Equal("The output B.mov is a file of this slideshow: choose another name or folder", page.AddTip);

        page.FileName = "b copy";
        Assert.True(page.CanAddToQueue);
    }

    [AvaloniaFact]
    public void A_transparent_background_with_a_codec_without_alpha_says_it_becomes_black()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png");
        Assert.False(Find<ComboBox>(host, "FadesToBox").IsEnabled);

        page.IsTransparent = true;
        host.Window.UpdateLayout();

        Assert.True(Find<ComboBox>(host, "FadesToBox").IsEnabled);
        Assert.False(Find<Button>(host, "BackgroundColourButton").IsEnabled);
        Assert.Contains("black", page.OutputNotes, StringComparison.OrdinalIgnoreCase);
        Assert.True(page.CanAddToQueue);

        page.SelectedCodec = SlideshowPageViewModel.Codecs.First(c => c.Value == "hap_alpha");
        Assert.Equal("", page.OutputNotes);
    }

    [AvaloniaFact]
    public void Use_first_item_takes_its_size_fitted_to_the_codec()
    {
        var host = Open();
        var page = AddAnalysed(host, "c.wav", "b.mov");

        page.UseFirstItemCommand.Execute(null);

        Assert.Equal((1280m, 720m), (page.CanvasWidth, page.CanvasHeight));
        Assert.Equal("1280 x 720 (HD)", page.SelectedCanvas.Label);
    }

    [AvaloniaFact]
    public void An_audio_export_shows_its_own_fields_and_dims_skipped_items()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "c.wav");

        page.IsAudio = true;
        page.SelectedAudioFormat = SlideshowPageViewModel.AudioFormats[1];
        page.SkipItemsWithoutAudio = true;
        host.Window.UpdateLayout();

        Assert.Equal(".mp3", page.Extension);
        Assert.True(Find<ComboBox>(host, "Mp3RateBox").IsEffectivelyVisible);
        Assert.False(Find<ComboBox>(host, "CodecBox").IsEffectivelyVisible);
        Assert.True(page.Items[0].IsSkipped);
        Assert.Equal("skipped", page.Items[0].StartText);
        Assert.Equal("00:00:00:00", page.Items[1].StartText);
    }

    [AvaloniaFact]
    public void Settings_are_remembered_and_presets_load_their_values()
    {
        var host = Open();
        var page = host.ViewModel.Slideshow;

        page.CrossfadeSeconds = 1.5m;
        page.SelectedCodec = SlideshowPageViewModel.Codecs.First(c => c.Value == "prores");
        var saved = host.Settings.Current.Slideshow;
        Assert.Equal(1.5, saved.Sequence.CrossfadeSeconds);
        Assert.Equal("prores", saved.Output.VideoFunction);
        Assert.Equal(Folder, saved.OutputFolder);

        page.PresetNameText = "ProRes show";
        page.SavePresetCommand.Execute(null);
        Assert.Equal(["ProRes show"], page.Presets.Select(p => p.Name));
        Assert.Equal("", page.PresetNameText);

        page.CrossfadeSeconds = 0;
        page.SelectedCodec = SlideshowPageViewModel.Codecs[0];
        page.PresetNameText = "prores SHOW";
        Assert.Equal("Replaces the preset with this name", page.PresetNameHint);

        page.LoadPresetCommand.Execute(page.Presets[0]);
        Assert.Equal(1.5m, page.CrossfadeSeconds);
        Assert.Equal("prores", page.SelectedCodec.Value);
        Assert.Equal(1.5, host.Settings.Current.Slideshow.Sequence.CrossfadeSeconds);
    }

    [AvaloniaFact]
    public void Add_to_queue_puts_a_slideshow_job_in_the_shared_queue_and_the_output_joins_the_files_list()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "b.mov");
        page.FileName = "show";
        page.SelectedItem = page.Items[1];
        page.OwnCrossfade.IsOwn = true;
        page.OwnCrossfade.Value = 1;

        page.AddToQueueCommand.Execute(null);
        var queue = host.ViewModel.Files.RenderQueue!;
        TestHost.RunUntil(() => !page.AddToQueueCommand.IsRunning && queue.Jobs.Count == 1);

        Assert.True(host.ViewModel.Files.IsConversionPanelExpanded);
        Assert.True(Find<Border>(host, "ConversionBody").IsEffectivelyVisible);
        Assert.Equal("show.mov", queue.Jobs[0].Name);
        Assert.Equal("Slideshow", queue.Jobs[0].KindLabel);

        queue.StartPauseCommand.Execute(null);
        TestHost.RunUntil(() => host.Runner.Started.Count == 1);
        var job = Assert.IsType<SlideshowJob>(Assert.Single(host.Runner.Jobs));
        Assert.Equal([M("a.png"), M("b.mov")], job.Items.Select(i => i.Path));
        Assert.Equal(1, job.Items[1].Settings.CrossfadeSeconds);

        host.Lister.File(Path.Combine(Folder, "show.mov"));
        host.Runner.Finish(Path.Combine(Folder, "show.mov"));
        TestHost.RunUntil(() => host.ViewModel.Files.List.FindFile(Path.Combine(Folder, "show.mov")) is { Source: null });
    }

    [AvaloniaFact]
    public void Presets_are_renamed_and_deleted_in_settings_and_the_page_follows()
    {
        var host = Open();
        var page = host.ViewModel.Slideshow;
        page.PresetNameText = "Show A";
        page.SavePresetCommand.Execute(null);
        page.PresetNameText = "Show B";
        page.SavePresetCommand.Execute(null);
        var section = host.ViewModel.Settings.SlideshowPresets;
        Assert.Equal(["Show A", "Show B"], section.Presets.Select(p => p.Name));
        Assert.Contains("HAP, 1920 x 1080, 25 fps", section.Presets[0].Summary, StringComparison.Ordinal);

        var a = section.Presets[0];
        a.EditName = "show b";
        a.RenameCommand.Execute(null);
        Assert.Equal("Another preset has this name", a.Error);

        a.EditName = "Opening";
        a.RenameCommand.Execute(null);
        Assert.Equal(["Opening", "Show B"], page.Presets.Select(p => p.Name));

        section.Presets[1].DeleteCommand.Execute(null);
        Assert.Equal(["Opening"], page.Presets.Select(p => p.Name));
        Assert.Equal(["Opening"], host.Settings.Current.Slideshow.Presets.Select(p => p.Name));
    }

    [AvaloniaFact]
    public void A_name_already_in_the_folder_asks_on_the_slideshow_page()
    {
        var temp = Path.Combine(Path.GetTempPath(), "sad-ui-slideshow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var host = Open(folder: null);
            host.Lister.Dir(temp);
            var page = AddAnalysed(host, "a.png");
            page.OutputFolder = temp;
            page.RecheckFolder();
            TestHost.RunUntil(() => page.CanAddToQueue);
            File.WriteAllText(Path.Combine(temp, "slideshow.mov"), "user file");
            var queue = host.ViewModel.Files.RenderQueue!;

            page.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => queue.IsConflictVisible);
            host.Window.UpdateLayout();

            Assert.Same(page, host.ViewModel.CurrentPage);
            var dialog = host.Window.GetVisualDescendants().OfType<SeekAndDecode.App.Views.SlideshowPageView>().Single()
                .GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ConflictDialog");
            Assert.True(dialog.IsEffectivelyVisible);
            queue.ConflictRenameCommand.Execute(null);
            TestHost.RunUntil(() => queue.Jobs.Count == 1);
            Assert.Equal("slideshow_2.mov", queue.Jobs[0].Name);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [AvaloniaFact]
    public void An_own_setting_turned_off_shows_the_sequence_value_again()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png", "b.mov");
        page.CrossfadeSeconds = 1;
        page.SelectedItem = page.Items[0];

        page.OwnCrossfade.IsOwn = true;
        page.OwnCrossfade.Value = 0.3m;
        page.OwnShape.IsOwn = true;
        page.OwnShape.Selected = page.OwnShape.Choices[1];
        Assert.Equal(0.3, page.Items[0].Own!.CrossfadeSeconds);

        page.OwnCrossfade.IsOwn = false;
        page.OwnShape.IsOwn = false;

        Assert.Equal(1m, page.OwnCrossfade.Value);
        Assert.Equal(page.OwnShape.Choices[0], page.OwnShape.Selected);
        Assert.True(page.Items[0].Own is null or { IsEmpty: true });
        Assert.False(page.Items[0].HasOwn);

        // Selecting the row again still shows the sequence values
        page.SelectedItem = page.Items[1];
        page.SelectedItem = page.Items[0];
        Assert.False(page.OwnCrossfade.IsOwn);
        Assert.Equal(1m, page.OwnCrossfade.Value);
    }

    [AvaloniaFact]
    public void An_alpha_codec_turns_transparent_on_and_a_colour_background_with_it_is_warned()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png");
        Assert.False(page.IsTransparent);
        Assert.Null(page.AlphaFlattenWarning);

        page.SelectedCodec = SlideshowPageViewModel.Codecs.First(c => c.Value == HapFunction.HapAlpha);
        host.Window.UpdateLayout();
        Assert.True(page.IsTransparent);
        Assert.True(Find<ComboBox>(host, "FadesToBox").IsEnabled);
        Assert.Null(page.Output().Background);

        page.IsTransparent = false;
        host.Window.UpdateLayout();
        Assert.NotNull(page.AlphaFlattenWarning);
        Assert.True(Find<TextBlock>(host, "AlphaFlattenText").IsEffectivelyVisible);
        Assert.False(Find<ComboBox>(host, "FadesToBox").IsEnabled);

        page.SelectedCodec = SlideshowPageViewModel.Codecs.First(c => c.Value == "prores");
        page.SelectedProResProfile = SlideshowPageViewModel.ProResProfiles.First(p => p.Value == ProResProfile.Hq);
        Assert.False(page.IsTransparent);
        Assert.Null(page.AlphaFlattenWarning);
        page.SelectedProResProfile = SlideshowPageViewModel.ProResProfiles.First(p => p.Value == ProResProfile.P4444);
        Assert.True(page.IsTransparent);

        // A preset keeps what it saved: an alpha codec on a colour stays on the colour
        page.IsTransparent = false;
        page.PresetNameText = "Alpha on black";
        page.SavePresetCommand.Execute(null);
        page.SelectedCodec = SlideshowPageViewModel.Codecs[0];
        page.LoadPresetCommand.Execute(page.Presets.Single());
        Assert.False(page.IsTransparent);
        Assert.NotNull(page.AlphaFlattenWarning);
    }

    [AvaloniaFact]
    public void The_background_colour_comes_from_the_windows_colour_dialog_with_the_shared_custom_colours()
    {
        var host = Open();
        var page = AddAnalysed(host, "a.png");
        host.PixelmapDialogs.Color = "#112233";
        host.PixelmapDialogs.CustomColors = ["#445566"];

        Find<Button>(host, "BackgroundColourButton").Command!.Execute(null);
        TestHost.RunUntil(() => page.BackgroundColour == "#112233");

        Assert.Equal(["color #000000"], host.PixelmapDialogs.Calls);
        Assert.Equal(new Rgb(0x11, 0x22, 0x33), page.Output().Background);
        Assert.Equal("#445566", host.Settings.Current.MapBuilder.CustomColors[0]);
        Assert.Equal("#112233", host.Settings.Current.Slideshow.Output.Background?.ToHex());

        host.PixelmapDialogs.Color = null;
        Find<Button>(host, "BackgroundColourButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("#112233", page.BackgroundColour);
    }

    [AvaloniaFact]
    public void The_vertical_scroll_bar_never_covers_the_remove_buttons()
    {
        var host = Open();
        var page = AddAnalysed(host, [.. Enumerable.Repeat("a.png", 40)]);
        host.Window.UpdateLayout();
        var list = Find<ListBox>(host, "ItemsList");
        var bar = list.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().Single(b => b.Orientation == Avalonia.Layout.Orientation.Vertical);
        Assert.True(bar.IsEffectivelyVisible);
        var barLeft = Avalonia.VisualExtensions.TranslatePoint(bar, new Avalonia.Point(0, 0), list)!.Value.X;

        var removes = list.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("rowAction") && b.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(removes);
        foreach (var remove in removes)
        {
            Assert.True(Avalonia.VisualExtensions.TranslatePoint(remove, new Avalonia.Point(remove.Bounds.Width, 0), list)!.Value.X <= barLeft, "a remove button under the scroll bar");
        }

        Assert.Equal(40, page.Items.Count);
    }
}
