using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SeekAndDecode.UI.Tests;

/// <summary>File > Import path (spec/30): Browse... in the Windows folder dialog, saved paths, busy feedback (spec/20).</summary>
public class ImportPathTests
{
    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"{typeof(T).Name} '{name}' not found");

    private static TestHost OpenImportPath(params string[] savedServers)
    {
        var host = new TestHost();
        foreach (var server in savedServers)
        {
            var save = host.Network.SaveAsync(server, "user", "pw");
            TestHost.RunUntil(() => save.IsCompleted); // pumps the UI thread: blocking on the task would deadlock
        }

        host.Window.Show();
        host.ViewModel.Files.ShowImportPathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    [AvaloniaFact]
    public async Task Browse_opens_the_windows_dialog_at_the_picked_saved_server_and_puts_the_chosen_folder_in_the_box()
    {
        var host = OpenImportPath("OFFICE-PC");
        var files = host.ViewModel.Files;
        files.SelectedSavedServer = "OFFICE-PC";
        host.Picker.BrowseResult = new TaskCompletionSource<string?>();
        host.Picker.BrowseResult.SetResult(@"\\OFFICE-PC\media\2026");

        await files.BrowsePathCommand.ExecuteAsync(null);

        Assert.Equal([@"\\OFFICE-PC"], host.Picker.BrowseStarts);
        Assert.Equal(@"\\OFFICE-PC\media\2026", files.ImportPathText);
        Assert.Equal("", files.ImportPathError);
    }

    [AvaloniaFact]
    public async Task Browse_starts_at_the_path_in_the_box_when_it_is_a_valid_path()
    {
        var host = OpenImportPath("OFFICE-PC");
        var files = host.ViewModel.Files;
        files.SelectedSavedServer = "OFFICE-PC";
        files.ImportPathText = @"OFFICE-PC\media";

        await files.BrowsePathCommand.ExecuteAsync(null);

        Assert.Equal([@"\\OFFICE-PC\media"], host.Picker.BrowseStarts);
    }

    [AvaloniaFact]
    public async Task Browse_cancelled_or_without_a_start_keeps_the_box()
    {
        var host = OpenImportPath();
        var files = host.ViewModel.Files;
        files.ImportPathText = "not a path";

        await files.BrowsePathCommand.ExecuteAsync(null);

        Assert.Equal([null], host.Picker.BrowseStarts);
        Assert.Equal("not a path", files.ImportPathText);
    }

    [AvaloniaFact]
    public void While_the_windows_dialog_is_open_an_animated_bar_says_so()
    {
        var host = OpenImportPath();
        var files = host.ViewModel.Files;
        host.Picker.BrowseResult = new TaskCompletionSource<string?>();

        files.BrowsePathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<StackPanel>(host, "BrowsingPathIndicator").IsEffectivelyVisible);
        Assert.True(Find<StackPanel>(host, "BrowsingPathIndicator").GetVisualDescendants().OfType<ProgressBar>().Single().IsIndeterminate);
        Assert.False(files.BrowsePathCommand.CanExecute(null));

        host.Picker.BrowseResult.SetResult(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Find<StackPanel>(host, "BrowsingPathIndicator").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Save_path_keeps_valid_paths_newest_first_without_duplicates_and_saves_them()
    {
        var host = OpenImportPath();
        var files = host.ViewModel.Files;
        Assert.False(files.HasSavedPaths);
        Assert.True(Find<ComboBox>(host, "SavedPathsBox").IsEffectivelyVisible);

        files.ImportPathText = @"10.0.10.100\share\Show";
        files.SavePathCommand.Execute(null);
        files.ImportPathText = @"D:\Media";
        files.SavePathCommand.Execute(null);
        files.ImportPathText = @"\\10.0.10.100\share\Show";
        files.SavePathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([@"\\10.0.10.100\share\Show", @"D:\Media"], files.SavedPaths);
        Assert.Equal([@"\\10.0.10.100\share\Show", @"D:\Media"], host.Settings.Current.Import.SavedPaths);
        Assert.Contains("Path saved", files.ImportPathNotice, StringComparison.Ordinal);
        Assert.True(Find<ComboBox>(host, "SavedPathsBox").IsEffectivelyVisible);
        await host.Settings.FlushAsync();
        Assert.Contains(@"D:\\Media", host.FileSystem.Read(TestHost.Location.SettingsFile)!, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void An_invalid_path_is_not_saved()
    {
        var host = OpenImportPath();
        var files = host.ViewModel.Files;
        files.ImportPathText = "10.0.10.100";

        files.SavePathCommand.Execute(null);

        Assert.Empty(host.Settings.Current.Import.SavedPaths);
        Assert.NotEqual("", files.ImportPathError);
    }

    [AvaloniaFact]
    public void Picking_a_saved_path_fills_the_box_and_remove_forgets_it()
    {
        var host = OpenImportPath();
        var files = host.ViewModel.Files;
        files.ImportPathText = @"D:\Media";
        files.SavePathCommand.Execute(null);
        files.ImportPathText = @"E:\Archive";
        files.SavePathCommand.Execute(null);
        files.ImportPathText = "";
        Assert.False(files.RemoveSavedPathCommand.CanExecute(null));

        files.SelectedSavedPath = @"D:\Media";

        Assert.Equal(@"D:\Media", files.ImportPathText);
        Assert.True(files.RemoveSavedPathCommand.CanExecute(null));

        files.RemoveSavedPathCommand.Execute(null);

        Assert.Equal([@"E:\Archive"], files.SavedPaths);
        Assert.Equal([@"E:\Archive"], host.Settings.Current.Import.SavedPaths);
        Assert.Null(files.SelectedSavedPath);
    }

    [AvaloniaFact]
    public void Saved_paths_are_offered_again_the_next_time_the_dialog_opens()
    {
        var host = new TestHost(savedSettings: s => s with
        {
            Import = s.Import with { SavedPaths = new([@"\\nas\media"]) },
        });
        var files = host.ViewModel.Files;

        files.ShowImportPathCommand.Execute(null);

        Assert.Equal([@"\\nas\media"], files.SavedPaths);
    }

    [AvaloniaFact]
    public void Reset_to_defaults_keeps_the_servers_but_forgets_the_saved_paths()
    {
        var host = OpenImportPath("OFFICE-PC");
        var files = host.ViewModel.Files;
        files.ImportPathText = @"D:\Media";
        files.SavePathCommand.Execute(null);
        files.CancelImportPathCommand.Execute(null);

        host.ViewModel.Settings.AskResetCommand.Execute(null);
        host.ViewModel.Settings.ConfirmResetCommand.Execute(null);
        files.ShowImportPathCommand.Execute(null);

        Assert.Empty(host.Settings.Current.Import.SavedPaths);
        Assert.False(files.HasSavedPaths);
        Assert.Equal(["OFFICE-PC"], files.SavedServers);
    }

    [AvaloniaFact]
    public void Test_connection_shows_an_animated_bar_and_what_is_running_until_windows_answers()
    {
        var host = new TestHost();
        using var gate = new ManualResetEventSlim();
        host.Connector.OnTest = (server, _, _) =>
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            return Infrastructure.Network.ConnectResult.Ok($"Connected to {server}.");
        };
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        var section = host.ViewModel.Settings.NetworkShares;
        section.ServerText = "10.0.10.100";

        var test = section.TestCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<StackPanel>(host, "NetworkBusyIndicator").IsEffectivelyVisible);
        Assert.Equal("Testing the connection to 10.0.10.100... (a server that does not answer can take a while)", Find<TextBlock>(host, "NetworkBusyText").Text);

        gate.Set();
        TestHost.RunUntil(() => test.IsCompleted);
        Dispatcher.UIThread.RunJobs();
        Assert.False(Find<StackPanel>(host, "NetworkBusyIndicator").IsEffectivelyVisible);
        Assert.Equal("Connected to 10.0.10.100.", section.Message);
    }

    [AvaloniaFact]
    public void Preparing_ffmpeg_shows_an_animated_bar_in_the_status_bar_and_on_the_diagnostics_page()
    {
        var host = new TestHost(App.Services.ToolsState.Preparing);
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Diagnostics);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<ProgressBar>(host, "ToolsBusyBar").IsEffectivelyVisible);
        Assert.True(Find<StackPanel>(host, "SelfCheckBusyIndicator").IsEffectivelyVisible);

        host.Tools.Set(TestHost.ReadyTools);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Find<ProgressBar>(host, "ToolsBusyBar").IsEffectivelyVisible);
        Assert.False(Find<StackPanel>(host, "SelfCheckBusyIndicator").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Filter_button_has_text_only()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        var toggle = Find<Avalonia.Controls.Primitives.ToggleButton>(host, "OnlyAlertsToggle");

        Assert.Equal("Show only files with name alerts", toggle.Content);
        Assert.Empty(toggle.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
    }
}
