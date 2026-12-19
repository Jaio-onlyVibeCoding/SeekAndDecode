using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Actions column, the "Toolbar" switch and its functions (spec/30, spec/50).</summary>
public class RowActionsTests
{
    private const string Vlc = @"C:\Program Files\VideoLAN\VLC\vlc.exe";
    private const string Player = @"C:\SeekAndDecodeTest\Data\bin\9.0.2-full-shared-1a2b3c4d\mpv.exe";

    private static string Played(string file) => $"{Player} | {string.Join(" | ", new PlayerCommand(Player, "mpv", true, default).ArgumentsFor(file))}";

    private static TestHost Sample(params string[] files)
    {
        var host = new TestHost();
        host.Window.Show();
        foreach (var file in files.Length > 0 ? files : [@"D:\M\a.mp4", @"D:\M\b.mov", @"D:\M\Sub\c, d.png"])
        {
            host.Lister.File(file, 1000);
        }

        host.Import(@"D:\M");
        host.Settle();
        return host;
    }

    private static FileRowViewModel Row(TestHost host, string name) => host.ViewModel.Files.Rows.First(r => r.Name == name);

    private static void WaitForLaunch(TestHost host)
    {
        TestHost.RunUntil(() => host.ViewModel.Files.WhenLaunchDone.IsCompleted);
        Dispatcher.UIThread.RunJobs();
    }

    private static Control RowPart(TestHost host, string rowName, string partName)
    {
        var list = host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList");
        var item = list.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.DataContext is FileRowViewModel r && r.Name == rowName);
        return item.GetVisualDescendants().OfType<Control>().First(c => c.Name == partName);
    }

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Click(TestHost host, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(center, MouseButton.Left);
        host.Window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_toolbar_button_closes_the_row_so_it_takes_no_room_and_remembers_it()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var bar = Find<Border>(host, "FunctionsToolbar");
        var list = Find<ListBox>(host, "FileList");
        Assert.True(files.ShowFunctionsToolbar);
        Assert.True(bar.IsEffectivelyVisible);
        var heightWithBar = list.Bounds.Height;
        // The Name alerts row and the dashed line above it close with it (requests 9), and so does the grey line under the top bar
        var dash = Find<Panel>(host, "AlertsBandDash");
        var alerts = Find<Border>(host, "NameAlertsBar");
        Assert.True(dash.IsEffectivelyVisible);
        Assert.True(alerts.IsEffectivelyVisible);
        var otherHeight = dash.Bounds.Height + alerts.Bounds.Height + 1;

        // Requests 7: the button is in the top bar (it was in the sidebar)
        var toggle = Find<Avalonia.Controls.Primitives.ToggleButton>(host, "FunctionsToolbarToggle");
        Click(host, toggle);
        host.Window.UpdateLayout();

        Assert.False(files.ShowFunctionsToolbar);
        Assert.False(bar.IsEffectivelyVisible);
        Assert.False(dash.IsEffectivelyVisible);
        Assert.False(alerts.IsEffectivelyVisible);
        Assert.True(files.AlertsEnabled);
        Assert.Equal(heightWithBar + bar.Bounds.Height + otherHeight, list.Bounds.Height, 0.5);
        Assert.True(host.Settings.Current.Ui.HideFunctionsToolbar);
        Assert.True(toggle.IsEffectivelyVisible);
        Assert.False(toggle.IsChecked);
    }

    [AvaloniaFact]
    public void The_actions_column_closes_to_its_convert_icon_stays_pinned_and_remembers_it()
    {
        var host = Sample();
        host.Window.Width = 900;
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var files = host.ViewModel.Files;
        var list = Find<ListBox>(host, "FileList");
        var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.False(files.ActionsCollapsed);
        Assert.True(RowPart(host, "a.mp4", "ExplorerAction").IsEffectivelyVisible);
        var widthOpen = scroller.Extent.Width;

        Click(host, Find<Button>(host, "ActionsToggleButton"));
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        Assert.True(files.ActionsCollapsed);
        Assert.True(host.Settings.Current.Ui.CollapseActions);
        Assert.False(Find<TextBlock>(host, "ActionsTitle").IsEffectivelyVisible);
        foreach (var part in new[] { "ExplorerAction", "MediaInfoAction", "PlayerAction", "InspectFramesAction" })
        {
            Assert.False(RowPart(host, "a.mp4", part).IsEffectivelyVisible, part);
        }

        var convert = RowPart(host, "a.mp4", "ConvertAction");
        Assert.True(convert.IsEffectivelyVisible);
        Assert.DoesNotContain("lit", convert.Classes); // nothing is in the Render Queue before M5
        var actions = RowPart(host, "a.mp4", "RowActions");
        Assert.Equal(FilesPageViewModel.ActionsClosedWidth + FilesPageViewModel.ActionsGutterWidth, actions.Bounds.Width, 0.5);
        Assert.Equal(scroller.Viewport.Width - files.ActionsReservedWidth, actions.TranslatePoint(default, list)!.Value.X, 0.5);
        Assert.Equal(widthOpen - (FilesPageViewModel.ActionsOpenWidth - FilesPageViewModel.ActionsClosedWidth), scroller.Extent.Width, 0.5);

        Click(host, Find<Button>(host, "ActionsToggleButton"));
        host.Window.UpdateLayout();
        Assert.False(files.ActionsCollapsed);
        Assert.False(host.Settings.Current.Ui.CollapseActions);
        Assert.True(RowPart(host, "a.mp4", "ExplorerAction").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void A_saved_closed_actions_column_opens_closed_and_a_missing_key_opens_it()
    {
        Assert.False(SettingsCodec.Decode("""{ "version": 1 }""").Settings!.Ui.CollapseActions);

        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { CollapseActions = true } });
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.True(host.ViewModel.Files.ActionsCollapsed);
    }

    [AvaloniaFact]
    public void A_settings_file_without_the_key_opens_the_toolbar_and_a_saved_hide_keeps_it_closed()
    {
        var decoded = SettingsCodec.Decode("""{ "version": 1 }""");
        Assert.False(decoded.Settings!.Ui.HideFunctionsToolbar);
        Assert.Equal(new PlayerSettings(), decoded.Settings.Players);

        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { HideFunctionsToolbar = true } });
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.False(host.ViewModel.Files.ShowFunctionsToolbar);
        Assert.False(Find<Border>(host, "FunctionsToolbar").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void A_file_row_has_the_four_icons_and_each_one_opens_that_file()
    {
        var host = Sample();

        Click(host, RowPart(host, "a.mp4", "ExplorerAction"));
        WaitForLaunch(host);
        Click(host, RowPart(host, "a.mp4", "MediaInfoAction"));
        WaitForLaunch(host);
        Click(host, RowPart(host, "b.mov", "PlayerAction"));
        WaitForLaunch(host);

        Assert.Equal(
            [
                @"select D:\M\a.mp4",
                $@"{FakeToolDetector.MediaInfo} | D:\M\a.mp4",
                Played(@"D:\M\b.mov"),
            ],
            host.Shell.Launches);
        Assert.True(RowPart(host, "a.mp4", "ConvertAction").IsEnabled);
        Assert.Equal(FilesPageViewModel.ConvertRowTip, ToolTip.GetTip(RowPart(host, "a.mp4", "ConvertAction")));
    }

    [AvaloniaFact]
    public void A_folder_row_opens_the_folder_and_has_no_other_icon()
    {
        var host = Sample();

        Assert.False(RowPart(host, "Sub", "PlayerAction").IsVisible);
        Assert.False(RowPart(host, "Sub", "MediaInfoAction").IsVisible);
        Assert.False(RowPart(host, "Sub", "ConvertAction").IsVisible);
        Click(host, RowPart(host, "Sub", "ExplorerAction"));
        WaitForLaunch(host);

        Assert.Equal([@"folder D:\M\Sub"], host.Shell.Launches);
    }

    [AvaloniaFact]
    public void Clicking_an_icon_does_not_rename_or_check_the_row()
    {
        var host = Sample();
        var row = Row(host, "a.mp4");
        var center = RowPart(host, "a.mp4", "PlayerAction").TranslatePoint(new Point(13, 12), host.Window)!.Value;

        host.Window.MouseDown(center, MouseButton.Left);
        host.Window.MouseUp(center, MouseButton.Left);
        host.Window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        host.Window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        WaitForLaunch(host);

        Assert.False(row.IsEditing);
        Assert.False(row.IsChecked);
    }

    [AvaloniaFact]
    public void The_icons_stay_at_the_right_edge_and_the_last_column_can_be_reached()
    {
        var host = Sample();
        host.Window.Width = 900;
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var list = Find<ListBox>(host, "FileList");
        var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        var actions = RowPart(host, "a.mp4", "RowActions");
        double Left() => actions.TranslatePoint(default, list)!.Value.X;
        var expected = scroller.Viewport.Width - host.ViewModel.Files.ActionsReservedWidth;
        Assert.True(scroller.Extent.Width > scroller.Viewport.Width, "the columns must be wider than the window for this test");
        Assert.Equal(expected, Left(), 0.5);

        scroller.Offset = new Vector(150, 0);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Assert.Equal(expected, Left(), 0.5);

        scroller.Offset = new Vector(scroller.Extent.Width, 0);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Assert.Equal(expected, Left(), 0.5);

        // At the end of the scrolling, the end of the last column is left of the icons
        var cells = list.GetVisualDescendants().OfType<RowCellsPanel>().First();
        var endOfCells = cells.TranslatePoint(new Point(cells.Bounds.Width, 0), list)!.Value.X;
        Assert.True(endOfCells <= Left() + 0.5, $"last column ends at {endOfCells}, icons start at {Left()}");

        // A click lands on the icon where it is drawn
        Click(host, RowPart(host, "a.mp4", "PlayerAction"));
        WaitForLaunch(host);
        Assert.Single(host.Shell.Launches);
    }

    /// <summary>
    /// User report 2026-11-15 (batch 2): with a few files and no vertical scroll bar the title "Actions" sat left of the icons, as the title
    /// always kept room for the scroll bar. The white lines of the title and of the rows must be one line, with and without the bar.
    /// </summary>
    [AvaloniaFact]
    public void The_Actions_title_is_above_the_icons_with_and_without_a_vertical_scroll_bar()
    {
        var host = Sample();
        var list = Find<ListBox>(host, "FileList");
        var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        var title = Find<Border>(host, "ActionsHeader");
        double TitleLeft() => title.TranslatePoint(default, host.Window)!.Value.X;
        double IconsLeft(string row) => RowPart(host, row, "RowActions").TranslatePoint(default, host.Window)!.Value.X;
        double TitleRight() => title.TranslatePoint(new Point(title.Bounds.Width, 0), host.Window)!.Value.X;
        double IconsRight(string row) => RowPart(host, row, "RowActions") is var icons ? icons.TranslatePoint(new Point(icons.Bounds.Width, 0), host.Window)!.Value.X : 0;
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        Assert.True(scroller.Extent.Height <= scroller.Viewport.Height, "three files must not need the vertical scroll bar");
        Assert.Equal(IconsLeft("a.mp4"), TitleLeft(), 0.5);
        Assert.Equal(IconsRight("a.mp4"), TitleRight(), 0.5);

        // Enough files for the bar: the title moves left with the icons
        for (var i = 0; i < 80; i++)
        {
            host.Lister.File($@"D:\M\More\clip {i}.mp4", 1000);
        }

        host.Import(@"D:\M\More");
        host.Settle();
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        Assert.True(scroller.Extent.Height > scroller.Viewport.Height, "83 files must need the vertical scroll bar");
        Assert.Equal(IconsLeft("clip 0.mp4"), TitleLeft(), 0.5);
        Assert.Equal(IconsRight("clip 0.mp4"), TitleRight(), 0.5);
        Assert.True(scroller.Bounds.Width - scroller.Viewport.Width > 0, "the bar takes room");
    }

    [AvaloniaFact]
    public void The_icons_follow_a_narrower_window()
    {
        var host = Sample();
        var list = Find<ListBox>(host, "FileList");
        var actions = RowPart(host, "a.mp4", "RowActions");

        host.Window.Width = 1000;
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.Equal(scroller.Viewport.Width - host.ViewModel.Files.ActionsReservedWidth, actions.TranslatePoint(default, list)!.Value.X, 0.5);
    }

    [AvaloniaFact]
    public void A_missing_player_is_grey_says_why_and_comes_back_when_it_is_found()
    {
        var host = Sample();

        host.Settings.Update(s => s with { Players = new PlayerSettings { DefaultPlayerPath = Vlc } });
        Dispatcher.UIThread.RunJobs();

        var row = Row(host, "a.mp4");
        Assert.False(row.CanOpenInPlayer);
        Assert.Equal($"Player not found: {Vlc}", row.PlayerTip);
        Assert.False(RowPart(host, "a.mp4", "PlayerAction").IsEnabled);
        Assert.Equal($"Player not found: {Vlc}", ToolTip.GetTip(RowPart(host, "a.mp4", "PlayerAction")));
        Assert.Empty(host.Shell.Launches);

        host.Detector.Programs.Add(Vlc);
        _ = host.ExternalTools.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(row.CanOpenInPlayer);
        Assert.Equal("Open in vlc", row.PlayerTip);
    }

    [AvaloniaFact]
    public void Without_MediaInfo_on_this_PC_the_bundled_one_opens_the_file()
    {
        var host = new TestHost();
        host.Detector.FoundMediaInfo = null;
        _ = host.ExternalTools.RefreshAsync();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 1000);
        host.Import(@"D:\M");
        host.Settle();

        Assert.True(RowPart(host, "a.mp4", "MediaInfoAction").IsEnabled);
        Assert.Equal("Open in MediaInfo", ToolTip.GetTip(RowPart(host, "a.mp4", "MediaInfoAction")));
        Assert.Equal(TestHost.ReadyTools.Paths!.MediaInfo, host.ExternalTools.Current.Available.MediaInfoPath);
        Assert.Equal("The bundled MediaInfo is used.", host.ViewModel.Settings.Players.MediaInfoStatus);
    }

    [AvaloniaFact]
    public void A_package_without_MediaInfo_leaves_the_icon_grey_and_says_why()
    {
        var host = new TestHost(TestHost.ReadyTools with { Report = TestHost.ReadyTools.Report! with { MediaInfoPresent = false } });
        host.Detector.FoundMediaInfo = null;
        _ = host.ExternalTools.RefreshAsync();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 1000);
        host.Import(@"D:\M");
        host.Settle();

        Assert.False(RowPart(host, "a.mp4", "MediaInfoAction").IsEnabled);
        Assert.Equal("MediaInfo is not available: see Diagnostics", ToolTip.GetTip(RowPart(host, "a.mp4", "MediaInfoAction")));
    }

    [AvaloniaFact]
    public void While_the_tools_are_prepared_the_bundled_MediaInfo_is_not_offered()
    {
        var host = new TestHost(new SeekAndDecode.App.Services.ToolsState(SeekAndDecode.App.Services.ToolsPhase.Preparing, null, null));
        host.Detector.FoundMediaInfo = null;
        _ = host.ExternalTools.RefreshAsync();
        host.Settle();

        Assert.Null(host.ExternalTools.Current.Available.MediaInfoPath);
        Assert.True(host.ExternalTools.Current.Available.ToolsPreparing);
    }

    [AvaloniaFact]
    public void The_installed_MediaInfo_comes_before_the_bundled_one_and_a_path_set_that_is_gone_stays_an_error()
    {
        var host = new TestHost();
        host.Settle();
        Assert.Equal(FakeToolDetector.MediaInfo, host.ExternalTools.Current.Available.MediaInfoPath);
        Assert.False(host.ExternalTools.Current.Available.IsBundledMediaInfo);

        host.Settings.Update(s => s with { Players = new PlayerSettings { MediaInfoPath = @"C:\gone\MediaInfo.exe" } });
        host.Settle();

        Assert.Null(host.ExternalTools.Current.Available.MediaInfoPath);
        Assert.Equal(@"MediaInfo not found: C:\gone\MediaInfo.exe", ExternalActions.MediaInfo(host.ExternalTools.Current.Players, host.ExternalTools.Current.Available).Tip);
    }

    [AvaloniaFact]
    public void A_file_gone_from_the_disk_gives_a_message_not_a_crash()
    {
        var host = Sample();
        host.Shell.NextResult = LaunchResult.NotFound;

        host.ViewModel.Files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);

        Assert.Contains("not there any more", host.ViewModel.Files.Notice.Text, StringComparison.Ordinal);
        Assert.Equal(NoticeKind.Warning, host.ViewModel.Files.Notice.Kind);
    }

    [AvaloniaFact]
    public void A_program_that_does_not_start_gives_an_error_and_is_looked_for_again()
    {
        var host = Sample();
        host.Settings.Update(s => s with { Players = new PlayerSettings { DefaultPlayerPath = Vlc } });
        host.Detector.Programs.Add(Vlc);
        _ = host.ExternalTools.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        var row = Row(host, "a.mp4");
        Assert.True(row.CanOpenInPlayer);

        host.Shell.NextResult = LaunchResult.Failed;
        host.Detector.Programs.Clear();
        host.ViewModel.Files.OpenRowInPlayerCommand.Execute(row);
        WaitForLaunch(host);

        Assert.Equal(NoticeKind.Error, host.ViewModel.Files.Notice.Kind);
        Assert.False(row.CanOpenInPlayer);
    }

    [AvaloniaFact]
    public void A_launch_that_waits_on_a_slow_share_leaves_the_UI_free_and_shows_what_is_running()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var indicatorDelay = FilesPageViewModel.OpeningIndicatorDelay;
        FilesPageViewModel.OpeningIndicatorDelay = TimeSpan.FromMilliseconds(1);
        using var gate = new ManualResetEventSlim();
        host.Shell.LaunchGate = gate;
        try
        {
            files.ShowRowInExplorerCommand.Execute(Row(host, "a.mp4"));

            TestHost.RunUntil(() => files.IsOpeningExternal);
            Assert.Contains("a.mp4", files.OpeningExternalText, StringComparison.Ordinal);
            Assert.True(Find<StackPanel>(host, "OpeningExternalBusy").IsVisible);

            gate.Set();
            WaitForLaunch(host);
            Assert.False(files.IsOpeningExternal);
        }
        finally
        {
            gate.Set();
            FilesPageViewModel.OpeningIndicatorDelay = indicatorDelay;
        }
    }

    [AvaloniaFact]
    public void The_checked_files_open_with_one_window_each()
    {
        // No button any more (requests 9): the function stays for the checked files, as the row and its menu open one file
        var host = Sample();
        var files = host.ViewModel.Files;
        Assert.False(files.CanOpenCheckedInPlayer);
        Assert.Equal(ExternalActions.NoCheckedFilesTip, files.OpenCheckedTip);
        Assert.Equal("", files.OpenCheckedMessage);

        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "b.mov").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.CanOpenCheckedInPlayer);
        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        WaitForLaunch(host);

        Assert.Equal(
            [Played(@"D:\M\a.mp4"), Played(@"D:\M\b.mov")],
            host.Shell.Launches.Order());
    }

    [AvaloniaFact]
    public void Different_players_cannot_open_together_and_say_why()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Detector.Programs.Add(Vlc);
        host.Settings.Update(s => s with { Players = new PlayerSettings { Overrides = new EquatableArray<PlayerOverride>([new PlayerOverride("mov", Vlc)]) } });
        Dispatcher.UIThread.RunJobs();

        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "b.mov").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();

        Assert.False(files.CanOpenCheckedInPlayer);
        Assert.Equal(ExternalActions.DifferentPlayersTip, files.OpenCheckedMessage);
    }

    [AvaloniaFact]
    public void Checked_files_hidden_by_the_filter_are_not_opened()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "b.mov").CheckBoxValue = true;

        files.OpenSearch();
        files.QuickSearchText = "a.mp4";
        Dispatcher.UIThread.RunJobs();
        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        WaitForLaunch(host);

        Assert.Equal([Played(@"D:\M\a.mp4")], host.Shell.Launches);
    }

    [AvaloniaFact]
    public void Five_files_open_at_once_and_six_ask_first()
    {
        var host = Sample(Enumerable.Range(1, 6).Select(i => $@"D:\M\f{i}.mp4").ToArray());
        var files = host.ViewModel.Files;
        foreach (var i in Enumerable.Range(1, 5))
        {
            Row(host, $"f{i}.mp4").CheckBoxValue = true;
        }

        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        WaitForLaunch(host);
        Assert.False(files.IsOpenManyConfirmVisible);
        Assert.Equal(5, host.Shell.Launches.Count);
        host.Shell.Launches.Clear();
        host.Shell.OpenPlayerWindows = 0; // The user closed them

        Row(host, "f6.mp4").CheckBoxValue = true;
        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsOpenManyConfirmVisible);
        Assert.Contains("Open 6 files in mpv", files.OpenManyConfirmText, StringComparison.Ordinal);
        Assert.True(files.IsAnyDialogOpen);
        Assert.Empty(host.Shell.Launches);

        files.CancelOpenManyCommand.Execute(null);
        Assert.False(files.IsOpenManyConfirmVisible);
        Assert.Empty(host.Shell.Launches);

        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        files.ConfirmOpenManyCommand.Execute(null);
        WaitForLaunch(host);
        Assert.Equal(6, host.Shell.Launches.Count);
    }

    [AvaloniaFact]
    public void The_buttons_of_the_bundled_player_go_by_the_list_as_it_is_shown_now()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\b.mov", @"D:\M\c.mp4");
        var files = host.ViewModel.Files;
        files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);
        var list = host.Shell.LastPlayerList!;

        PlayerListStep Ask(string current, bool forward)
        {
            var answer = list(current, forward);
            TestHost.RunUntil(() => answer.IsCompleted);
            return answer.Result;
        }

        Assert.Equal(@"D:\M\b.mov", Ask(@"D:\M\a.mp4", forward: true).File);
        Assert.Equal(@"D:\M\a.mp4", Ask(@"D:\M\b.mov", forward: false).File);
        Assert.Equal("Last file in the list", Ask(@"D:\M\c.mp4", forward: true).Message);

        files.QuickSearchText = "c.mp4";
        TestHost.RunUntil(() => files.Rows.Count(r => r.IsFile) == 1);
        host.Settle();

        Assert.Equal("This file is not in the list", Ask(@"D:\M\a.mp4", forward: true).Message);
        Assert.Equal("Last file in the list", Ask(@"D:\M\c.mp4", forward: true).Message);
    }

    /// <summary>spec/50 (user 2026-12-07): audio and video files get the picture for audio files, an image never; also the files the buttons of the window load.</summary>
    [AvaloniaFact]
    public void The_bundled_player_gets_the_picture_for_audio_files_except_for_images()
    {
        var host = Sample(@"D:\M\a.wav", @"D:\M\b.png", @"D:\M\c.mp4");
        host.Detector.AudioPictureFound = FakeToolDetector.AudioPicture;
        _ = host.ExternalTools.RefreshAsync();
        TestHost.RunUntil(() => Row(host, "a.wav").PlayerAction.Command?.AudioPicture is not null);
        var files = host.ViewModel.Files;

        files.OpenRowInPlayerCommand.Execute(Row(host, "a.wav"));
        WaitForLaunch(host);
        Assert.Equal(FakeToolDetector.AudioPicture, host.Shell.LastAudioPicture);
        Assert.EndsWith($" | --{{ | --cover-art-files-append={FakeToolDetector.AudioPicture} | D:\\M\\a.wav | --}}", host.Shell.Launches[^1], StringComparison.Ordinal);
        var list = host.Shell.LastPlayerList!;

        PlayerListStep Ask(string current, bool forward)
        {
            var answer = list(current, forward);
            TestHost.RunUntil(() => answer.IsCompleted);
            return answer.Result;
        }

        Assert.Equal(new PlayerListStep(@"D:\M\b.png", null, null), Ask(@"D:\M\a.wav", forward: true));
        Assert.Equal(new PlayerListStep(@"D:\M\c.mp4", null, FakeToolDetector.AudioPicture), Ask(@"D:\M\b.png", forward: true));
        Assert.Equal(new PlayerListStep(@"D:\M\a.wav", null, FakeToolDetector.AudioPicture), Ask(@"D:\M\b.png", forward: false));

        files.OpenRowInPlayerCommand.Execute(Row(host, "b.png"));
        TestHost.RunUntil(() => host.Shell.Launches.Count == 2);
        Assert.Null(host.Shell.LastAudioPicture);
        Assert.EndsWith(@" | -- | D:\M\b.png", host.Shell.Launches[^1], StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_player_chosen_by_the_user_has_no_link_to_the_list()
    {
        var host = Sample();

        host.Settings.Update(s => s with { Players = new PlayerSettings { DefaultPlayerPath = Vlc } });
        host.Detector.Programs.Add(Vlc);
        _ = host.ExternalTools.RefreshAsync();
        TestHost.RunUntil(() => Row(host, "a.mp4").CanOpenInPlayer);

        host.ViewModel.Files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);

        Assert.Null(host.Shell.LastPlayerList);
    }

    [AvaloniaFact]
    public void The_sixth_window_asks_also_when_files_are_opened_one_at_a_time()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Shell.OpenPlayerWindows = 4;

        files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);
        Assert.False(files.IsOpenManyConfirmVisible);
        Assert.Equal(5, host.Shell.OpenPlayerWindows);
        host.Shell.Launches.Clear();

        files.OpenRowInPlayerCommand.Execute(Row(host, "b.mov"));
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsOpenManyConfirmVisible);
        Assert.Contains("5 player windows are already open", files.OpenManyConfirmText, StringComparison.Ordinal);
        Assert.Empty(host.Shell.Launches);

        files.CancelOpenManyCommand.Execute(null);
        Assert.Empty(host.Shell.Launches);

        files.OpenRowInPlayerCommand.Execute(Row(host, "b.mov"));
        Row(host, "a.mp4").CheckBoxValue = true;
        files.ConfirmOpenManyCommand.Execute(null);
        WaitForLaunch(host);
        Assert.Equal([Played(@"D:\M\b.mov")], host.Shell.Launches);
    }

    [AvaloniaFact]
    public void A_window_closed_lets_the_next_file_open_without_asking()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Shell.OpenPlayerWindows = 5;
        files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        Assert.True(files.IsOpenManyConfirmVisible);
        files.CancelOpenManyCommand.Execute(null);

        host.Shell.OpenPlayerWindows = 4;
        files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);

        Assert.False(files.IsOpenManyConfirmVisible);
        Assert.Single(host.Shell.Launches);
    }

    [AvaloniaFact]
    public void Windows_already_open_count_for_the_checked_files_and_a_cancelled_row_does_not_come_back()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Shell.OpenPlayerWindows = 4;
        files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);
        host.Shell.Launches.Clear();
        files.OpenRowInPlayerCommand.Execute(Row(host, "a.mp4"));
        files.CancelOpenManyCommand.Execute(null);

        host.Shell.OpenPlayerWindows = 3;
        Row(host, "b.mov").CheckBoxValue = true;
        Row(host, "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        host.Shell.OpenPlayerWindows = 4;
        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        Assert.True(files.IsOpenManyConfirmVisible);
        Assert.Contains("Open 2 more", files.OpenManyConfirmText, StringComparison.Ordinal);

        files.ConfirmOpenManyCommand.Execute(null);
        WaitForLaunch(host);
        Assert.Equal(2, host.Shell.Launches.Count);
    }

    [AvaloniaFact]
    public void MediaInfo_is_not_a_player_window()
    {
        var host = Sample();
        host.ViewModel.Files.OpenRowInMediaInfoCommand.Execute(Row(host, "a.mp4"));
        WaitForLaunch(host);

        Assert.Equal(0, host.Shell.OpenPlayerWindows);
    }

    [AvaloniaFact]
    public void A_partial_failure_says_how_many_were_opened()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "b.mov").CheckBoxValue = true;
        host.Shell.NextResult = LaunchResult.NotFound;

        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        WaitForLaunch(host);

        Assert.Contains("0 of 2 files opened", files.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Remove_from_list_asks_and_touches_only_the_list()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var button = Find<Button>(host, "RemoveCheckedButton");
        Assert.False(button.IsEnabled);

        Row(host, "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Click(host, button);

        Assert.True(files.IsRemoveConfirmVisible);
        files.ConfirmRemoveCheckedCommand.Execute(null);
        Assert.DoesNotContain(files.Rows, r => r.Name == "a.mp4");
        Assert.Empty(host.Shell.Launches);
    }

    [AvaloniaFact]
    public void Convert_in_the_toolbar_is_grey_until_files_are_checked()
    {
        var host = Sample();
        var button = Find<Button>(host, "ConvertCheckedButton");
        Assert.False(button.IsEnabled);
        Assert.True(ToolTip.GetShowOnDisabled(button));

        Row(host, "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(button.IsEnabled);
        ToolTip.SetIsOpen(button, true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Convert", FilesPageViewModel.ConvertCheckedTip], ToolbarIconTests.TipLines(button));
    }

    [AvaloniaFact]
    public void A_late_answer_for_older_settings_does_not_stay_on_screen()
    {
        var host = Sample();
        var answers = new List<TaskCompletionSource<ToolAvailability>>();
        var works = new List<Func<ToolAvailability>>();
        var service = new SeekAndDecode.App.Services.ExternalToolsService(host.Settings, host.Tools, host.Detector, host.Log, work =>
        {
            var answer = new TaskCompletionSource<ToolAvailability>();
            answers.Add(answer);
            works.Add(work);
            return answer.Task;
        });
        void Answer(int i) => answers[i].SetResult(works[i]());
        Answer(0);
        TestHost.RunUntil(() => service.Current.Available.MediaInfoPath is not null);

        host.Settings.Update(s => s with { Players = new PlayerSettings { DefaultPlayerPath = @"\\dead\x\vlc.exe" } });
        Assert.Equal(2, answers.Count);

        // Back to the defaults while the look on the dead share runs: no second lookup at the same time
        host.Settings.Update(s => s with { Players = new PlayerSettings() });
        Assert.Equal(2, answers.Count);

        Answer(1);
        TestHost.RunUntil(() => answers.Count == 3);
        Answer(2);
        TestHost.RunUntil(() => service.Current.Players == new PlayerSettings());
        Assert.True(ExternalActions.Player(service.Current.Players, service.Current.Available, "a.mov").IsEnabled);
    }

    [AvaloniaFact]
    public void Changing_only_the_arguments_looks_for_nothing_and_reaches_the_rows()
    {
        var host = Sample();
        host.Detector.Programs.Add(Vlc);
        host.Settings.Update(s => s with { Players = new PlayerSettings { DefaultPlayerPath = Vlc } });
        Dispatcher.UIThread.RunJobs();
        var looks = host.Detector.ProgramChecks;

        host.Settings.Update(s => s with { Players = s.Players with { DefaultPlayerArguments = "--loop" } });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(looks, host.Detector.ProgramChecks);
        Assert.Equal(["--loop", "x.mov"], Row(host, "a.mp4").PlayerAction.Command!.ArgumentsFor("x.mov"));
    }

    [AvaloniaFact]
    public void The_question_opens_what_is_checked_when_it_is_answered()
    {
        var host = Sample(Enumerable.Range(1, 7).Select(i => $@"D:\M\f{i}.mp4").ToArray());
        var files = host.ViewModel.Files;
        files.CheckAllCommand.Execute(null);
        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        Assert.True(files.IsOpenManyConfirmVisible);

        Row(host, "f7.mp4").CheckBoxValue = false;
        files.ConfirmOpenManyCommand.Execute(null);
        WaitForLaunch(host);

        Assert.Equal(6, host.Shell.Launches.Count);
        Assert.DoesNotContain(host.Shell.Launches, l => l.Contains("f7.mp4", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void A_second_click_while_the_launch_waits_opens_nothing_more()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        using var gate = new ManualResetEventSlim();
        host.Shell.LaunchGate = gate;
        var row = Row(host, "a.mp4");

        files.OpenRowInPlayerCommand.Execute(row);
        var first = files.WhenLaunchDone;
        files.OpenRowInPlayerCommand.Execute(row);
        files.OpenRowInMediaInfoCommand.Execute(row);
        var other = files.WhenLaunchDone;
        gate.Set();
        TestHost.RunUntil(() => first.IsCompleted && other.IsCompleted);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, host.Shell.Launches.Count);

        files.OpenRowInPlayerCommand.Execute(row);
        WaitForLaunch(host);
        Assert.Equal(3, host.Shell.Launches.Count);
    }

    [AvaloniaFact]
    public void Stop_leaves_the_windows_already_open_and_opens_no_more()
    {
        var host = Sample(Enumerable.Range(1, 4).Select(i => $@"D:\M\f{i}.mp4").ToArray());
        var files = host.ViewModel.Files;
        files.CheckAllCommand.Execute(null);
        using var gate = new ManualResetEventSlim();
        host.Shell.LaunchGate = gate;

        files.RequestOpenCheckedInPlayerCommand.Execute(null);
        Assert.True(files.CanStopOpening);
        files.StopOpeningCommand.Execute(null);
        gate.Set();
        WaitForLaunch(host);

        Assert.True(host.Shell.Launches.Count < 4);
        Assert.Contains("then stopped", files.Notice.Text, StringComparison.Ordinal);
        Assert.False(files.CanStopOpening);
    }

    [AvaloniaFact]
    public void A_double_click_on_the_Actions_column_does_not_rename()
    {
        var host = Sample();
        var row = Row(host, "a.mp4");
        foreach (var part in new[] { "ConvertAction", "RowActions" })
        {
            var control = RowPart(host, "a.mp4", part);
            var point = control.TranslatePoint(part == "RowActions" ? new Point(control.Bounds.Width - 4, 14) : new Point(13, 12), host.Window)!.Value;

            host.Window.MouseDown(point, MouseButton.Left);
            host.Window.MouseUp(point, MouseButton.Left);
            host.Window.MouseDown(point, MouseButton.Left);
            host.Window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.False(row.IsEditing, part);
        }
    }

    [AvaloniaFact]
    public void A_line_that_cannot_be_saved_says_why()
    {
        var host = Sample();
        var players = host.ViewModel.Settings.Players;
        players.AddOverrideCommand.Execute(null);
        players.AddOverrideCommand.Execute(null);
        Assert.Equal("", players.Overrides[0].Status);

        players.Overrides[0].Extension = "mp4,mov";
        Assert.Contains("Not saved", players.Overrides[0].Status, StringComparison.Ordinal);
        Assert.Empty(host.Settings.Current.Players.Overrides);

        players.Overrides[0].Extension = "mov";
        players.Overrides[1].Extension = ".MOV";
        Assert.Equal("", players.Overrides[0].Status);
        Assert.Contains("already above", players.Overrides[1].Status, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Settings_saved_from_the_page_reach_the_rows_and_reset_brings_the_bundled_player_back()
    {
        var host = Sample();
        var players = host.ViewModel.Settings.Players;
        var row = Row(host, "a.mp4");

        host.Picker.Program = Vlc;
        host.Detector.Programs.Add(Vlc);
        players.BrowseDefaultPlayerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Vlc, host.Settings.Current.Players.DefaultPlayerPath);
        Assert.Equal("Open in vlc", row.PlayerTip);

        players.AddOverrideCommand.Execute(null);
        Assert.Empty(host.Settings.Current.Players.Overrides);
        players.Overrides[0].Extension = ".MP4";
        players.Overrides[0].IsOn = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([new PlayerOverride("mp4", Disabled: true)], host.Settings.Current.Players.Overrides);
        Assert.False(row.CanOpenInPlayer);

        players.ResetPlayersCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new PlayerSettings(), host.Settings.Current.Players);
        Assert.Empty(players.Overrides);
        Assert.Equal("Open in mpv", row.PlayerTip);
    }

    [AvaloniaFact]
    public void Settings_say_when_a_program_is_not_there_and_what_MediaInfo_is_used()
    {
        var host = Sample();
        var players = host.ViewModel.Settings.Players;
        Assert.Equal("The bundled mpv is used.", players.DefaultPlayerStatus);
        Assert.Equal($"Using {FakeToolDetector.MediaInfo}", players.MediaInfoStatus);

        players.DefaultPlayerPath = @"C:\gone\p.exe";
        players.MediaInfoPath = @"C:\gone\m.exe";
        Dispatcher.UIThread.RunJobs();

        Assert.True(players.IsDefaultPlayerMissing);
        Assert.Equal(@"Player not found: C:\gone\p.exe", players.DefaultPlayerStatus);
        Assert.True(players.IsMediaInfoMissing);
        Assert.Equal(@"MediaInfo not found: C:\gone\m.exe", players.MediaInfoStatus);
    }

    [AvaloniaFact]
    public void Full_reset_clears_the_players_section_too()
    {
        var host = Sample();
        var players = host.ViewModel.Settings.Players;
        players.DefaultPlayerPath = Vlc;
        Dispatcher.UIThread.RunJobs();

        host.Settings.ResetToDefaults();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("", players.DefaultPlayerPath);
        Assert.Equal("Open in mpv", Row(host, "a.mp4").PlayerTip);
    }
}
