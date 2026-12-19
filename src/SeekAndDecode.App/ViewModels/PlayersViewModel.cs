using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Tools;

namespace SeekAndDecode.App.ViewModels;

/// <summary>One line of Settings > Players and MediaInfo: what an extension plays with (spec/50).</summary>
public sealed partial class PlayerOverrideViewModel(PlayersViewModel owner, PlayerOverride value) : ObservableObject
{
    [ObservableProperty]
    public partial string Extension { get; set; } = value.Extension;

    [ObservableProperty]
    public partial string PlayerPath { get; set; } = value.PlayerPath;

    [ObservableProperty]
    public partial string Arguments { get; set; } = value.Arguments;

    /// <summary>Off: files of this type have no player action.</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; } = !value.Disabled;

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    public PlayerOverride ToSetting() => new(Extension, PlayerPath, Arguments, !IsOn);

    partial void OnExtensionChanged(string value) => owner.Save();

    partial void OnPlayerPathChanged(string value) => owner.Save();

    partial void OnArgumentsChanged(string value) => owner.Save();

    partial void OnIsOnChanged(bool value) => owner.Save();
}

/// <summary>Settings > Players and MediaInfo (spec/50): saved at every change, like the other sections. The rows of the list follow by themselves.</summary>
public sealed partial class PlayersViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ExternalToolsService _tools;
    private readonly IImportPicker _picker;
    private bool _loading;

    public PlayersViewModel(SettingsService settings, ExternalToolsService tools, IImportPicker picker)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _picker = picker ?? throw new ArgumentNullException(nameof(picker));
        _tools.Changed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshStatus);
        Load();
    }

    [ObservableProperty]
    public partial string DefaultPlayerPath { get; set; } = "";

    [ObservableProperty]
    public partial string DefaultPlayerArguments { get; set; } = "";

    [ObservableProperty]
    public partial string MediaInfoPath { get; set; } = "";

    /// <summary>What the player box means now: the bundled mpv, or that the program is not there.</summary>
    [ObservableProperty]
    public partial string DefaultPlayerStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsDefaultPlayerMissing { get; private set; }

    [ObservableProperty]
    public partial string MediaInfoStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsMediaInfoMissing { get; private set; }

    public ObservableCollection<PlayerOverrideViewModel> Overrides { get; } = [];

    partial void OnDefaultPlayerPathChanged(string value) => Save();

    partial void OnDefaultPlayerArgumentsChanged(string value) => Save();

    partial void OnMediaInfoPathChanged(string value) => Save();

    public void Load()
    {
        _loading = true;
        var players = _settings.Current.Players;
        DefaultPlayerPath = players.DefaultPlayerPath;
        DefaultPlayerArguments = players.DefaultPlayerArguments;
        MediaInfoPath = players.MediaInfoPath;
        Overrides.Clear();
        foreach (var entry in players.Overrides)
        {
            Overrides.Add(new PlayerOverrideViewModel(this, entry));
        }

        _loading = false;
        RefreshStatus();
    }

    /// <summary>A line with no extension yet is not saved, and stays on the screen until it has one.</summary>
    internal void Save()
    {
        if (_loading)
        {
            return;
        }

        _settings.Update(s => s with
        {
            Players = new PlayerSettings
            {
                DefaultPlayerPath = DefaultPlayerPath,
                DefaultPlayerArguments = DefaultPlayerArguments,
                MediaInfoPath = MediaInfoPath,
                Overrides = new EquatableArray<PlayerOverride>(Overrides.Select(o => o.ToSetting())),
            }.Normalized(),
        });
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var current = _tools.Current;
        var path = _settings.Current.Players.DefaultPlayerPath;
        var waiting = current.Players != _settings.Current.Players;
        IsDefaultPlayerMissing = !waiting && path.Length > 0 && !current.Available.FoundPrograms.Contains(path);
        DefaultPlayerStatus = path.Length == 0 ? "The bundled mpv is used." : IsDefaultPlayerMissing ? $"Player not found: {path}" : "";
        var mediaInfo = ExternalActions.MediaInfo(current.Players, current.Available);
        IsMediaInfoMissing = !waiting && !mediaInfo.IsEnabled;
        MediaInfoStatus = waiting ? "" : current.Available.IsBundledMediaInfo ? "The bundled MediaInfo is used." : mediaInfo.IsEnabled ? $"Using {current.Available.MediaInfoPath}" : mediaInfo.Tip;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Overrides)
        {
            var extension = PlayerSettings.CleanExtension(line.Extension);
            var clean = line.PlayerPath.Trim().Trim('"').Trim();
            line.Status = line.Extension.Trim().Length > 0 && extension.Length == 0 ? "Not saved: write one extension, for example mov"
                : extension.Length > 0 && !seen.Add(extension) ? $"Not saved: .{extension} is already above"
                : !waiting && extension.Length > 0 && clean.Length > 0 && !current.Available.FoundPrograms.Contains(clean) ? $"Player not found: {clean}"
                : "";
        }
    }

    [RelayCommand]
    private void AddOverride() => Overrides.Add(new PlayerOverrideViewModel(this, new PlayerOverride("")));

    [RelayCommand]
    private void RemoveOverride(PlayerOverrideViewModel? line)
    {
        if (line is not null && Overrides.Remove(line))
        {
            Save();
        }
    }

    [RelayCommand]
    private async Task BrowseDefaultPlayerAsync()
    {
        if (await _picker.PickProgramAsync("Choose the default player").ConfigureAwait(true) is { } program)
        {
            DefaultPlayerPath = program;
        }
    }

    [RelayCommand]
    private async Task BrowseOverrideAsync(PlayerOverrideViewModel? line)
    {
        if (line is not null && await _picker.PickProgramAsync($"Choose the player for .{line.Extension} files").ConfigureAwait(true) is { } program)
        {
            line.PlayerPath = program;
        }
    }

    [RelayCommand]
    private async Task BrowseMediaInfoAsync()
    {
        if (await _picker.PickProgramAsync("Choose MediaInfo").ConfigureAwait(true) is { } program)
        {
            MediaInfoPath = program;
        }
    }

    /// <summary>mpv for everything, MediaInfo found by itself (spec/50).</summary>
    [RelayCommand]
    private void ResetPlayers()
    {
        _settings.Update(s => s with { Players = new PlayerSettings() });
        Load();
    }
}
