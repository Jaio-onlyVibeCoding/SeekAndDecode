using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>Analysis in the list, columns, filter on analysed values (spec/40, spec/30).</summary>
public class MediaColumnsTests
{
    private static TestHost Sample(Func<AppSettings, AppSettings>? settings = null)
    {
        var host = new TestHost(savedSettings: settings);
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        host.Lister.File(@"D:\M\intro.mp4", 5000).File(@"D:\M\logo.png", 100).File(@"D:\M\final.mov", 9000).File(@"D:\M\song.wav", 3000).File(@"D:\M\corrupt.mp4", 20);
        return host;
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static FileRowViewModel Row(FilesPageViewModel files, string name) => files.Rows.First(r => r.Name == name);

    [AvaloniaFact]
    public void A_value_the_file_does_not_have_shows_a_dash_only_after_the_analysis()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\T\voice.mp4");
        host.Lister.File(@"D:\T\corrupt.mp4");
        host.Prober.Results[@"D:\T\voice.mp4"] = new SeekAndDecode.Core.Media.MediaInfo { Kind = MediaKind.Audio, HasAudio = true, AudioCodec = "AAC" };
        host.Prober.Hold = true;
        host.Import(@"D:\T");
        var files = host.ViewModel.Files;
        Assert.Equal("", Row(files, "voice.mp4").CellFor(ListColumn.Resolution).Text); // still waiting

        host.Prober.Hold = false;
        host.SettleAnalysis();

        var cell = Row(files, "voice.mp4").CellFor(ListColumn.Resolution);
        Assert.Equal("-", cell.Text);
        Assert.Equal("This file does not have this value", cell.Tip);
        Assert.Null(cell.Color);
        Assert.Equal("AAC", Row(files, "voice.mp4").CellFor(ListColumn.AudioCodec).Text);
        Assert.Equal("", Row(files, "voice.mp4").CellFor(ListColumn.NameAlerts).Text); // no alerts is not a missing value
        Assert.Equal("", Row(files, "corrupt.mp4").CellFor(ListColumn.Resolution).Text); // unknown, its red icon says why
    }

    [AvaloniaFact]
    public void An_alpha_the_metadata_cannot_tell_shows_a_question_mark_and_is_counted_by_a_filter()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\T\notch.mov");
        host.Prober.Results[@"D:\T\notch.mov"] = new SeekAndDecode.Core.Media.MediaInfo { Kind = MediaKind.Video, VideoCodec = "NotchLC", PixelFormatFromDecoderOnly = true, BitDepth = 12 };
        host.Import(@"D:\T");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;

        var cell = Row(files, "notch.mov").CellFor(ListColumn.AlphaChannel);
        Assert.Equal("?", cell.Text);
        Assert.Contains("Not known from the metadata", cell.Tip, StringComparison.Ordinal);
        Assert.Contains("decoder", Row(files, "notch.mov").CellFor(ListColumn.BitDepth).Tip, StringComparison.Ordinal);

        AddCondition(files, FilterField.AlphaChannel, FilterOperator.No, "");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(files.Rows, r => r.Name == "notch.mov");
        Assert.Equal("Showing 0 of 1 file - 1 not known from the metadata", files.FilterStatusText);
    }

    [AvaloniaFact]
    public void A_file_that_gives_no_answer_in_time_is_marked_timeout_not_unreadable()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\T\slow.mp4").File(@"D:\T\corrupt.mp4").File(@"D:\T\good.mov");
        host.Import(@"D:\T");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;

        var slow = Row(files, "slow.mp4");
        Assert.True(slow.HasProbeTimeout);
        Assert.False(slow.HasProbeError);
        Assert.StartsWith("Timeout:", slow.ProbeErrorTip, StringComparison.Ordinal);
        Assert.Equal("", slow.CellFor(ListColumn.VideoCodec).Text);
        Assert.True(Row(files, "corrupt.mp4").HasProbeError);
        Assert.False(Row(files, "corrupt.mp4").HasProbeTimeout);
        Assert.Equal("1 file could not be read, 1 file: timeout", files.AnalysisProblemText);

        AddCondition(files, FilterField.VideoCodec, FilterOperator.Is, "HAP Q");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("1 could not be read, 1 timeout", files.FilterStatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void The_dash_is_only_drawn_a_filter_does_not_see_it()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\T\voice.mp4");
        host.Prober.Results[@"D:\T\voice.mp4"] = new SeekAndDecode.Core.Media.MediaInfo { Kind = MediaKind.Audio, HasAudio = true, AudioCodec = "AAC" };
        host.Import(@"D:\T");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;

        AddCondition(files, FilterField.VideoCodec, FilterOperator.Contains, "-");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(files.Rows, r => r.Name == "voice.mp4");
    }

    [AvaloniaFact]
    public void A_type_filter_follows_the_kind_found_by_the_analysis()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\T\voice.mp4");
        host.Prober.Results[@"D:\T\voice.mp4"] = new SeekAndDecode.Core.Media.MediaInfo { Kind = MediaKind.Audio, HasAudio = true, AudioCodec = "AAC" };
        host.Prober.Hold = true;
        host.Import(@"D:\T");
        var files = host.ViewModel.Files;
        AddCondition(files, FilterField.Type, FilterOperator.Is, "").SelectedType = FilterConditionViewModel.TypeChoices.First(c => c.Value == "Audio");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(files.Rows, r => r.Name == "voice.mp4"); // an .mp4 counts as video until it is analysed

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Contains(files.Rows, r => r.Name == "voice.mp4");
    }

    private static string[] FileNames(FilesPageViewModel files) => [.. files.Rows.Where(r => r.IsFile).Select(r => r.Name)];

    private static TextBlock[] Cells(TestHost host, string rowName)
    {
        host.Window.UpdateLayout();
        var row = host.Window.GetVisualDescendants().OfType<RowCellsPanel>().First(p => (p.DataContext as FileRowViewModel)?.Name == rowName);
        return [.. row.Children.OfType<TextBlock>()];
    }

    private static FilterConditionViewModel AddCondition(FilesPageViewModel files, FilterField field, FilterOperator op, string value = "")
    {
        files.AddConditionCommand.Execute(null);
        var condition = files.FilterConditions[^1];
        condition.SelectedField = FilterConditionViewModel.FieldChoices.First(c => c.Value == field);
        condition.SelectedOperator = condition.OperatorChoices.First(c => c.Value == op);
        condition.Value = value;
        return condition;
    }

    [AvaloniaFact]
    public void After_an_import_the_columns_fill_and_the_status_says_when_it_is_running()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();

        Assert.True(files.IsAnalysing);
        Assert.Equal("Analysing 0 of 5 files", files.AnalysisText);
        Assert.Equal("", Row(files, "intro.mp4").CellFor(ListColumn.VideoCodec).Text);

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.False(files.IsAnalysing);
        Assert.Equal("", files.AnalysisText);
        Assert.Equal("H.264", Row(files, "intro.mp4").CellFor(ListColumn.VideoCodec).Text);
        Assert.Equal(["mp4", "H.264", "1920x1080", "29.97", "4.88 KB"], Cells(host, "intro.mp4").Select(c => c.Text));
        Assert.Equal(["mov", "HAP Q", "3840x2160", "50", "8.78 KB"], Cells(host, "final.mov").Select(c => c.Text));
    }

    [AvaloniaFact]
    public void Status_bar_shows_an_indicator_while_analysing()
    {
        var host = Sample();
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();
        var bar = host.Window.GetVisualDescendants().OfType<ProgressBar>().First(b => b.Name == "AnalysisBusyBar");
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(bar.IsIndeterminate);
        host.Prober.Hold = false;
        host.SettleAnalysis();
        Assert.False(bar.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void A_file_that_cannot_be_read_shows_the_icon_and_the_reason_and_the_status_counts_it()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.SettleAnalysis();

        var row = Row(files, "corrupt.mp4");
        Assert.True(row.HasProbeError);
        Assert.Contains("damaged", row.ProbeErrorTip, StringComparison.Ordinal);
        Assert.Equal("", row.CellFor(ListColumn.VideoCodec).Text);
        Assert.Equal("20 B", row.CellFor(ListColumn.Size).Text.Replace("bytes", "B", StringComparison.Ordinal));
        Assert.Equal("1 file could not be read", files.AnalysisProblemText);
        Assert.False(Row(files, "intro.mp4").HasProbeError);
    }

    [AvaloniaFact]
    public void Clear_and_remove_stop_the_analysis()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();
        Assert.Equal(5, host.Probes.ActiveCount);

        files.List.SetChecked(files.List.FindFile(@"D:\M\intro.mp4")!, true);
        files.RequestRemoveCheckedCommand.Execute(null);
        files.ConfirmRemoveCheckedCommand.Execute(null);
        Assert.Equal(4, host.Probes.ActiveCount);
        Assert.Equal("Analysing 0 of 4 files", files.AnalysisText);

        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);
        Assert.Equal(0, host.Probes.ActiveCount);
        Assert.False(files.IsAnalysing);
        host.Prober.Hold = false;
        host.SettleAnalysis();
        Assert.False(files.IsAnalysing);
    }

    [AvaloniaFact]
    public void A_rename_stops_the_analysis_of_the_file_and_it_starts_again_under_the_new_name()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();

        files.SelectedRow = Row(files, "intro.mp4");
        files.BeginEditSelected();
        Row(files, "intro.mp4").EditName = "opening.mp4";
        var task = files.CommitEditAsync(files.SelectedRow!);
        TestHost.RunUntil(() => task.IsCompleted);
        Pump();

        host.Prober.Hold = false;
        host.SettleAnalysis();
        Assert.Contains(@"D:\M\opening.mp4", host.Prober.Started);
        Assert.Equal("H.264", Row(files, "opening.mp4").CellFor(ListColumn.VideoCodec).Text);
        Assert.False(files.IsAnalysing);
    }

    [AvaloniaFact]
    public void Rename_of_an_analysed_file_keeps_the_values_without_a_new_analysis()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var before = host.Prober.Started.Count;

        files.SelectedRow = Row(files, "intro.mp4");
        files.BeginEditSelected();
        Row(files, "intro.mp4").EditName = "opening.mp4";
        var task = files.CommitEditAsync(files.SelectedRow!);
        TestHost.RunUntil(() => task.IsCompleted);
        host.SettleAnalysis();

        Assert.Equal(before, host.Prober.Started.Count);
        Assert.Equal("H.264", Row(files, "opening.mp4").CellFor(ListColumn.VideoCodec).Text);
    }

    [AvaloniaFact]
    public void Media_filter_leaves_out_unknown_files_counts_them_and_updates_by_itself()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();

        AddCondition(files, FilterField.VideoCodec, FilterOperator.Is, "HAP Q");
        Assert.Empty(FileNames(files));
        Assert.Equal("Showing 0 of 5 files - 5 not analysed yet", files.FilterStatusText);

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Equal(["final.mov"], FileNames(files));
        Assert.Equal("Showing 1 of 5 files - 1 could not be read", files.FilterStatusText);
    }

    [AvaloniaFact]
    public void Negative_media_filter_does_not_show_files_not_analysed()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();

        AddCondition(files, FilterField.VideoCodec, FilterOperator.IsNot, "HAP Q");
        Assert.Empty(FileNames(files));

        host.Prober.Hold = false;
        host.SettleAnalysis();
        Assert.Contains("intro.mp4", FileNames(files));
        Assert.DoesNotContain("final.mov", FileNames(files));
        Assert.DoesNotContain("corrupt.mp4", FileNames(files));
    }

    [AvaloniaFact]
    public void A_filter_without_media_conditions_says_nothing_about_the_analysis()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Pump();
        files.QuickSearchText = "intro";
        Assert.Equal("Showing 1 of 5 files", files.FilterStatusText);
    }

    [AvaloniaFact]
    public void Media_filter_offers_the_right_operators_and_hints()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var alpha = AddCondition(files, FilterField.AlphaChannel, FilterOperator.Yes);
        Assert.False(alpha.ShowValue);
        var width = AddCondition(files, FilterField.Width, FilterOperator.Between, "100");
        Assert.True(width.ShowValue2);
        var codec = AddCondition(files, FilterField.VideoCodec, FilterOperator.Contains, "x");
        Assert.Contains("HAP", codec.ValueHint, StringComparison.Ordinal);

        // * stands for any characters on text values only (user 2026-11-16).
        Assert.StartsWith("* stands for any characters", codec.ValueTip, StringComparison.Ordinal);
        Assert.NotNull(AddCondition(files, FilterField.Name, FilterOperator.Is, "a").ValueTip);
        Assert.NotNull(AddCondition(files, FilterField.Folder, FilterOperator.StartsWith, "a").ValueTip);
        Assert.Null(width.ValueTip);
        Assert.Null(AddCondition(files, FilterField.Name, FilterOperator.MatchesRegex, "a").ValueTip);
        codec.SelectedField = FilterConditionViewModel.FieldChoices.First(c => c.Value == FilterField.Size);
        Assert.Null(codec.ValueTip);
        Assert.Contains(FilterField.BitDepth, FilterConditionViewModel.FieldChoices.Select(c => c.Value));
    }

    [AvaloniaFact]
    public void A_column_turned_on_shows_values_and_is_saved_and_size_stays_last()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.SettleAnalysis();

        files.ColumnChoices.First(c => c.Column == ListColumn.BitDepth).IsVisible = true;
        Pump();

        Assert.Equal(ListColumn.Size, files.Columns.Visible[^1].Column);
        Assert.Contains(host.Settings.Current.Ui.Columns, c => c is { Column: ListColumn.BitDepth, Visible: true });
        var cells = Cells(host, "intro.mp4").Select(c => c.Text).ToList();
        Assert.Equal(6, cells.Count);
        Assert.Equal("8", cells[^2]);

        files.ColumnChoices.First(c => c.Column == ListColumn.Size).IsVisible = false;
        Pump();
        Assert.Equal(5, Cells(host, "intro.mp4").Length);
        Assert.Equal(ListColumn.BitDepth, files.Columns.Visible[^1].Column);
    }

    [AvaloniaFact]
    public void Name_cannot_be_turned_off_and_is_not_in_the_menu()
    {
        var files = Sample().ViewModel.Files;
        Assert.DoesNotContain(files.ColumnChoices, c => c.Column == ListColumn.Name);
        files.Columns.SetVisible(ListColumn.Name, false);
        Assert.True(files.Columns.IsVisible(ListColumn.Name));
    }

    [AvaloniaFact]
    public void Dragging_a_handle_changes_the_width_for_header_and_rows_and_saves_it_when_done()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.SettleAnalysis();
        host.Window.UpdateLayout();

        var header = host.Window.GetVisualDescendants().OfType<ColumnHeaderPanel>().Single();
        var grip = header.Children.OfType<Thumb>().First(t => (ListColumn)t.Tag! == ListColumn.VideoCodec);
        var before = files.Columns.Visible.First(c => c.Column == ListColumn.VideoCodec).Width;

        grip.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragDeltaEvent, Vector = new Vector(50, 0) });
        Pump();
        host.Window.UpdateLayout();

        Assert.Equal(before + 50, files.Columns.Visible.First(c => c.Column == ListColumn.VideoCodec).Width);
        Assert.Same(grip, header.Children.OfType<Thumb>().First(t => (ListColumn)t.Tag! == ListColumn.VideoCodec)); // still the same handle under the pointer
        Assert.Equal(before + 50, Cells(host, "intro.mp4")[1].Bounds.Width);
        Assert.Equal(before, host.Settings.Current.Ui.Columns.First(c => c.Column == ListColumn.VideoCodec).Width); // not on every pixel

        grip.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragCompletedEvent, Vector = default });
        Pump();
        Assert.Equal(before + 50, host.Settings.Current.Ui.Columns.First(c => c.Column == ListColumn.VideoCodec).Width);
    }

    [AvaloniaFact]
    public void Name_width_can_be_dragged_and_a_column_cannot_get_too_narrow()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.Columns.SetWidth(ListColumn.Name, 500);
        Assert.Equal(500, files.NameColumnWidth);
        files.Columns.SetWidth(ListColumn.Size, 1);
        Assert.Equal(ListColumns.MinWidth, files.Columns.Visible[^1].Width);
    }

    [AvaloniaFact]
    public void Saved_columns_are_used_at_start()
    {
        var columns = ListColumns.Normalize([new ColumnSetting(ListColumn.Name, true, 222), new ColumnSetting(ListColumn.Size, false, 90)]);
        var host = Sample(s => s with { Ui = s.Ui with { Columns = columns } });
        var files = host.ViewModel.Files;
        Assert.Equal(222, files.NameColumnWidth);
        Assert.False(files.ColumnChoices.First(c => c.Column == ListColumn.Size).IsVisible);
    }

    [AvaloniaFact]
    public void Reset_columns_brings_back_the_defaults()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.ColumnChoices.First(c => c.Column == ListColumn.BitDepth).IsVisible = true;
        files.Columns.SetWidth(ListColumn.Name, 700);
        files.ResetColumnsCommand.Execute(null);
        Assert.False(files.ColumnChoices.First(c => c.Column == ListColumn.BitDepth).IsVisible);
        Assert.Equal(360, files.NameColumnWidth);
        Assert.Equal(ListColumns.Defaults, host.Settings.Current.Ui.Columns);
    }

    [AvaloniaFact]
    public void The_list_scrolls_sideways_and_the_titles_follow()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Window.Width = 900;
        host.Import(@"D:\M");
        host.SettleAnalysis();
        foreach (var choice in files.ColumnChoices)
        {
            choice.IsVisible = true;
        }

        Pump();
        host.Window.UpdateLayout();
        var list = host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList");
        var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroller.Extent.Width > scroller.Viewport.Width, $"extent {scroller.Extent.Width}, viewport {scroller.Viewport.Width}");

        scroller.Offset = new Vector(300, 0);
        Pump();
        host.Window.UpdateLayout();
        Pump();

        var header = host.Window.GetVisualDescendants().OfType<ColumnHeaderPanel>().Single();
        Assert.Equal(-scroller.Offset.X, ((TranslateTransform)header.RenderTransform!).X);
        Assert.True(scroller.Offset.X > 0);
    }

    [AvaloniaFact]
    public void Menu_lists_every_column_with_a_check_mark_and_reset()
    {
        var host = Sample();
        var menu = host.Window.FindControl<MenuItem>("ColumnsMenu")!;
        var items = menu.ItemsSource!.Cast<object>().ToList();
        Assert.Equal(ListColumns.All.Count + 1, items.Count); // every column but Name, a separator, Reset
        var bitDepth = items.OfType<MenuItem>().First(i => (string?)i.Header == "Bit depth");
        Assert.Equal(MenuItemToggleType.CheckBox, bitDepth.ToggleType);
        Assert.True(bitDepth.StaysOpenOnClick);
        Assert.Equal("Reset columns", items.OfType<MenuItem>().Last().Header);
    }

    [AvaloniaFact]
    public void Highlight_rule_colours_the_matching_cell_and_follows_a_settings_change()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var neutral = Cells(host, "final.mov")[1].Foreground;

        host.Settings.Update(s => s with
        {
            Highlight = new HighlightSettings { Rules = new([new HighlightRule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "", "#FF66CC")]) },
        });
        Pump();
        host.Window.UpdateLayout();

        var cells = Cells(host, "final.mov");
        Assert.Equal(Color.Parse("#FF66CC"), ((ISolidColorBrush)cells[1].Foreground!).Color);
        Assert.Equal(neutral, cells[2].Foreground); // resolution: no rule
        Assert.Equal(neutral, Cells(host, "intro.mp4")[1].Foreground); // H.264: no match
        Assert.Equal("#FF66CC", Row(files, "final.mov").CellFor(ListColumn.VideoCodec).Color);

        host.Settings.Update(s => s with { Highlight = new HighlightSettings() });
        Pump();
        host.Window.UpdateLayout();
        Assert.Equal(neutral, Cells(host, "final.mov")[1].Foreground);
    }

    [AvaloniaFact]
    public void Folder_rows_show_only_their_size()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var folder = files.Rows.First(r => r.IsFolder);
        Assert.Equal("", folder.CellFor(ListColumn.VideoCodec).Text);
        Assert.NotEqual("", folder.CellFor(ListColumn.Size).Text);
        Assert.Equal("", folder.CellFor(ListColumn.Extension).Text);
    }

    [AvaloniaFact]
    public void Analysed_type_replaces_the_type_from_the_extension()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Results[@"D:\M\intro.mp4"] = new MediaInfo { Kind = MediaKind.Audio, AudioCodec = "AAC", HasAudio = true };
        host.Import(@"D:\M");
        Assert.Equal("Video", Row(files, "intro.mp4").CellFor(ListColumn.Type).Text);
        host.SettleAnalysis();
        Assert.Equal("Audio", Row(files, "intro.mp4").CellFor(ListColumn.Type).Text);
    }

    [AvaloniaFact]
    public void Big_list_applies_results_quickly()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();
        for (var i = 0; i < 2000; i++)
        {
            host.Lister.File($@"D:\Big\clip_{i:D5}.mp4", 1000);
        }

        host.Import(@"D:\Big");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        host.SettleAnalysis();
        watch.Stop();

        Assert.Equal(0, host.ViewModel.Files.List.PendingProbeCount);
        Assert.Equal("H.264", host.ViewModel.Files.Rows.First(r => r.IsFile).CellFor(ListColumn.VideoCodec).Text);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
    }
}
