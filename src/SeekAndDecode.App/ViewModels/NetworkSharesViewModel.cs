using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Network;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Settings > Network shares (spec/30): servers with user name; the password is written to Windows Credential Manager and never shown again.
/// </summary>
public sealed partial class NetworkSharesViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly NetworkSharesService _network;
    private readonly IShellLauncher _shell;

    public NetworkSharesViewModel(SettingsService settings, NetworkSharesService network, IShellLauncher shell)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        Reload();
        settings.Changed += (_, _) => Reload();
    }

    public ObservableCollection<NetworkShareEntry> Servers { get; } = [];

    /// <summary>Off: network disks get the normal analysis timeout.</summary>
    [ObservableProperty]
    public partial bool ForceAnalysisTimeout { get; set; }

    /// <summary>Seconds, from 0 to 50 in steps of 0.5; 0 = files on network disks are not analysed.</summary>
    [ObservableProperty]
    public partial decimal? AnalysisTimeoutSeconds { get; set; }

    [ObservableProperty]
    public partial bool HasServers { get; private set; }

    [ObservableProperty]
    public partial string ServerText { get; set; } = "";

    [ObservableProperty]
    public partial string UserText { get; set; } = "";

    /// <summary>Typed password: sent to Windows on Save, then cleared. Never stored by the app.</summary>
    [ObservableProperty]
    public partial string PasswordText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>What is running while <see cref="IsBusy"/> (shown next to an animated bar, spec/20 busy feedback).</summary>
    [ObservableProperty]
    public partial string BusyText { get; private set; } = "";

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsMessageError { get; private set; }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!TryReadForm(out var server))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(UserText))
        {
            Show("Type the user name for this server.", error: true);
            return;
        }

        // An empty box means the account has no password, like the Windows login prompt (requests 9: a server that asks for a login
        // to an account without a password)
        await RunAsync($"Saving the login for {server} in Windows Credential Manager...", async () =>
        {
            var result = await _network.SaveAsync(server, UserText.Trim(), PasswordText);
            if (result.Success)
            {
                PasswordText = "";
            }

            return result;
        });
    }

    /// <summary>
    /// Tests the typed user name and password. An empty password box is "no password" (requests 9), except for the user name already
    /// saved for this server, whose saved login is tested; without a user name, the login Windows has for the server is tested.
    /// </summary>
    [RelayCommand]
    private async Task TestAsync()
    {
        if (!TryReadForm(out var server))
        {
            return;
        }

        var user = UserText.Trim();
        var saved = Servers.Any(e => string.Equals(e.Server, server, StringComparison.OrdinalIgnoreCase) && string.Equals(e.UserName, user, StringComparison.OrdinalIgnoreCase));
        var typed = user.Length > 0 && (PasswordText.Length > 0 || !saved);
        await RunAsync($"Testing the connection to {server}... (a server that does not answer can take a while)", () => _network.TestAsync(server, typed ? user : null, typed ? PasswordText : null));
    }

    /// <summary>Opens a Command Prompt window with <c>ping -t</c> to the server in the form (the user closes it, or stops it with Ctrl+C).</summary>
    [RelayCommand]
    private void Ping()
    {
        if (!TryReadForm(out var server))
        {
            return;
        }

        if (!ShellLauncher.IsSafePingHost(server))
        {
            Show($"\"{server}\" cannot be pinged: use the computer name or IP address only.", error: true);
            return;
        }

        if (_shell.OpenPingWindow(server))
        {
            Show($"Ping to {server} runs in its own window: press Ctrl+C there to stop it, then close the window.", error: false);
        }
        else
        {
            Show("Could not open the Command Prompt window for ping. See the log for details.", error: true);
        }
    }

    [RelayCommand]
    private async Task RemoveAsync(NetworkShareEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        await RunAsync($"Removing {entry.Server} and its Windows login...", () => _network.RemoveAsync(entry.Server));
    }

    /// <summary>Puts an entry in the form to change its user name or password.</summary>
    [RelayCommand]
    private void Edit(NetworkShareEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        ServerText = entry.Server;
        UserText = entry.UserName;
        PasswordText = "";
        Show($"Type the new password for {entry.Server} and press Save (empty: no password).", error: false);
    }

    private bool TryReadForm(out string server)
    {
        var parsed = ImportPathParser.ParseServer(ServerText, out var error);
        if (parsed is null)
        {
            server = "";
            Show(error!, error: true);
            return false;
        }

        server = parsed;
        ServerText = parsed;
        return true;
    }

    private async Task RunAsync(string busyText, Func<Task<ConnectResult>> action)
    {
        IsBusy = true;
        BusyText = busyText;
        Show("", error: false);
        try
        {
            var result = await action();
            Show(result.Message, error: !result.Success);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Show(string message, bool error)
    {
        Message = message;
        IsMessageError = error;
    }

    partial void OnForceAnalysisTimeoutChanged(bool value) => SaveAnalysisTimeout();

    partial void OnAnalysisTimeoutSecondsChanged(decimal? value) => SaveAnalysisTimeout();

    private void SaveAnalysisTimeout()
    {
        var shares = _settings.Current.NetworkShares;
        var seconds = (ForceAnalysisTimeout, AnalysisTimeoutSeconds) switch
        {
            (false, _) => NetworkShareSettings.DefaultAnalysisTimeoutSeconds,
            (true, { } typed) => NetworkShareSettings.NormalizeAnalysisTimeout((double)typed),
            _ => shares.AnalysisTimeoutSeconds,
        };
        if (shares.ForceAnalysisTimeout != ForceAnalysisTimeout || !shares.AnalysisTimeoutSeconds.Equals(seconds))
        {
            _settings.Update(s => s with { NetworkShares = s.NetworkShares with { ForceAnalysisTimeout = ForceAnalysisTimeout, AnalysisTimeoutSeconds = seconds } });
        }

        // The box shows what is in force: an emptied box or a value off the step comes back corrected
        AnalysisTimeoutSeconds = (decimal)seconds;
    }

    private void Reload()
    {
        var shares = _settings.Current.NetworkShares;
        ForceAnalysisTimeout = shares.ForceAnalysisTimeout;
        AnalysisTimeoutSeconds = (decimal)shares.AnalysisTimeoutSeconds;
        var current = _network.Servers;
        if (current.SequenceEqual(Servers))
        {
            return;
        }

        Servers.Clear();
        foreach (var entry in current)
        {
            Servers.Add(entry);
        }

        HasServers = Servers.Count > 0;
    }
}
