using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Network;

namespace SeekAndDecode.UI.Tests;

/// <summary>Settings > Network shares and the login prompt during import (spec/30 "Network folders").</summary>
public class NetworkSharesTests
{
    private static async Task<TestHost> SettledAsync(Func<TestHost, Task> action)
    {
        var host = new TestHost();
        await action(host);
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    [AvaloniaFact]
    public void The_forced_analysis_timeout_is_off_at_30_by_default_and_saved_on_steps_of_a_half()
    {
        var host = new TestHost();
        var section = host.ViewModel.Settings.NetworkShares;
        Assert.False(section.ForceAnalysisTimeout);
        Assert.Equal(30m, section.AnalysisTimeoutSeconds);
        Assert.Null(host.Settings.Current.NetworkShares.ForcedAnalysisTimeout);

        section.ForceAnalysisTimeout = true;
        section.AnalysisTimeoutSeconds = 12.3m;

        Assert.Equal(12.5m, section.AnalysisTimeoutSeconds);
        Assert.Equal(TimeSpan.FromSeconds(12.5), host.Settings.Current.NetworkShares.ForcedAnalysisTimeout);

        section.AnalysisTimeoutSeconds = 99m;
        Assert.Equal(50m, section.AnalysisTimeoutSeconds);

        section.AnalysisTimeoutSeconds = null;
        Assert.Equal(50m, section.AnalysisTimeoutSeconds);

        // User 2026-11-06: while off the value is 30, whatever it was
        section.ForceAnalysisTimeout = false;
        Assert.Null(host.Settings.Current.NetworkShares.ForcedAnalysisTimeout);
        Assert.Equal(30, host.Settings.Current.NetworkShares.AnalysisTimeoutSeconds);
        Assert.Equal(30m, section.AnalysisTimeoutSeconds);

        section.ForceAnalysisTimeout = true;
        Assert.Equal(30m, section.AnalysisTimeoutSeconds);
        Assert.Equal(TimeSpan.FromSeconds(30), host.Settings.Current.NetworkShares.ForcedAnalysisTimeout);
    }

    [AvaloniaFact]
    public void Switching_off_at_zero_brings_the_box_back_to_30_and_opening_the_page_changes_nothing()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.ViewModel.Settings.IsNetworkSharesExpanded = true;
        Dispatcher.UIThread.RunJobs();
        var section = host.ViewModel.Settings.NetworkShares;
        var box = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.NumericUpDown>().Single(n => n.Name == "NetworkTimeoutBox");
        Assert.Equal("30.0", box.Text);
        Assert.Equal(30, host.Settings.Current.NetworkShares.AnalysisTimeoutSeconds);

        section.ForceAnalysisTimeout = true;
        section.AnalysisTimeoutSeconds = 0m;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("0.0", box.Text);

        section.ForceAnalysisTimeout = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("30.0", box.Text);
        Assert.Equal(30, host.Settings.Current.NetworkShares.AnalysisTimeoutSeconds);
    }

    [AvaloniaTheory]
    [InlineData("12.5", 12.5)]
    [InlineData("12,5", 12.5)]
    [InlineData("7,3", 7.5)]
    [InlineData("0", 0)]
    public void The_box_takes_a_dot_or_a_comma_and_always_shows_a_dot(string typed, double expected)
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.ViewModel.Settings.IsNetworkSharesExpanded = true;
        var section = host.ViewModel.Settings.NetworkShares;
        section.ForceAnalysisTimeout = true;
        Dispatcher.UIThread.RunJobs();
        var box = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.NumericUpDown>().Single(n => n.Name == "NetworkTimeoutBox");
        Assert.Equal("30.0", box.Text);

        box.Focus();
        box.Text = typed;
        host.Window.GetVisualDescendants().OfType<Avalonia.Controls.CheckBox>().Single(c => c.Name == "NetworkForceTimeoutCheck").Focus(); // leaves the box
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((decimal)expected, section.AnalysisTimeoutSeconds);
        Assert.Equal(((decimal)expected).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), box.Text);
    }

    [AvaloniaFact]
    public void Text_that_is_no_number_leaves_the_value_alone()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.ViewModel.Settings.IsNetworkSharesExpanded = true;
        var section = host.ViewModel.Settings.NetworkShares;
        section.ForceAnalysisTimeout = true;
        Dispatcher.UIThread.RunJobs();
        var box = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.NumericUpDown>().Single(n => n.Name == "NetworkTimeoutBox");

        box.Text = "abc";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(30m, section.AnalysisTimeoutSeconds);
        Assert.Equal(30, host.Settings.Current.NetworkShares.AnalysisTimeoutSeconds);
    }

    [AvaloniaFact]
    public async Task Saving_a_server_keeps_the_forced_timeout()
    {
        var host = new TestHost();
        var section = host.ViewModel.Settings.NetworkShares;
        section.ForceAnalysisTimeout = true;
        section.AnalysisTimeoutSeconds = 5m;

        await host.Network.SaveAsync("nas", "me", "pw");
        Dispatcher.UIThread.RunJobs();

        Assert.True(section.ForceAnalysisTimeout);
        Assert.Equal(TimeSpan.FromSeconds(5), host.Settings.Current.NetworkShares.ForcedAnalysisTimeout);
    }

    [AvaloniaFact]
    public void At_zero_network_files_are_not_analysed_and_local_ones_are_then_on_again_they_all_are()
    {
        var host = new TestHost();
        host.Window.Show();
        var section = host.ViewModel.Settings.NetworkShares;
        section.ForceAnalysisTimeout = true;
        section.AnalysisTimeoutSeconds = 0m;
        host.Lister.File(@"\\nas\s\clip.mp4");
        host.Lister.File(@"D:\T\local.mp4");

        host.Import(@"\\nas\s", @"D:\T");
        host.SettleAnalysis();

        var files = host.ViewModel.Files;
        Assert.DoesNotContain(host.Prober.Started, p => p.StartsWith(@"\\", StringComparison.Ordinal));
        Assert.Contains(host.Prober.Started, p => p.StartsWith("D:", StringComparison.Ordinal));
        Assert.Equal("1 file not analysed", files.NotAnalysedText);
        Assert.Equal("", files.AnalysisProblemText);
        Assert.False(files.IsAnalysing);
        var row = files.Rows.Single(r => r.Name == "clip.mp4");
        Assert.False(row.HasProbeError);
        Assert.False(row.HasProbeTimeout);
        Assert.Equal("", row.CellFor(SeekAndDecode.Core.Listing.ListColumn.VideoCodec).Text);

        section.AnalysisTimeoutSeconds = 10m;
        host.SettleAnalysis();

        Assert.Contains(host.Prober.Started, p => p.StartsWith(@"\\", StringComparison.Ordinal));
        Assert.Equal("", files.NotAnalysedText);
        Assert.NotEqual("", row.CellFor(SeekAndDecode.Core.Listing.ListColumn.VideoCodec).Text);
    }

    [AvaloniaFact]
    public async Task Saving_puts_the_password_in_windows_and_only_server_and_user_in_the_settings_file()
    {
        var host = new TestHost();
        var section = host.ViewModel.Settings.NetworkShares;
        section.ServerText = @"\\10.0.10.100\share";
        section.UserText = "editor";
        section.PasswordText = "S3cret!pw";

        await section.SaveCommand.ExecuteAsync(null);
        await host.Settings.FlushAsync();

        Assert.Equal(("editor", "S3cret!pw"), host.Credentials.Saved["10.0.10.100"]);
        Assert.Equal([new NetworkShareEntry("10.0.10.100", "editor")], host.Settings.Current.NetworkShares.Servers);
        Assert.Equal("", section.PasswordText);
        Assert.False(section.IsMessageError);
        var file = host.FileSystem.Read(TestHost.Location.SettingsFile)!;
        Assert.Contains("10.0.10.100", file, StringComparison.Ordinal);
        Assert.DoesNotContain("S3cret!pw", file, StringComparison.Ordinal);
        Assert.DoesNotContain("password", file, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(host.Log.Entries, e => e.Message.Contains("S3cret!pw", StringComparison.Ordinal));
        Assert.Single(section.Servers);
    }

    [AvaloniaFact]
    public async Task Invalid_server_or_missing_user_is_explained()
    {
        var host = new TestHost();
        var section = host.ViewModel.Settings.NetworkShares;

        section.ServerText = "10.0.10";
        await section.SaveCommand.ExecuteAsync(null);
        Assert.True(section.IsMessageError);

        section.ServerText = "nas";
        section.UserText = " ";
        await section.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Type the user name for this server.", section.Message);
        Assert.Empty(host.Credentials.Saved);
    }

    [AvaloniaFact]
    public async Task Save_with_an_empty_password_saves_an_account_without_a_password()
    {
        // Requests 9: the server asks for a login, but the account has no password (it worked only after Explorer's login prompt)
        var host = await SettledAsync(h => h.Network.SaveAsync("nas", "me", "working-pw"));
        var section = host.ViewModel.Settings.NetworkShares;
        section.EditCommand.Execute(section.Servers.Single());
        Assert.Contains("empty: no password", section.Message, StringComparison.Ordinal);
        section.UserText = "guest-user";

        await section.SaveCommand.ExecuteAsync(null);

        Assert.False(section.IsMessageError);
        Assert.Equal("Saved with no password. Windows will log in to nas as guest-user.", section.Message);
        Assert.Equal(("guest-user", ""), host.Credentials.Saved["nas"]);
        Assert.Equal([new NetworkShareEntry("nas", "guest-user")], host.Settings.Current.NetworkShares.Servers);
    }

    [AvaloniaFact]
    public async Task Test_connection_uses_the_typed_password_no_password_or_the_saved_one()
    {
        var host = await SettledAsync(h => h.Network.SaveAsync("nas", "me", "pw"));
        var calls = new List<(string, string?, string?)>();
        host.Connector.OnTest = (s, u, p) =>
        {
            calls.Add((s, u, p));
            return u is null ? ConnectResult.Ok("saved ok") : ConnectResult.Fail("Wrong password (error 1326). Check the user name and password.");
        };
        var section = host.ViewModel.Settings.NetworkShares;
        section.ServerText = "10.0.10.100";

        // No user name: the login Windows has for the server
        await section.TestCommand.ExecuteAsync(null);
        Assert.Equal("saved ok", section.Message);

        section.UserText = "me";
        section.PasswordText = "bad";
        await section.TestCommand.ExecuteAsync(null);
        Assert.True(section.IsMessageError);

        // An empty box is no password (requests 9): an empty string, which Windows reads as "no password", not null ("the saved one")
        section.PasswordText = "";
        await section.TestCommand.ExecuteAsync(null);

        // ... except for the user name already saved for that server: its saved login
        section.ServerText = "nas";
        section.UserText = "ME";
        await section.TestCommand.ExecuteAsync(null);
        Assert.Equal("saved ok", section.Message);

        Assert.Equal([("10.0.10.100", null, null), ("10.0.10.100", "me", "bad"), ("10.0.10.100", "me", ""), ("nas", null, null)], calls);
    }

    [AvaloniaFact]
    public async Task Remove_deletes_the_windows_credential_and_the_entry()
    {
        var host = await SettledAsync(h => h.Network.SaveAsync("nas", "me", "pw"));
        var section = host.ViewModel.Settings.NetworkShares;

        await section.RemoveCommand.ExecuteAsync(section.Servers.Single());

        Assert.Empty(host.Credentials.Saved);
        Assert.Empty(host.Settings.Current.NetworkShares.Servers);
        Assert.Empty(section.Servers);
    }

    [AvaloniaFact]
    public async Task Reset_to_defaults_keeps_the_network_share_list()
    {
        var host = await SettledAsync(h => h.Network.SaveAsync("nas", "me", "pw"));
        var settings = host.ViewModel.Settings;

        settings.AskResetCommand.Execute(null);
        settings.ConfirmResetCommand.Execute(null);

        Assert.Equal([new NetworkShareEntry("nas", "me")], host.Settings.Current.NetworkShares.Servers);
    }

    [AvaloniaFact]
    public void Share_that_needs_a_login_shows_the_windows_prompt_then_imports_and_remembers_the_server()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"\\10.0.10.100\share\Video\clip.mp4", 1024).Missing(@"\\10.0.10.100\share\Video", SkipReason.LoginRequired);
        host.Connector.OnPrompt = share =>
        {
            host.Lister.Unlock(@"\\10.0.10.100\share\Video");
            host.Credentials.Saved["10.0.10.100"] = ("editor", "typed in the Windows dialog");
            return ConnectResult.Ok("Connected.");
        };

        host.Import(@"\\10.0.10.100\share\Video");

        Assert.Equal([@"\\10.0.10.100\share"], host.Connector.Prompts);
        Assert.Equal(1, host.ViewModel.Files.List.FileCount);
        Assert.Equal("1 file found", host.ViewModel.Files.LastImportText);
        Assert.Equal([new NetworkShareEntry("10.0.10.100", "editor")], host.Settings.Current.NetworkShares.Servers);
    }

    [AvaloniaFact]
    public void Cancelled_prompt_leaves_the_import_as_it_was_and_asks_only_once()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.Missing(@"\\nas\private", SkipReason.LoginRequired);

        host.Import(@"\\nas\private");

        Assert.Single(host.Connector.Prompts);
        Assert.Equal(0, host.ViewModel.Files.List.FileCount);
        Assert.Equal("0 files found - 1 folder not readable", host.ViewModel.Files.LastImportText);
        Assert.True(host.ViewModel.Files.HasSkippedDetails);
    }

    [AvaloniaFact]
    public void Failed_login_is_reported_and_not_retried_forever()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.Missing(@"\\nas\private", SkipReason.LoginRequired);
        host.Connector.OnPrompt = _ => ConnectResult.Fail("The user name or password is incorrect (error 1326).");

        host.Import(@"\\nas\private");

        Assert.Single(host.Connector.Prompts);
        Assert.EndsWith(@"login to \\nas\private failed: The user name or password is incorrect (error 1326).", host.ViewModel.Files.LastImportText, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("clear")]
    [InlineData("cancel")]
    public void Clear_or_cancel_while_the_prompt_is_open_stops_the_retry(string action)
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"\\nas\private\a.mp4").Missing(@"\\nas\private", SkipReason.LoginRequired);
        using var promptOpen = new ManualResetEventSlim();
        using var userLoggedIn = new ManualResetEventSlim();
        host.Connector.OnPrompt = _ =>
        {
            promptOpen.Set();
            userLoggedIn.Wait(TimeSpan.FromSeconds(10));
            host.Lister.Unlock(@"\\nas\private");
            return ConnectResult.Ok("Connected.");
        };
        var files = host.ViewModel.Files;

        files.Import([@"\\nas\private"]);
        TestHost.RunUntil(() => promptOpen.IsSet);
        if (action == "clear")
        {
            files.RequestClearCommand.Execute(null);
            files.ConfirmClearCommand.Execute(null);
        }
        else
        {
            files.CancelImportCommand.Execute(null);
        }

        userLoggedIn.Set();
        host.WaitForImport();

        Assert.Equal(0, files.List.FileCount);
        Assert.Single(host.Connector.Prompts);
    }

    [AvaloniaFact]
    public void Retry_after_login_scans_only_what_failed_and_keeps_the_first_report()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister
            .File(@"\\nas\share\open\a.mp4")
            .File(@"\\nas\share\open\notes.txt")
            .File(@"\\nas\share\private\b.mp4")
            .File(@"\\nas\share\private\c.mp4")
            .Fail(@"\\nas\share\private", SkipReason.LoginRequired);
        host.Connector.OnPrompt = _ =>
        {
            host.Lister.Unlock(@"\\nas\share\private");
            return ConnectResult.Ok("Connected.");
        };
        var files = host.ViewModel.Files;

        host.Import(@"\\nas\share");

        Assert.Equal([@"\\nas\share"], host.Connector.Prompts);
        Assert.Equal(3, files.List.FileCount);
        Assert.Equal("3 files found - 1 file skipped", files.LastImportText);
        var detail = Assert.Single(files.SkippedDetails);
        Assert.Equal("notes.txt", detail.Name);
    }

    [AvaloniaFact]
    public void Import_path_to_a_share_that_needs_a_login_goes_on_to_the_prompt()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"\\10.0.10.100\share\a.mp4").Missing(@"\\10.0.10.100\share", SkipReason.LoginRequired);
        host.Connector.OnPrompt = _ =>
        {
            host.Lister.Unlock(@"\\10.0.10.100\share");
            return ConnectResult.Ok("Connected.");
        };
        var files = host.ViewModel.Files;
        files.ShowImportPathCommand.Execute(null);
        files.ImportPathText = @"10.0.10.100\share";

        files.ConfirmImportPathCommand.Execute(null);
        TestHost.RunUntil(() => !files.IsImportPathVisible);
        host.WaitForImport();

        Assert.Equal(1, files.List.FileCount);
        Assert.Single(host.Connector.Prompts);
    }

    [AvaloniaFact]
    public void Ping_opens_a_ping_window_for_the_server_in_the_form()
    {
        var host = new TestHost();
        var section = host.ViewModel.Settings.NetworkShares;
        section.ServerText = @"\\OFFICE-PC\share";

        section.PingCommand.Execute(null);

        Assert.Equal(["OFFICE-PC"], host.Shell.PingedHosts);
        Assert.False(section.IsMessageError);
        Assert.Contains("Ctrl+C", section.Message, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("10.0.10")]
    [InlineData("nas$")]
    public void Ping_refuses_a_missing_or_unsafe_server_without_opening_a_window(string server)
    {
        var host = new TestHost();
        var section = host.ViewModel.Settings.NetworkShares;
        section.ServerText = server;

        section.PingCommand.Execute(null);

        Assert.Empty(host.Shell.PingedHosts);
        Assert.True(section.IsMessageError);
    }

    [AvaloniaFact]
    public async Task Import_path_offers_the_saved_servers_and_picking_one_fills_the_path()
    {
        var host = new TestHost();
        host.Window.Show();
        var files = host.ViewModel.Files;
        files.ShowImportPathCommand.Execute(null);
        Assert.False(files.HasSavedServers);

        await host.Network.SaveAsync("10.0.10.100", "editor", "pw");
        await host.Network.SaveAsync("OFFICE-PC", "user", "pw");
        files.CancelImportPathCommand.Execute(null);
        files.ShowImportPathCommand.Execute(null);

        Assert.True(files.HasSavedServers);
        Assert.Equal(["10.0.10.100", "OFFICE-PC"], files.SavedServers);
        Assert.Null(files.SelectedSavedServer);

        files.SelectedSavedServer = "OFFICE-PC";

        Assert.Equal(@"\\OFFICE-PC\", files.ImportPathText);
        Dispatcher.UIThread.RunJobs();
        var box = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().Single(t => t.Name == "ImportPathBox");
        Assert.Equal(@"\\OFFICE-PC\", box.Text);
        Assert.Equal(box.Text!.Length, box.CaretIndex);
    }
}
