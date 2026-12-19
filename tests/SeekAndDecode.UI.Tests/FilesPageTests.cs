using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.UI.Tests;

/// <summary>Files page (spec/30, spec/45): import, tree rows, check boxes, sizes and totals, alerts, clear, skipped details, Import path, cancel.</summary>
public class FilesPageTests
{
    private static TestHost ShownHost()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static string[] RowNames(FilesPageViewModel files) =>
        [.. files.Rows.Select(r => new string(' ', r.Row.Depth * 2) + r.Name)];

    [AvaloniaFact]
    public void Drops_are_accepted_anywhere_on_the_empty_page()
    {
        var host = ShownHost();
        var page = host.Window.GetVisualDescendants().OfType<FilesPageView>().Single();
        Assert.True(host.ViewModel.Files.IsEmpty);

        // Drag and drop goes to the element under the pointer: in the middle of the empty list (and near the edges) it must be part of the
        // page, otherwise Windows shows the "no" sign (bug found by the user: only the Name header accepted the first drop)
        host.Window.CaptureRenderedFrame()?.Dispose(); // hit testing uses the last rendered scene
        var area = Find<Panel>(host, "ListArea");
        var origin = area.TranslatePoint(default, host.Window)!.Value;
        foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.1, 0.9), (0.9, 0.2) })
        {
            var hit = host.Window.InputHitTest(new Point(origin.X + (area.Bounds.Width * fx), origin.Y + (area.Bounds.Height * fy))) as Visual;
            Assert.NotNull(hit);
            Assert.True(hit == page || hit.GetVisualAncestors().Contains(page), $"hit {hit.GetType().Name} at {fx},{fy}");
        }

        host.Window.Close();
    }

    [AvaloniaFact]
    public void Partly_checked_folder_shows_a_dash_in_the_theme_colour_and_the_count()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\b.mp4").File(@"D:\M\c.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        var folder = files.Rows.Single(r => r.IsFolder);
        files.List.SetChecked(files.List.FindFile(@"D:\M\a.mp4")!, true);
        files.InvertCheckedCommand.Execute(null); // refresh the rows through a command, then back
        files.InvertCheckedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(folder.IsChecked);
        Assert.Equal("1/3", folder.CheckCountText);
        Assert.Equal("1 of 3 files checked", folder.CheckCountTip);
        var count = host.Window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "FolderCheckCount" && t.IsEffectivelyVisible);
        Assert.Equal("1/3", count.Text);

        // The partial mark is a dash in the theme colour on an empty box (not a white square on a filled box)
        var box = host.Window.GetVisualDescendants().OfType<CheckBox>().First(c => c.DataContext == folder);
        var glyph = box.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.Name == "CheckGlyph");
        Assert.True(glyph.Bounds.Width > glyph.Bounds.Height * 3, "dash");
        var accent = (Avalonia.Media.ISolidColorBrush)Avalonia.Application.Current!.FindResource("SadAccentBrush")!;
        Assert.Equal(accent.Color, ((Avalonia.Media.ISolidColorBrush)glyph.Fill!).Color);

        files.CheckAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(folder.IsChecked);
        Assert.Equal("", folder.CheckCountText);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Imported_folder_shows_tree_rows_sizes_and_totals()
    {
        var host = ShownHost();
        host.Lister
            .File(@"D:\Media\Sub\b.mov", 2 * 1024 * 1024)
            .File(@"D:\Media\a.mp4", 1536)
            .File(@"D:\Media\notes.txt");

        host.Import(@"D:\Media");

        var files = host.ViewModel.Files;
        Assert.Equal([@"D:\Media", "  Sub", "    b.mov", "  a.mp4"], RowNames(files));
        Assert.Equal("1.50 KB", files.Rows.Single(r => r.Name == "a.mp4").SizeText);
        Assert.Equal("2.00 MB", files.Rows.Single(r => r.Name == "Sub").SizeText);
        Assert.Equal("2 files - 2.00 MB", files.StatusSummary);
        Assert.Equal("2 files - 2.00 MB", Find<TextBlock>(host, "FilesSummaryText").Text);
        Assert.Equal("2 files found - 1 file skipped", Find<TextBlock>(host, "LastImportText").Text);
        Assert.True(Find<Button>(host, "SkippedDetailsButton").IsVisible);
        Assert.False(files.IsEmpty);
    }

    [AvaloniaFact]
    public void Same_files_imported_twice_are_listed_once()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\b.mp4");

        host.Import(@"D:\M");
        host.Import(@"d:\m", @"D:\M\A.MP4");

        Assert.Equal(2, host.ViewModel.Files.List.FileCount);
        Assert.Contains("already in the list", host.ViewModel.Files.LastImportText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Network_folder_by_ip_is_imported()
    {
        var host = ShownHost();
        host.Lister.File(@"\\10.0.10.100\share\Video\clip.mov", 4096);

        host.Import(@"\\10.0.10.100\share\Video");

        Assert.Equal([@"\\10.0.10.100\share\Video", "  clip.mov"], RowNames(host.ViewModel.Files));
        Assert.Equal("1 file - 4.00 KB", host.ViewModel.Files.StatusSummary);
    }

    [AvaloniaFact]
    public void Checking_a_folder_checks_its_files_and_updates_the_checked_total()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4", 1024).File(@"D:\M\S\b.mp4", 1024).File(@"D:\M\S\c.mp4", 2048);
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        var sub = files.Rows.Single(r => r.Name == "S");

        sub.CheckBoxValue = true;

        Assert.True(files.Rows.Single(r => r.Name == "b.mp4").IsChecked);
        Assert.Null(files.Rows.Single(r => r.Name == @"D:\M").IsChecked);
        Assert.Null(files.AllChecked);
        Assert.Equal("3 files - 4.00 KB - 2 checked - 3.00 KB", files.StatusSummary);

        files.AllChecked = true;
        Assert.All(files.Rows, r => Assert.True(r.IsChecked));

        files.AllChecked = false;
        Assert.All(files.Rows, r => Assert.False(r.IsChecked));
        Assert.Equal("3 files - 4.00 KB", files.StatusSummary);
    }

    [AvaloniaFact]
    public void Header_check_box_selects_all()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\b.mp4");
        host.Import(@"D:\M");

        Find<CheckBox>(host, "SelectAllCheck").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, host.ViewModel.Files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void Folders_collapse_and_expand_with_the_arrow_and_the_keyboard()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\S\b.mp4").File(@"D:\M\a.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        var sub = files.Rows.Single(r => r.Name == "S");

        files.ToggleExpandedCommand.Execute(sub);
        Assert.Equal([@"D:\M", "  S", "  a.mp4"], RowNames(files));

        var list = Find<ListBox>(host, "FileList");
        files.SelectedRow = files.Rows.Single(r => r.Name == "S");
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(1)!.Focus();
        host.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([@"D:\M", "  S", "    b.mp4", "  a.mp4"], RowNames(files));

        host.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, files.Rows.Count);

        host.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void Flagged_names_show_the_icon_counter_and_filter()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\ok.mp4").File(@"D:\M\my clip&.mp4").File(@"D:\M\S\caf" + "\u00E9.wav");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;

        var flagged = files.Rows.Single(r => r.Name == "my clip&.mp4");
        Assert.True(flagged.HasAlerts);
        Assert.Contains("contains a space (position 3)", flagged.AlertTip, StringComparison.Ordinal);
        Assert.Contains("symbol not allowed: & (position 8)", flagged.AlertTip, StringComparison.Ordinal);
        Assert.Equal([("my", false), (" ", true), ("clip", false), ("&", true), (".mp4", false)], flagged.NameRuns.Select(r => (r.Text, r.IsFlagged)));
        Assert.False(files.Rows.Single(r => r.Name == "ok.mp4").HasAlerts);
        Assert.Equal("2 files with name alerts", Find<TextBlock>(host, "AlertCounterText").Text);

        Find<Avalonia.Controls.Primitives.ToggleButton>(host, "OnlyAlertsToggle").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([@"D:\M", "  S", "    caf\u00E9.wav", "  my clip&.mp4"], RowNames(files));
    }

    [AvaloniaFact]
    public void Name_alert_buttons_are_in_their_own_row_under_the_toolbar_and_file_folders_switch_is_left_of_name_alerts()
    {
        var host = ShownHost();
        double Y(Control c) => c.TranslatePoint(default, host.Window)!.Value.Y;
        var bar = Find<Border>(host, "NameAlertsBar");

        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(Y(bar) >= Y(Find<ComboBox>(host, "ListViewCombo")), "the row is below the toolbar");
        Assert.Contains(Find<Avalonia.Controls.Primitives.ToggleButton>(host, "OnlyAlertsToggle"), bar.GetVisualDescendants());
        Assert.Contains(Find<Button>(host, "FixNamesButton"), bar.GetVisualDescendants());
    }

    [AvaloniaFact]
    public void Only_alerts_with_no_alert_in_the_list_says_the_names_are_fine_and_offers_all_files()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.png").File(@"D:\M\b.png");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;

        files.ShowOnlyAlerts = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<StackPanel>(host, "NoNameAlertsHint").IsEffectivelyVisible);
        Assert.False(Find<StackPanel>(host, "NoMatchesHint").IsEffectivelyVisible);
        Assert.Equal("No name alerts: all file names are fine", Find<TextBlock>(host, "NoNameAlertsTitle").Text);
        Assert.Equal("2 file names checked: nothing to fix.", Find<TextBlock>(host, "NoNameAlertsDetail").Text);

        Find<Button>(host, "ShowAllFilesButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(files.ShowOnlyAlerts);
        Assert.False(Find<StackPanel>(host, "NoNameAlertsHint").IsEffectivelyVisible);
        Assert.Equal(2, files.Rows.Count(r => r.IsFile));
    }

    [AvaloniaFact]
    public void Only_alerts_with_alerts_hidden_by_the_search_still_says_no_files_match()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a b.png").File(@"D:\M\ok.png");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;

        files.ShowOnlyAlerts = true;
        files.QuickSearchText = "ok";
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<StackPanel>(host, "NoMatchesHint").IsEffectivelyVisible);
        Assert.False(Find<StackPanel>(host, "NoNameAlertsHint").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task File_folders_only_switch_shows_the_folders_with_files_acts_on_their_own_files_and_is_saved()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\Media\Show\Day 1\a.mp4", 100).File(@"D:\Media\Show\Day 1\b.mp4", 100).File(@"D:\Media\c.mp4", 50);
        host.Import(@"D:\Media");
        var files = host.ViewModel.Files;
        Assert.Contains(files.Rows, r => r.Name == "Show"); // the tree by default

        Find<ComboBox>(host, "ListViewCombo").SelectedItem = FilesPageViewModel.ListViewChoices[1];
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Media", "c.mp4", "Day 1", "a.mp4", "b.mp4"], files.Rows.Select(r => r.Name));
        var day = files.Rows.Single(r => r.Name == "Day 1");
        var media = files.Rows.Single(r => r.Name == "Media");
        Assert.Equal(@"D:\Media", media.FullPath); // the tooltip keeps the whole path
        Assert.Equal("50 bytes", media.SizeText); // own files only, not the Day 1 files

        media.CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, files.List.CheckedCount);
        Assert.Equal(false, day.IsChecked);

        files.Rows.Single(r => r.Name == "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(day.IsChecked);
        Assert.Equal("1/2", day.CheckCountText);

        await host.Settings.FlushAsync();
        Assert.Equal(SeekAndDecode.Core.Listing.ListViewMode.FileFolders, host.Settings.Current.Ui.ListView);

        Find<ComboBox>(host, "ListViewCombo").SelectedItem = FilesPageViewModel.ListViewChoices[0];
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "Show");
        Assert.Equal(2, files.List.CheckedCount); // the checks stay
    }

    [AvaloniaFact]
    public void The_theme_line_runs_under_the_last_open_row_with_dashed_lines_between_the_rows()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a b.mp4").File(@"D:\M\ok.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        bool Shown(string name) => Find<Control>(host, name).IsEffectivelyVisible;
        double Top(string name) => Find<Control>(host, name).TranslatePoint(default, host.Window)!.Value.Y;
        var line = Find<Border>(host, "BandBottomLine");
        Assert.Equal(2, line.Bounds.Height);
        Assert.Same(host.Window.FindResource("SadAccentBrush"), line.Background);

        // Toolbar and Name alerts open by default: a dashed line between them, the theme line under the last one, a grey line under the top bar
        Assert.True(Shown("AlertsBandDash"));
        Assert.True(Top("BandBottomLine") >= Top("NameAlertsBar") + Find<Control>(host, "NameAlertsBar").Bounds.Height - 0.5);
        Assert.True(Top("BandBottomLine") < Top("ColumnHeaderBar"));
        Assert.Equal(new Thickness(0, 0, 0, 1), Find<Border>(host, "FilesTopBar").BorderThickness);

        files.ShowWatchPanel = true;
        files.ToggleFilterPanelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Shown("WatchBandDash"));
        Assert.True(Shown("FilterBandDash"));
        Assert.True(Top("BandBottomLine") > Top("FilterBar"));
        Assert.Equal("Filter", Find<TextBlock>(host, "FilterPanelTitle").Text);

        // Closing the Toolbar row closes Name alerts with it (requests 9): the alerts stay on, the "only alerts" filter goes off
        files.ShowOnlyAlerts = true;
        files.ShowFunctionsToolbar = false;
        files.ShowWatchPanel = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Shown("NameAlertsBar"));
        Assert.True(files.AlertsEnabled);
        Assert.False(files.ShowOnlyAlerts);
        Assert.Contains(files.Rows, r => r.HasAlerts);
        Assert.False(Shown("AlertsBandDash"));
        Assert.False(Shown("WatchBandDash"));
        Assert.False(Shown("FilterBandDash")); // the filter is now the first row
        Assert.True(files.AnyBandOpen);

        // Nothing open: the theme line right under the top bar, no grey line
        files.ToggleFilterPanelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(files.AnyBandOpen);
        Assert.Equal(default, Find<Border>(host, "FilesTopBar").BorderThickness);
        var topBar = Find<Border>(host, "FilesTopBar");
        Assert.Equal(Top("FilesTopBar") + topBar.Bounds.Height, Top("BandBottomLine"), 0.5);

        // Opening the Toolbar again brings Name alerts back
        files.ShowFunctionsToolbar = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Shown("NameAlertsBar"));
    }

    [AvaloniaFact]
    public async Task Name_alerts_switch_turns_the_alerts_off_and_on_and_is_saved()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a b.mp4").File(@"D:\M\ok.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        files.ShowOnlyAlerts = true;
        // A button of the Toolbar row, pressed while on (requests 7; it was in the sidebar)
        var alertsButton = Find<Avalonia.Controls.Primitives.ToggleButton>(host, "NameAlertsToggle");
        Assert.True(alertsButton.IsChecked);
        Assert.True(alertsButton.IsEffectivelyVisible);
        Assert.Contains(Find<Border>(host, "FunctionsToolbar"), alertsButton.GetVisualAncestors());
        var filter = Find<Avalonia.Controls.Primitives.ToggleButton>(host, "OnlyAlertsToggle");
        Assert.True(filter.IsEffectivelyVisible);

        // Top bar: Toolbar and Watch folders, then a divider and the view of the list (requests 7; Rename went into the Toolbar row, requests 9)
        var rename = Find<Button>(host, "RenameButton");
        var divider = Find<Border>(host, "ToolbarDivider");
        Assert.Equal("Rename", Avalonia.Automation.AutomationProperties.GetName(rename)); // icon only (decision M6-7)
        double Left(Control c) => c.TranslatePoint(default, host.Window)!.Value.X;
        double[] order =
        [
            Left(Find<Avalonia.Controls.Primitives.ToggleButton>(host, "FunctionsToolbarToggle")),
            Left(Find<Avalonia.Controls.Primitives.ToggleButton>(host, "WatchPanelToggle")), Left(divider), Left(Find<ComboBox>(host, "ListViewCombo")),
        ];
        Assert.Equal(order.Order(), order);

        // The Toolbar row (requests 9): its title, Rename, Name alerts, Versioning | Convert, Copy to, Move to | Compare frames, Analyse selected,
        // Remove from list, Export list; no Open in player
        var row = Find<Border>(host, "FunctionsToolbar");
        Assert.Contains(row, rename.GetVisualAncestors());
        string[] names =
        [
            "FunctionsToolbarTitle", "RenameButton", "NameAlertsToggle", "VersioningButton", "ToolbarDividerNames", "ConvertCheckedButton", "CopyCheckedButton",
            "MoveCheckedButton", "ToolbarDividerFiles", "CompareCheckedButton", "AnalyseSelectedButton", "RemoveCheckedButton", "ExportListButton",
        ];
        Assert.Equal(names, row.GetVisualDescendants().OfType<Control>().Where(c => c.Name is not null && names.Contains(c.Name)).Select(c => c.Name!));
        Assert.Equal("Toolbar", Find<TextBlock>(host, "FunctionsToolbarTitle").Text);
        Assert.DoesNotContain(row.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Open in player");
        double[] rowOrder = [.. names.Select(n => Left(row.GetVisualDescendants().OfType<Control>().First(c => c.Name == n)))];
        Assert.Equal(rowOrder.Order(), rowOrder);

        Click(host, alertsButton);
        Dispatcher.UIThread.RunJobs();

        Assert.False(host.Settings.Current.FilenameAlerts.Enabled);
        Assert.False(alertsButton.IsChecked);
        Assert.False(files.ShowOnlyAlerts);
        Assert.False(filter.IsEffectivelyVisible); // the filter is shown only while name alerts are on (its row closes, user 2026-11-05)
        Assert.False(Find<Border>(host, "NameAlertsBar").IsVisible);
        Assert.DoesNotContain(files.Rows, r => r.HasAlerts);
        Assert.False(files.HasAlertFiles);
        await host.Settings.FlushAsync();
        Assert.Contains("\"enabled\": false", host.FileSystem.Read(TestHost.Location.SettingsFile)!, StringComparison.OrdinalIgnoreCase);

        alertsButton.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(host.Settings.Current.FilenameAlerts.Enabled);
        Assert.True(files.Rows.Single(r => r.Name == "a b.mp4").HasAlerts);
        Assert.Equal("1 file with name alerts", Find<TextBlock>(host, "AlertCounterText").Text);
        Assert.True(filter.IsVisible);
    }

    private static void Click(TestHost host, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(center, MouseButton.Left);
        host.Window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickCheckBox(TestHost host, FileRowViewModel row, RawInputModifiers modifiers)
    {
        var list = Find<ListBox>(host, "FileList");
        var files = host.ViewModel.Files;
        var container = list.ContainerFromIndex(files.Rows.IndexOf(row)) ?? throw new InvalidOperationException("row not realised");
        var box = container.GetVisualDescendants().OfType<CheckBox>().First();
        var centre = box.TranslatePoint(new Avalonia.Point(box.Bounds.Width / 2, box.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(centre, MouseButton.Left, modifiers);
        host.Window.MouseUp(centre, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static FileRowViewModel Row(FilesPageViewModel files, string name) => files.Rows.Single(r => r.Name == name);

    private static TestHost FlatFolder(int count)
    {
        var host = ShownHost();
        for (var i = 1; i <= count; i++)
        {
            host.Lister.File($@"D:\M\f{i}.mp4");
        }

        host.Import(@"D:\M");
        return host;
    }

    private static string[] CheckedNames(TestHost host) =>
        [.. host.ViewModel.Files.Rows.Where(r => r.IsFile && r.IsChecked == true).Select(r => r.Name)];

    [AvaloniaFact]
    public void Shift_click_on_a_check_box_checks_every_row_from_the_last_clicked_one()
    {
        var host = FlatFolder(6);
        var files = host.ViewModel.Files;

        ClickCheckBox(host, Row(files, "f2.mp4"), RawInputModifiers.None);
        ClickCheckBox(host, Row(files, "f5.mp4"), RawInputModifiers.Shift);

        Assert.Equal(["f2.mp4", "f3.mp4", "f4.mp4", "f5.mp4"], CheckedNames(host));
        Assert.Equal(4, files.List.CheckedCount);

        // The anchor stays on f2: a second Shift+click moves the end of the range, like Explorer; unchecking works the same way
        ClickCheckBox(host, Row(files, "f1.mp4"), RawInputModifiers.Shift);
        Assert.Equal(["f1.mp4", "f2.mp4", "f3.mp4", "f4.mp4", "f5.mp4"], CheckedNames(host));

        // A plain click moves the anchor (f4, now unchecked); Shift+click on a checked row unchecks the whole range
        ClickCheckBox(host, Row(files, "f4.mp4"), RawInputModifiers.None);
        ClickCheckBox(host, Row(files, "f2.mp4"), RawInputModifiers.Shift);
        Assert.Equal(["f1.mp4", "f5.mp4"], CheckedNames(host));
    }

    [AvaloniaFact]
    public void A_click_without_shift_checks_only_its_own_row()
    {
        var host = FlatFolder(4);
        var files = host.ViewModel.Files;

        ClickCheckBox(host, Row(files, "f1.mp4"), RawInputModifiers.None);
        ClickCheckBox(host, Row(files, "f3.mp4"), RawInputModifiers.None);

        Assert.Equal(["f1.mp4", "f3.mp4"], CheckedNames(host));
    }

    [AvaloniaFact]
    public void Shift_space_checks_the_range_from_the_last_toggled_row_to_the_selected_one()
    {
        var host = FlatFolder(5);
        var files = host.ViewModel.Files;
        var list = Find<ListBox>(host, "FileList");
        files.SelectedRow = Row(files, "f1.mp4");
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(files.Rows.IndexOf(files.SelectedRow!))!.Focus();
        host.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);

        files.SelectedRow = Row(files, "f4.mp4");
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(files.Rows.IndexOf(files.SelectedRow!))!.Focus();
        host.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["f1.mp4", "f2.mp4", "f3.mp4", "f4.mp4"], CheckedNames(host));
    }

    [AvaloniaFact]
    public void A_range_checks_collapsed_folders_whole_but_stops_inside_an_expanded_folder()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\Closed\c1.mp4").File(@"D:\M\Closed\c2.mp4")
            .File(@"D:\M\Open\o1.mp4").File(@"D:\M\Open\o2.mp4").File(@"D:\M\Open\o3.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        files.ToggleExpandedCommand.Execute(Row(files, "Closed"));
        Dispatcher.UIThread.RunJobs();
        Assert.False(Row(files, "Closed").IsExpanded);
        Assert.True(Row(files, "Open").IsExpanded);

        ClickCheckBox(host, Row(files, "Closed"), RawInputModifiers.None);
        ClickCheckBox(host, Row(files, "Closed"), RawInputModifiers.None); // unchecked again, anchor on "Closed"
        ClickCheckBox(host, Row(files, "o1.mp4"), RawInputModifiers.Shift);

        // "Closed" (collapsed) counts whole, "Open" is expanded: only its visible rows in the range count (o1, not o2 and o3)
        Assert.Equal(3, files.List.CheckedCount);
        Assert.Equal(["o1.mp4"], CheckedNames(host).Where(n => n.StartsWith('o')).ToArray());
    }

    private static void FocusFirstRow(TestHost host)
    {
        var files = host.ViewModel.Files;
        files.SelectedRow = files.Rows[0];
        Dispatcher.UIThread.RunJobs();
        Find<ListBox>(host, "FileList").ContainerFromIndex(0)!.Focus();
    }

    [AvaloniaFact]
    public void Ctrl_A_checks_all_and_Ctrl_Shift_A_unchecks_all()
    {
        var host = FlatFolder(3);
        var files = host.ViewModel.Files;
        FocusFirstRow(host);

        host.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, files.List.CheckedCount);

        host.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void Invert_checks_and_expand_or_collapse_all_from_the_commands()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\Sub\b.mp4").File(@"D:\M\Sub\c.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        ClickCheckBox(host, Row(files, "a.mp4"), RawInputModifiers.None);

        files.InvertCheckedCommand.Execute(null);
        Assert.Equal(["b.mp4", "c.mp4"], CheckedNames(host));

        files.CollapseAllCommand.Execute(null);
        Assert.DoesNotContain(files.Rows, r => r.IsFolder && r.IsExpanded);
        Assert.DoesNotContain(files.Rows, r => r.Name == "b.mp4");

        files.ExpandAllCommand.Execute(null);
        Assert.All(files.Rows.Where(r => r.IsFolder), r => Assert.True(r.IsExpanded));
        Assert.Contains(files.Rows, r => r.Name == "b.mp4");
    }

    [AvaloniaFact]
    public void The_icon_next_to_check_all_opens_or_closes_every_folder_and_stays_locked_with_the_check_boxes()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\Sub\b.mp4").File(@"D:\M\Sub\Deep\c.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        var button = Find<Button>(host, "ExpandAllButton");
        double X(Visual v) => v.TranslatePoint(default, host.Window)!.Value.X;

        // Decision R1-3: right of the check-all box, inside the locked area; the columns start after it.
        var checkAll = Find<CheckBox>(host, "SelectAllCheck");
        Assert.True(X(button) > X(checkAll));
        var lockedLeft = X((Visual)checkAll.Parent!);
        Assert.True(X(button) + button.Bounds.Width <= lockedLeft + ColumnsLayout.CheckWidth + 0.5, $"button {X(button)}+{button.Bounds.Width}, locked area {lockedLeft}+{ColumnsLayout.CheckWidth}");
        Assert.InRange(X(Find<Border>(host, "ColumnHeaderArea")) - lockedLeft, ColumnsLayout.CheckWidth - 0.5, ColumnsLayout.CheckWidth + 0.5);
        Assert.True(files.AllFoldersExpanded);
        Assert.Equal("Close all folders", button.GetValue(ToolTip.TipProperty));

        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(files.Rows, r => r.Name == "b.mp4");
        Assert.False(files.AllFoldersExpanded);
        Assert.Equal("Open all folders", button.GetValue(ToolTip.TipProperty));

        // One folder open again is not "all": the icon opens everything.
        files.Rows.Single(r => r.Name == @"D:\M").ToggleExpanded();
        Dispatcher.UIThread.RunJobs();
        Assert.False(files.AllFoldersExpanded);
        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "c.mp4");
        Assert.True(files.AllFoldersExpanded);

        // The row check boxes stay under the check-all box.
        var rowCheck = host.Window.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "RowCheck");
        Assert.InRange(X(rowCheck) - X(checkAll), -0.5, 0.5);
    }

    [AvaloniaFact]
    public void Scrolled_to_the_end_the_last_file_stays_above_the_bottom_of_the_list()
    {
        var host = ShownHost();
        for (var i = 0; i < 80; i++)
        {
            host.Lister.File($@"D:\M\clip {i:00}.mp4");
        }

        host.Import(@"D:\M");
        var files = host.ViewModel.Files;
        var list = Find<ListBox>(host, "FileList");
        list.GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        // Decision R1-1: room under the last file for the sideways scroll bar, also with the Render Queue open.
        var last = list.ContainerFromIndex(files.Rows.Count - 1)!;
        var lastBottom = last.TranslatePoint(new Point(0, last.Bounds.Height), list)!.Value.Y;
        Assert.InRange(list.Bounds.Height - lastBottom, 20, 60);
        Assert.False(list.GetVisualDescendants().OfType<ScrollViewer>().First().AllowAutoHide); // visible without moving the pointer over the list
    }

    [AvaloniaFact]
    public void Delete_asks_first_and_removes_only_the_checked_files_from_the_list()
    {
        var host = FlatFolder(4);
        var files = host.ViewModel.Files;
        ClickCheckBox(host, Row(files, "f2.mp4"), RawInputModifiers.None);
        ClickCheckBox(host, Row(files, "f3.mp4"), RawInputModifiers.None);
        FocusFirstRow(host);

        host.Window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsRemoveConfirmVisible);
        Assert.Equal("Remove the 2 checked files from the list? Nothing is deleted from disk.", files.RemoveConfirmText);
        Assert.True(Find<Button>(host, "ConfirmRemoveCheckedButton").IsEffectivelyVisible);

        // While the confirmation is open the shortcuts are off
        host.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, files.List.CheckedCount);

        files.CancelRemoveCheckedCommand.Execute(null);
        Assert.Equal(4, files.List.Files.Count());

        files.RequestRemoveCheckedCommand.Execute(null);
        files.ConfirmRemoveCheckedCommand.Execute(null);

        Assert.False(files.IsRemoveConfirmVisible);
        Assert.Equal(["f1.mp4", "f4.mp4"], files.Rows.Where(r => r.IsFile).Select(r => r.Name));
        Assert.Equal(0, files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void Delete_with_nothing_checked_does_nothing()
    {
        var host = FlatFolder(2);
        FocusFirstRow(host);

        host.Window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(host.ViewModel.Files.IsRemoveConfirmVisible);
        Assert.Equal(2, host.ViewModel.Files.List.Files.Count());
    }

    [AvaloniaFact]
    public void Edit_menu_runs_the_list_commands()
    {
        var host = FlatFolder(2);
        var menu = Find<MenuItem>(host, "EditMenu").Items.OfType<MenuItem>().Single(m => m.Name == "CheckAllMenuItem");

        Assert.Equal("Ctrl+A", menu.InputGesture?.ToString());
        menu.Command!.Execute(null);

        Assert.Equal(2, host.ViewModel.Files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void Flagged_characters_are_drawn_in_the_alert_colour()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a b.mp4");
        host.Import(@"D:\M");
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var text = host.Window.GetVisualDescendants().OfType<AlertNameText>().Single(t => t.Runs?.Count == 3);
        var runs = text.Inlines!.OfType<Avalonia.Controls.Documents.Run>().ToList();

        Assert.Equal(["a", " ", "b.mp4"], runs.Select(r => r.Text));
        Assert.Same(host.ViewModel.Files.AlertBrush, runs[1].Foreground);
        Assert.NotNull(runs[1].Background);
        Assert.NotSame(host.ViewModel.Files.AlertBrush, runs[0].Foreground);
    }

    [AvaloniaFact]
    public void Clear_asks_first_and_removes_everything_only_when_confirmed()
    {
        var host = ShownHost();
        host.Lister.File(@"D:\M\a.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;

        files.RequestClearCommand.Execute(null);
        Assert.True(files.IsClearConfirmVisible);
        Assert.Equal("Remove all 1 file from the list? Nothing is deleted from disk.", files.ClearConfirmText);
        files.CancelClearCommand.Execute(null);
        Assert.Single(files.List.Files);

        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);

        Assert.Empty(files.Rows);
        Assert.True(files.IsEmpty);
        Assert.Equal("0 files - 0 bytes", files.StatusSummary);
        Assert.Equal("", files.LastImportText);
    }

    [AvaloniaFact]
    public void Skipped_details_list_reasons()
    {
        var host = ShownHost();
        host.Lister.File(@"\\nas\share\ok.mp4").File(@"\\nas\share\doc.pdf").File(@"\\nas\share\Private\x.mp4")
            .Fail(@"\\nas\share\Private", SkipReason.AccessDenied);
        host.Import(@"\\nas\share");
        var files = host.ViewModel.Files;

        // The tooltip opens above the status bar, never over the button: the first click opens the details (user bug 2026-11-15)
        var details = Find<Button>(host, "SkippedDetailsButton");
        Assert.Equal(PlacementMode.Top, ToolTip.GetPlacement(details));
        Assert.True(ToolTip.GetVerticalOffset(details) < 0);
        Assert.All(Find<Border>(host, "StatusBar").GetVisualDescendants().OfType<Control>().Where(c => ToolTip.GetTip(c) is not null),
            c => Assert.Equal(PlacementMode.Top, ToolTip.GetPlacement(c)));
        details.Command!.Execute(null);

        Assert.True(files.IsSkippedVisible);
        Assert.Equal("Not imported (2 items)", files.SkippedDetailsTitle);
        // In columns: name, folder, reason (decision R3-1)
        Assert.Contains(files.SkippedDetails, d => d is { Name: "doc.pdf", Folder: @"\\nas\share" } && d.What.StartsWith("not a supported", StringComparison.Ordinal));
        Assert.Contains(files.SkippedDetails, d => d is { Name: "Private", Folder: @"\\nas\share" } && d.What.StartsWith("access denied", StringComparison.Ordinal));
        host.Window.UpdateLayout();
        var table = Find<FileDetailsTable>(host, "SkippedList");
        Assert.True(table.IsEffectivelyVisible);
        Assert.False(table.HasWhen);
        var cells = table.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
        var name = cells.First(t => t.Name == "NameCell" && t.Text == "doc.pdf");
        var folder = cells.First(t => t.Name == "FolderCell" && t.Text == @"\\nas\share" && ReferenceEquals(t.DataContext, name.DataContext));
        Assert.True(folder.TranslatePoint(default, host.Window)!.Value.X > name.TranslatePoint(default, host.Window)!.Value.X + 50);
        Assert.Equal("1 file found - 1 file skipped - 1 folder not readable", files.LastImportText);
    }

    [AvaloniaFact]
    public void Import_path_accepts_an_ip_share_without_leading_backslashes()
    {
        var host = ShownHost();
        host.Lister.File(@"\\10.0.10.100\share\clip.mp4");
        var files = host.ViewModel.Files;

        host.ViewModel.ImportPathCommand.Execute(null);
        Assert.True(files.IsImportPathVisible);
        files.ImportPathText = @"10.0.10.100\share";
        files.ConfirmImportPathCommand.Execute(null);
        TestHost.RunUntil(() => !files.IsImportPathVisible);
        host.WaitForImport();

        Assert.Equal(@"\\10.0.10.100\share", files.ImportPathText);
        Assert.Equal([@"\\10.0.10.100\share", "  clip.mp4"], RowNames(files));
    }

    [AvaloniaTheory]
    [InlineData("10.0.10.100", @"Add the shared folder name, e.g. \\10.0.10.100\share.")]
    [InlineData("https://example.com/a.mp4", "Only Windows paths and shared folders are supported (not web addresses).")]
    public void Import_path_shows_parse_errors(string typed, string expected)
    {
        var host = ShownHost();
        var files = host.ViewModel.Files;
        files.ShowImportPathCommand.Execute(null);

        files.ImportPathText = typed;
        files.ConfirmImportPathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(files.IsImportPathVisible);
        Assert.Equal(expected, files.ImportPathError);
        Assert.True(Find<TextBlock>(host, "ImportPathErrorText").IsVisible);
    }

    [AvaloniaFact]
    public void Import_path_to_an_unreachable_server_explains_why()
    {
        var host = ShownHost();
        host.Lister.Missing(@"\\10.0.10.100\share", SkipReason.NetworkUnavailable);
        var files = host.ViewModel.Files;
        files.ShowImportPathCommand.Execute(null);

        files.ImportPathText = @"\\10.0.10.100\share";
        files.ConfirmImportPathCommand.Execute(null);
        TestHost.RunUntil(() => !files.IsCheckingPath);

        Assert.True(files.IsImportPathVisible);
        Assert.StartsWith("Network path not reachable.", files.ImportPathError, StringComparison.Ordinal);
        Assert.Empty(files.Rows);
    }

    [AvaloniaFact]
    public void Import_path_check_can_be_cancelled_while_the_server_does_not_answer()
    {
        var host = ShownHost();
        using var gate = new ManualResetEventSlim(false);
        host.Lister.File(@"\\10.0.10.100\share\a.mp4");
        var files = host.ViewModel.Files;
        var blockingLister = new BlockingGetEntryLister(host.Lister, gate);
        var services = new SeekAndDecode.App.Services.FilesPageServices(blockingLister, host.Picker, host.Network, host.Renamer, host.Shell, host.Probes, host.AnalysisCache, host.RejectedExport, host.ExternalTools);
        var page = new FilesPageViewModel(host.Settings, services, host.Log);
        page.ShowImportPathCommand.Execute(null);
        page.ImportPathText = @"\\10.0.10.100\share";

        page.ConfirmImportPathCommand.Execute(null);
        TestHost.RunUntil(() => page.IsCheckingPath);
        page.CancelImportPathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(page.IsImportPathVisible);
        Assert.False(page.IsCheckingPath);
        gate.Set();
        Assert.Empty(files.Rows);
    }

    [AvaloniaFact]
    public void Cancel_frees_the_ui_at_once_while_a_server_does_not_answer()
    {
        var host = ShownHost();
        using var gate = new ManualResetEventSlim(false);
        host.Lister.File(@"\\10.0.10.100\share\Fast\a.mp4").File(@"\\10.0.10.100\share\Slow\b.mp4");
        host.Lister.Blocking = (@"\\10.0.10.100\share\Slow", gate);
        var files = host.ViewModel.Files;

        files.Import([@"\\10.0.10.100\share"]);
        TestHost.RunUntil(() => host.Lister.Listed.Count >= 2);
        Assert.True(files.IsScanning);
        Assert.True(Find<Button>(host, "CancelImportButton").IsEffectivelyVisible);

        Find<Button>(host, "CancelImportButton").Command!.Execute(null);
        host.WaitForImport(TimeSpan.FromSeconds(2));

        Assert.False(files.IsScanning);
        Assert.StartsWith("Import cancelled", files.LastImportText, StringComparison.Ordinal);
        gate.Set();
    }

    [AvaloniaFact]
    public void Clear_during_a_scan_discards_files_that_arrive_later()
    {
        var host = ShownHost();
        using var gate = new ManualResetEventSlim(false);
        host.Lister.File(@"D:\Slow\x.mp4");
        host.Lister.Blocking = (@"D:\Slow", gate);
        var files = host.ViewModel.Files;
        files.Import([@"D:\Slow"]);
        TestHost.RunUntil(() => host.Lister.Listed.Count >= 1);

        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);
        gate.Set();
        host.WaitForImport();
        Thread.Sleep(200);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(files.Rows);
        Assert.Equal("", files.LastImportText);
    }

    [AvaloniaFact]
    public void Ctrl_O_opens_the_file_dialog_and_imports_the_chosen_files()
    {
        var host = ShownHost();
        host.Lister.File(@"E:\Clips\one.mp4").File(@"E:\Clips\two.wav");
        host.Picker.Files = [@"E:\Clips\one.mp4", @"E:\Clips\two.wav"];

        host.Window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.Control);
        TestHost.RunUntil(() => host.Picker.FileDialogs == 1);
        host.WaitForImport();

        Assert.Equal([@"E:\Clips", "  one.mp4", "  two.wav"], RowNames(host.ViewModel.Files));
    }

    [AvaloniaFact]
    public void Import_folder_from_the_menu_command_goes_to_the_files_page()
    {
        var host = ShownHost();
        host.Lister.File(@"F:\Show\a.mp4");
        host.Picker.Folders = [@"F:\Show"];
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);

        host.ViewModel.ImportFolderCommand.Execute(null);
        TestHost.RunUntil(() => host.ViewModel.Files.Rows.Count > 0);

        Assert.Same(host.ViewModel.Files, host.ViewModel.CurrentPage);
    }

    [AvaloniaFact]
    public void Five_thousand_files_keep_the_ui_responsive()
    {
        var host = ShownHost();
        for (var i = 0; i < 5000; i++)
        {
            host.Lister.File($@"\\10.0.10.100\share\Big\Folder{i % 50}\clip {i}.mp4", 1_000_000 + i);
        }

        var files = host.ViewModel.Files;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        files.Import([@"\\10.0.10.100\share\Big"]);
        while (!files.WhenImportIdle().IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "import too slow");
        }

        Dispatcher.UIThread.RunJobs();
        Assert.Equal(5000, files.List.FileCount);
        Assert.Equal(1 + 50 + 5000, files.Rows.Count); // root + 50 folders + 5000 files
        TestContext.Current.SendDiagnosticMessage($"5,000 files: total {watch.ElapsedMilliseconds} ms, longest list update {files.LongestListUpdate.TotalMilliseconds:0} ms");
        Assert.True(files.LongestListUpdate < TimeSpan.FromMilliseconds(150), $"longest list update {files.LongestListUpdate.TotalMilliseconds:0} ms");
    }

    /// <summary>spec/70 "very large selections stay responsive": 50,000 files, list updates and a check-box click on a big folder.</summary>
    [AvaloniaFact]
    public void Fifty_thousand_files_keep_list_updates_and_check_clicks_short()
    {
        var host = ShownHost();
        for (var i = 0; i < 50_000; i++)
        {
            host.Lister.File($@"D:\Big\Folder{i % 100}\clip {i}.mp4", 1_000_000 + i);
        }

        var files = host.ViewModel.Files;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        files.Import([@"D:\Big"]);
        while (!files.WhenImportIdle().IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(120), "import too slow");
        }

        Dispatcher.UIThread.RunJobs();
        Assert.Equal(50_000, files.List.FileCount);
        var total = watch.ElapsedMilliseconds;

        var folder = files.Rows.Single(r => r.Name == "Folder7");
        var click = System.Diagnostics.Stopwatch.StartNew();
        folder.CheckBoxValue = true;
        click.Stop();
        var selectAll = System.Diagnostics.Stopwatch.StartNew();
        files.AllChecked = true;
        selectAll.Stop();

        Assert.Equal(50_000, files.List.CheckedCount);
        TestContext.Current.SendDiagnosticMessage(
            $"50,000 files: total {total} ms, longest list update {files.LongestListUpdate.TotalMilliseconds:0} ms, folder click {click.ElapsedMilliseconds} ms, select all {selectAll.ElapsedMilliseconds} ms");
        Assert.True(files.LongestListUpdate < TimeSpan.FromMilliseconds(250), $"longest list update {files.LongestListUpdate.TotalMilliseconds:0} ms");
        Assert.True(click.Elapsed < TimeSpan.FromMilliseconds(250), $"folder click {click.ElapsedMilliseconds} ms");
        Assert.True(selectAll.Elapsed < TimeSpan.FromMilliseconds(250), $"select all {selectAll.ElapsedMilliseconds} ms");
    }

    /// <summary>View "Selected" (decision R5-2): a check moves its row at once, which builds the rows again; on 50,000 files it stays short.</summary>
    [AvaloniaFact]
    public void A_check_in_the_selected_view_of_fifty_thousand_files_is_quick()
    {
        var host = ShownHost();
        for (var i = 0; i < 50_000; i++)
        {
            host.Lister.File($@"D:\Big\Folder{i % 100}\clip {i}.mp4", 1_000_000 + i);
        }

        var files = host.ViewModel.Files;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        files.Import([@"D:\Big"]);
        while (!files.WhenImportIdle().IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(120), "import too slow");
        }

        Dispatcher.UIThread.RunJobs();
        files.ListView = SeekAndDecode.Core.Listing.ListViewMode.Selected;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        var row = files.Rows[^1];
        var click = System.Diagnostics.Stopwatch.StartNew();
        row.CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        click.Stop();

        Assert.Same(row.Node, files.Rows[0].Node);
        TestContext.Current.SendDiagnosticMessage($"Selected, 50,000 files: check and move {click.ElapsedMilliseconds} ms, longest list update {files.LongestListUpdate.TotalMilliseconds:0} ms");
        Assert.True(click.Elapsed < TimeSpan.FromMilliseconds(250), $"check and move {click.ElapsedMilliseconds} ms");
    }

    /// <summary>User report 2026-11-14: on a long list, clearing the quick search rebuilt the whole list and took several seconds.</summary>
    [AvaloniaFact]
    public void Clearing_the_search_on_fifty_thousand_files_is_quick()
    {
        var host = ShownHost();
        for (var i = 0; i < 50_000; i++)
        {
            host.Lister.File($@"D:\Big\Folder{i % 100}\clip {i}.mp4", 1_000_000 + i);
        }

        var files = host.ViewModel.Files;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        files.Import([@"D:\Big"]);
        while (!files.WhenImportIdle().IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(120), "import too slow");
        }

        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        files.OpenSearch();
        var search = System.Diagnostics.Stopwatch.StartNew();
        files.QuickSearchText = "clip 4999";
        var searchVm = search.ElapsedMilliseconds;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        search.Stop();
        Assert.InRange(files.List.ScopeFileCount, 1, 20);

        var clear = System.Diagnostics.Stopwatch.StartNew();
        files.QuickSearchText = "";
        var clearVm = clear.ElapsedMilliseconds;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        clear.Stop();
        Assert.Equal(50_000, files.List.ScopeFileCount);

        TestContext.Current.SendDiagnosticMessage(
            $"search {search.ElapsedMilliseconds} ms (view model {searchVm} ms), clear {clear.ElapsedMilliseconds} ms (view model {clearVm} ms), rows {files.Rows.Count}");
        // Measured 2026-11-14: about 0.4 s in a debug build with layout; the budget leaves room for a loaded machine.
        Assert.True(clear.Elapsed < TimeSpan.FromSeconds(1.5), $"clearing the search took {clear.ElapsedMilliseconds} ms");
    }

    /// <summary>Wraps a lister and blocks GetEntry until the gate opens (a server that does not answer).</summary>
    private sealed class BlockingGetEntryLister(SeekAndDecode.Infrastructure.IO.IDirectoryLister inner, ManualResetEventSlim gate)
        : SeekAndDecode.Infrastructure.IO.IDirectoryLister
    {
        public (SeekAndDecode.Infrastructure.IO.DirEntry? Entry, SeekAndDecode.Infrastructure.IO.IoFailure? Failure) GetEntry(string path)
        {
            gate.Wait();
            return inner.GetEntry(path);
        }

        public SeekAndDecode.Infrastructure.IO.DirListing List(string directoryPath, CancellationToken cancellationToken) =>
            inner.List(directoryPath, cancellationToken);

        public string? ResolveLinkTarget(string directoryPath) => inner.ResolveLinkTarget(directoryPath);
    }
}
