using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Network;

namespace SeekAndDecode.App.Services;

/// <summary>Handle of the main window, used as owner of the Windows login prompt.</summary>
public interface IOwnerWindow
{
    IntPtr Handle { get; }
}

public sealed class MainOwnerWindow : IOwnerWindow
{
    public IntPtr Handle =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: Window window }
            ? window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero
            : IntPtr.Zero;
}

/// <summary>
/// Settings > Network shares and the login prompt (spec/30). Passwords go only to Windows Credential Manager; the settings keep
/// server and user name. All Windows calls run on background threads (they can wait for the network). Never throws.
/// </summary>
public sealed class NetworkSharesService(
    SettingsService settings, INetworkCredentialStore store, INetworkConnector connector, IOwnerWindow owner, IAppLog log)
{
    public IReadOnlyList<NetworkShareEntry> Servers => settings.Current.NetworkShares.Servers;

    /// <summary>Stores the password in Windows and server + user name in the settings (replacing an entry for the same server).</summary>
    public async Task<ConnectResult> SaveAsync(string server, string userName, string password)
    {
        try
        {
            await Task.Run(() => store.Save(server, userName, password)).ConfigureAwait(true);
            Remember(server, userName);
            log.Info($"Network share credential saved for {server} (user {userName})");
            return ConnectResult.Ok(password.Length == 0
                ? $"Saved with no password. Windows will log in to {server} as {userName}."
                : $"Saved. Windows will log in to {server} as {userName}.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException)
        {
            log.Warn($"Saving the credential for {server} failed", ex);
            return ConnectResult.Fail($"Could not save the password: {ex.Message}");
        }
    }

    /// <summary>Deletes the Windows credential and the settings entry.</summary>
    public async Task<ConnectResult> RemoveAsync(string server)
    {
        try
        {
            await Task.Run(() => store.Delete(server)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException)
        {
            log.Warn($"Deleting the credential for {server} failed", ex);
            return ConnectResult.Fail($"Could not delete the saved password: {ex.Message}");
        }
        finally
        {
            settings.Update(s => s with
            {
                NetworkShares = s.NetworkShares with
                {
                    Servers = new EquatableArray<NetworkShareEntry>(
                        s.NetworkShares.Servers.Where(e => !string.Equals(e.Server, server, StringComparison.OrdinalIgnoreCase))),
                },
            });
        }

        log.Info($"Network share credential removed for {server}");
        return ConnectResult.Ok($"Removed {server}.");
    }

    public Task<ConnectResult> TestAsync(string server, string? userName, string? password) =>
        RunBlocking(() => connector.TestConnection(server, userName, password), $"Test connection to {server}");

    /// <summary>
    /// Shows the standard Windows login prompt for <paramref name="shareRoot"/>. When Windows remembered the credential,
    /// the server is added to Settings > Network shares.
    /// </summary>
    public async Task<ConnectResult> PromptLoginAsync(string shareRoot)
    {
        var handle = owner.Handle;
        var result = await RunBlocking(() => connector.PromptLogin(shareRoot, handle), $"Login prompt for {shareRoot}").ConfigureAwait(true);
        if (result.Success && ImportPathParser.ParseServer(shareRoot, out _) is { } server)
        {
            try
            {
                var user = await Task.Run(() => store.GetUserName(server)).ConfigureAwait(true);
                if (user is not null)
                {
                    Remember(server, user);
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException)
            {
                log.Warn($"Reading the saved user name for {server} failed", ex);
            }
        }

        return result;
    }

    private void Remember(string server, string userName) =>
        settings.Update(s => s with
        {
            NetworkShares = s.NetworkShares with
            {
                Servers = new EquatableArray<NetworkShareEntry>(
                    s.NetworkShares.Servers
                        .Where(e => !string.Equals(e.Server, server, StringComparison.OrdinalIgnoreCase))
                        .Append(new NetworkShareEntry(server, userName))
                        .OrderBy(e => e.Server, StringComparer.OrdinalIgnoreCase)),
            },
        });

    private async Task<ConnectResult> RunBlocking(Func<ConnectResult> call, string what)
    {
        try
        {
            var result = await Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                .ConfigureAwait(true);
            log.Info($"{what}: {(result.Success ? "ok" : result.Cancelled ? "cancelled" : result.Message)}");
            return result;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException or DllNotFoundException or EntryPointNotFoundException)
        {
            log.Warn($"{what} failed", ex);
            return ConnectResult.Fail(ex.Message);
        }
    }
}
