using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Pixelmap;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Pixelmap Builder page (spec/20): Display Builder (spec/55) or Screen Builder (spec/56), chosen with the sub-items under the sidebar item.
/// </summary>
public sealed partial class MapBuilderPageViewModel : PageViewModel
{
    private readonly SettingsService _settings;

    public MapBuilderPageViewModel(SettingsService settings, IAppLog log, IPatternExporter? exporter = null, PixelmapServices? services = null, IShellLauncher? shell = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Display = new DisplayBuilderViewModel(settings, exporter, services, shell, log);
        Screen = new ScreenBuilderViewModel(settings, exporter, services, shell, log);
        SelectedTab = _settings.Current.MapBuilder.LastTab;
        _settings.Reset += (_, _) => SelectedTab = _settings.Current.MapBuilder.LastTab;
    }

    public override string Title => "Pixelmap Builder";

    public DisplayBuilderViewModel Display { get; }

    public ScreenBuilderViewModel Screen { get; }

    /// <summary>The tool shown; remembered in settings.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTitle), nameof(IsDisplay), nameof(IsScreen))]
    public partial MapBuilderTab SelectedTab { get; set; }

    public bool IsDisplay => SelectedTab == MapBuilderTab.Display;

    public string ToolTitle => SelectedTab == MapBuilderTab.Display ? "Display Builder" : "Screen Builder";

    public bool IsScreen => SelectedTab == MapBuilderTab.Screen;

    partial void OnSelectedTabChanged(MapBuilderTab value) =>
        _settings.Update(s => s with { MapBuilder = s.MapBuilder with { LastTab = value } });
}
