using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Settings.Transfer;

namespace SeekAndDecode.UI.Tests;

/// <summary>File > Export settings / Import settings / Undo settings import (spec/10, decisions M6-1 .. M6-5).</summary>
public class SettingsTransferUiTests
{
    private const string FilePath = TestHost.ExeFolder + @"\" + SettingsTransfer.FileName;

    private static readonly HighlightRule HapRule = new(MediaField.VideoCodec, FilterOperator.Is, "hap", "", HighlightSettings.NearestColor("#FF0000"));

    /// <summary>Settings of "another PC": a custom theme colour, a rule, a MediaInfo that is not here, a watch folder, MP4 for videos.</summary>
    internal static AppSettings OtherPc() => SettingsCodec.Normalize(AppSettings.Defaults with
    {
        Ui = new UiSettings { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#2E7D32" }, SidebarCollapsed = true },
        Highlight = new HighlightSettings { Rules = [HapRule] },
        Players = new PlayerSettings { MediaInfoPath = @"D:\Portable\MediaInfo\MediaInfo.exe" },
        Watch = new WatchSettings { Folders = [new WatchedFolder { Id = 1, Path = @"C:\Drops", Subfolders = true }] },
        Conversion = new ConversionSettings { VideoFunction = "prores" },
        AllowOverwritingFiles = true,
    });

    /// <summary>The host with an exported file of <see cref="OtherPc"/> next to the exe, chosen in the Import dialog.</summary>
    internal static TestHost HostWithFile(string? text = null, Func<AppSettings, AppSettings>? savedSettings = null)
    {
        var host = new TestHost(savedSettings: savedSettings);
        host.FileSystem.WriteAllTextDurable(FilePath, text ?? SettingsTransfer.Encode(OtherPc()));
        host.Picker.SettingsImportPath = FilePath;
        return host;
    }

    internal static void OpenImport(TestHost host)
    {
        host.ViewModel.Transfer.ImportCommand.Execute(null);
        TestHost.RunUntil(() => host.ViewModel.Transfer.Step != SettingsTransferStep.Busy && host.ViewModel.Transfer.IsOpen);
    }

    private static T Named<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().Concat(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(host.Window).OfType<T>()).Distinct().Single(c => c.Name == name);

    private static void Click(TestHost host, string name)
    {
        var button = Named<Button>(host, name);
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, name);
        button.Command!.Execute(button.CommandParameter);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Export_saves_the_file_in_the_exe_folder_and_says_where()
    {
        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { SidebarCollapsed = true, ConversionPanelHeight = 500 } });
        host.Picker.SettingsExportPath = FilePath;
        host.Window.Show();

        var menu = Named<MenuItem>(host, "ExportSettingsMenu");
        Assert.True(menu.Command!.CanExecute(null));
        menu.Command.Execute(null);
        TestHost.RunUntil(() => host.ViewModel.Transfer.Step == SettingsTransferStep.Message);
        host.Window.UpdateLayout();

        Assert.Equal((TestHost.ExeFolder, SettingsTransfer.FileName), Assert.Single(host.Picker.SettingsDialogs));
        var written = SettingsCodec.Decode(host.FileSystem.Read(FilePath)).Settings!;
        Assert.True(written.Ui.SidebarCollapsed);
        Assert.Equal(new UiSettings().ConversionPanelHeight, written.Ui.ConversionPanelHeight);
        Assert.Contains(FilePath, Named<SelectableTextBlock>(host, "TransferMessageText").Text, StringComparison.Ordinal);
        Assert.True(Named<Border>(host, "SettingsTransferOverlay").IsVisible);

        Click(host, "TransferMessageClose");
        Assert.False(Named<Border>(host, "SettingsTransferOverlay").IsVisible);
    }

    [AvaloniaFact]
    public void A_cancelled_dialog_opens_nothing()
    {
        var host = new TestHost();
        host.Window.Show();

        host.ViewModel.Transfer.ExportCommand.Execute(null);
        host.ViewModel.Transfer.ImportCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(host.ViewModel.Transfer.IsOpen);
        Assert.Equal(2, host.Picker.SettingsDialogs.Count);
        Assert.All(host.Picker.SettingsDialogs, d => Assert.Equal(TestHost.ExeFolder, d.Start));
    }

    [AvaloniaFact]
    public void A_file_that_is_not_a_settings_file_is_refused_and_nothing_changes()
    {
        var host = HostWithFile("{\"hello\": true}");
        host.Window.Show();
        var before = host.Settings.Current;

        OpenImport(host);

        Assert.Equal(SettingsTransferStep.Message, host.ViewModel.Transfer.Step);
        Assert.True(host.ViewModel.Transfer.IsError);
        Assert.StartsWith("This is not a Seek and Decode settings file", host.ViewModel.Transfer.MessageText, StringComparison.Ordinal);
        Assert.Equal(before, host.Settings.Current);
    }

    [AvaloniaFact]
    public void Everything_is_checked_when_the_dialog_opens_except_allow_overwriting_files()
    {
        var host = HostWithFile();
        host.Window.Show();

        OpenImport(host);

        var transfer = host.ViewModel.Transfer;
        Assert.Equal(SettingsTransferStep.Choose, transfer.Step);
        var items = transfer.Groups.SelectMany(g => g.Items).ToList();
        Assert.False(items.Single(i => i.Item.Id == "storage/overwrite").IsChecked);
        Assert.All(items.Where(i => i.Item.Id != "storage/overwrite"), i => Assert.True(i.IsChecked, i.Item.Id));
        Assert.Equal(items.Count - 1, transfer.CheckedCount);
        Assert.True(transfer.Groups.Single(g => g.Id == "storage").IsChecked);
        // Equal values are listed in grey with "same as now", new elements say "new"
        Assert.Equal("same as now", items.Single(i => i.Item.Id == "versioning/rules").Tag);
        Assert.Equal("new", items.Single(i => i.Item.Section == "Colour rules").Tag);

        transfer.Groups.Single(g => g.Id == "storage").IsExpanded = true;
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var texts = host.Window.GetVisualDescendants().OfType<TextBlock>().ToList();
        var muted = (Avalonia.Media.ISolidColorBrush)Avalonia.Application.Current!.FindResource("SadMutedTextBrush")!;
        var same = texts.Single(t => t.Text == "Save analysis cache");
        var changed = texts.Single(t => t.Text == "Allow overwriting files");
        Assert.Equal(muted.Color, ((Avalonia.Media.ISolidColorBrush)same.Foreground!).Color);
        Assert.NotEqual(muted.Color, ((Avalonia.Media.ISolidColorBrush)changed.Foreground!).Color);
    }

    [AvaloniaFact]
    public void A_group_box_checks_and_unchecks_its_items_and_is_half_checked_for_some()
    {
        var host = HostWithFile();
        host.Window.Show();
        OpenImport(host);
        var transfer = host.ViewModel.Transfer;
        var appearance = transfer.Groups.Single(g => g.Id == "appearance");
        var storage = transfer.Groups.Single(g => g.Id == "storage");

        appearance.IsChecked = false;
        Assert.All(appearance.Items, i => Assert.False(i.IsChecked));
        appearance.Items[0].IsChecked = true;
        Assert.Null(appearance.IsChecked);
        appearance.IsChecked = true;
        Assert.All(appearance.Items, i => Assert.True(i.IsChecked));

        // Allow overwriting files: never by the group or Check all; by its own box the group shows it
        storage.IsChecked = false;
        storage.IsChecked = true;
        Click(host, "UncheckAllImportButton");
        Assert.Equal(0, transfer.CheckedCount);
        Assert.False(Named<Button>(host, "ApplyImportButton").IsEffectivelyEnabled);
        Click(host, "CheckAllImportButton");
        Assert.False(storage.Items.Single(i => i.HasWarning).IsChecked);
        storage.Items.Single(i => i.HasWarning).IsChecked = true;
        Assert.Null(storage.IsChecked);
    }

    [AvaloniaFact]
    public void Import_asks_first_then_applies_the_checked_settings_and_lists_what_is_missing_here()
    {
        var host = HostWithFile();
        host.Window.Show();
        OpenImport(host);
        var transfer = host.ViewModel.Transfer;
        transfer.Groups.Single(g => g.Id == "appearance").Items.Single(i => i.Item.Id == "appearance/sidebar").IsChecked = false;

        Click(host, "ApplyImportButton");
        Assert.Equal(SettingsTransferStep.Confirm, transfer.Step);
        Assert.Equal(AppSettings.Defaults.Ui.Theme, host.Settings.Current.Ui.Theme);
        Click(host, "CancelConfirmButton");
        Assert.Equal(SettingsTransferStep.Choose, transfer.Step);
        Click(host, "ApplyImportButton");
        Click(host, "ConfirmImportButton");
        TestHost.RunUntil(() => transfer.Step == SettingsTransferStep.Summary);
        host.Window.UpdateLayout();

        var settings = host.Settings.Current;
        Assert.Equal("#2E7D32", settings.Ui.Theme.CustomColor);
        Assert.False(settings.Ui.SidebarCollapsed);
        Assert.False(host.ViewModel.IsSidebarCollapsed);
        Assert.Equal([HapRule], settings.Highlight.Rules);
        Assert.False(settings.AllowOverwritingFiles);
        Assert.Equal(@"D:\Portable\MediaInfo\MediaInfo.exe", settings.Players.MediaInfoPath);
        Assert.Equal([@"MediaInfo: D:\Portable\MediaInfo\MediaInfo.exe (program not found)"], transfer.PathProblems);
        Assert.True(Named<Button>(host, "OpenSettingsButton").IsEffectivelyVisible);
        // The pages follow at once: the Settings page and the Render Queue panel
        Assert.Single(host.ViewModel.Settings.HighlightRules.Rules);
        Assert.Equal("prores", host.ViewModel.Files.RenderQueue?.VideoTarget?.Id);
        Assert.True(Named<MenuItem>(host, "UndoSettingsImportMenu").Command!.CanExecute(null));

        Click(host, "OpenSettingsButton");
        Assert.False(transfer.IsOpen);
        Assert.Same(host.ViewModel.Settings, host.ViewModel.CurrentPage);
    }

    [AvaloniaFact]
    public void An_imported_watch_folder_is_watched_at_once_and_undo_takes_it_away()
    {
        var host = HostWithFile();
        host.Lister.Dir(@"C:\Drops");
        host.Window.Show();
        OpenImport(host);
        var transfer = host.ViewModel.Transfer;

        Click(host, "ApplyImportButton");
        Click(host, "ConfirmImportButton");
        TestHost.RunUntil(() => transfer.Step == SettingsTransferStep.Summary);

        var row = Assert.Single(host.ViewModel.Files.WatchFolders);
        Assert.Equal(@"C:\Drops", row.Path);
        Assert.True(row.Subfolders);

        Click(host, "UndoImportButton");
        Assert.Equal(SettingsTransferStep.Message, transfer.Step);
        Assert.Empty(host.ViewModel.Files.WatchFolders);
        Assert.Equal(AppSettings.Defaults.Ui.Theme, host.Settings.Current.Ui.Theme);
        Assert.False(Named<MenuItem>(host, "UndoSettingsImportMenu").Command!.CanExecute(null));
    }

    [AvaloniaFact]
    public void Undo_from_the_File_menu_after_the_summary_was_closed()
    {
        var host = HostWithFile();
        host.Window.Show();
        OpenImport(host);
        Click(host, "ApplyImportButton");
        Click(host, "ConfirmImportButton");
        TestHost.RunUntil(() => host.ViewModel.Transfer.Step == SettingsTransferStep.Summary);
        Click(host, "SummaryCloseButton");

        Named<MenuItem>(host, "UndoSettingsImportMenu").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("The import was undone: the settings are as they were before it.", host.ViewModel.Transfer.MessageText);
        Assert.Empty(host.Settings.Current.Highlight.Rules);
    }

    [AvaloniaFact]
    public void Window_shortcuts_do_nothing_while_the_dialog_is_open_and_Esc_cancels()
    {
        var host = HostWithFile();
        host.Window.Show();
        OpenImport(host);
        TestHost.RunUntil(() => Named<Button>(host, "ApplyImportButton").IsFocused);

        host.Window.KeyPressQwerty(PhysicalKey.Digit6, RawInputModifiers.Control);
        host.Window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(host.ViewModel.Files, host.ViewModel.CurrentPage);
        Assert.False(host.ViewModel.IsSidebarCollapsed);
        Assert.True(host.ViewModel.Transfer.IsOpen);

        host.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(host.ViewModel.Transfer.IsOpen);
        Assert.Equal(AppSettings.Defaults.Ui.Theme, host.Settings.Current.Ui.Theme);
    }

    [AvaloniaFact]
    public void A_failure_nobody_expected_while_reading_or_checking_ends_in_a_message_not_a_stuck_dialog()
    {
        var host = HostWithFile();
        host.Window.Show();
        host.FileSystem.BeforeFileExists = p => throw new InvalidCastException("odd failure while reading " + p);
        var transfer = host.ViewModel.Transfer;

        transfer.ImportCommand.Execute(null);
        TestHost.RunUntil(() => transfer.Step == SettingsTransferStep.Message);
        Assert.True(transfer.IsError);
        Assert.Contains("could not be read", transfer.MessageText, StringComparison.Ordinal);
        Click(host, "TransferMessageClose");
        Assert.False(transfer.IsOpen);

        // The same in the check of the imported paths: the import stays applied and the summary shows
        host.FileSystem.BeforeFileExists = _ => { };
        OpenImport(host);
        host.FileSystem.BeforeFileExists = p => throw new InvalidCastException("odd failure while checking " + p);
        Click(host, "ApplyImportButton");
        Click(host, "ConfirmImportButton");
        TestHost.RunUntil(() => transfer.Step == SettingsTransferStep.Summary);
        Assert.Equal("#2E7D32", host.Settings.Current.Ui.Theme.CustomColor);
        Assert.True(transfer.UndoImportCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Undo_waits_until_the_check_of_the_imported_paths_ends()
    {
        var host = HostWithFile();
        host.Window.Show();
        OpenImport(host);
        var transfer = host.ViewModel.Transfer;
        using var release = new ManualResetEventSlim();
        host.FileSystem.BeforeFileExists = _ => release.Wait(TimeSpan.FromSeconds(10));

        Click(host, "ApplyImportButton");
        Click(host, "ConfirmImportButton");
        Assert.Equal(SettingsTransferStep.Busy, transfer.Step);
        Assert.False(transfer.UndoImportCommand.CanExecute(null));
        Assert.False(Named<Menu>(host, "MainMenu").IsEffectivelyEnabled); // the menu is closed to the keyboard and the mouse too

        release.Set();
        TestHost.RunUntil(() => transfer.Step == SettingsTransferStep.Summary);
        Assert.True(transfer.UndoImportCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void A_watch_folder_that_only_changes_an_option_keeps_its_row()
    {
        var host = HostWithFile(savedSettings: s => s with { Watch = new WatchSettings { Folders = [new WatchedFolder { Id = 1, Path = @"C:\Drops" }] } });
        host.Lister.Dir(@"C:\Drops");
        host.Window.Show();
        var before = Assert.Single(host.ViewModel.Files.WatchFolders);
        Assert.False(before.Subfolders);

        OpenImport(host);
        Click(host, "ApplyImportButton");
        Click(host, "ConfirmImportButton");
        TestHost.RunUntil(() => host.ViewModel.Transfer.Step == SettingsTransferStep.Summary);

        Assert.Same(before, Assert.Single(host.ViewModel.Files.WatchFolders));
        Assert.True(before.Subfolders);
        Assert.True(Assert.Single(host.Settings.Current.Watch.Folders).Subfolders);
    }

    [AvaloniaFact]
    public void The_error_and_close_questions_stay_above_the_dialog()
    {
        var host = new TestHost();
        host.Window.Show();
        var overlays = (Panel)Named<Border>(host, "SettingsTransferOverlay").Parent!;
        var transfer = overlays.Children.IndexOf(Named<Border>(host, "SettingsTransferOverlay"));

        Assert.True(overlays.Children.IndexOf(Named<Border>(host, "ErrorOverlay")) > transfer);
        Assert.True(overlays.Children.IndexOf(Named<Border>(host, "CloseConfirmOverlay")) > transfer);
    }

    [AvaloniaFact]
    public void Expand_all_opens_every_group_and_collapse_all_closes_them()
    {
        var host = HostWithFile();
        host.Window.Show();
        OpenImport(host);
        var transfer = host.ViewModel.Transfer;
        Assert.All(transfer.Groups, g => Assert.False(g.IsExpanded));
        Assert.Equal("Expand all", Named<Button>(host, "ToggleAllImportGroupsButton").Content);

        Click(host, "ToggleAllImportGroupsButton");
        Assert.All(transfer.Groups, g => Assert.True(g.IsExpanded));
        Assert.Equal("Collapse all", Named<Button>(host, "ToggleAllImportGroupsButton").Content);

        // One group open is enough for "Collapse all"; closing the last one by its arrow gives "Expand all" back
        Click(host, "ToggleAllImportGroupsButton");
        transfer.Groups[0].ToggleExpandedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Collapse all", Named<Button>(host, "ToggleAllImportGroupsButton").Content);
        transfer.Groups[0].ToggleExpandedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Expand all", Named<Button>(host, "ToggleAllImportGroupsButton").Content);
        Assert.Equal(44, transfer.CheckedCount); // opening and closing checks nothing (44 items; the minigame has none since decision M6-12)
    }
}
