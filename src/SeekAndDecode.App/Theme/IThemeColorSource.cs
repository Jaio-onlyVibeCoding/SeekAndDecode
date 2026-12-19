using Avalonia;
using Avalonia.Platform;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.Theme;

/// <summary>Provides the theme colour of the sidebar artwork and tells when it changes (spec/25).</summary>
public interface IThemeColorSource
{
    Rgb Current { get; }

    /// <summary>Raised on the UI thread when <see cref="Current"/> changes.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// The Windows accent colour from the Avalonia platform settings, followed while the app runs. Reading it is guarded: any failure
/// gives the fallback colour (spec/25) and is logged once.
/// </summary>
public sealed class PlatformAccentColorSource : IThemeColorSource
{
    private readonly IAppLog _log;
    private readonly IPlatformSettings? _platform;
    private bool _warned;

    public PlatformAccentColorSource(IAppLog log)
    {
        _log = log;
        try
        {
            _platform = Application.Current?.PlatformSettings;
            if (_platform is not null)
            {
                _platform.ColorValuesChanged += OnColorValuesChanged;
            }
        }
#pragma warning disable CA1031 // Decorative feature: a platform failure must only cost the accent colour (spec/25)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Warn(ex);
        }

        Current = Read();
    }

    public Rgb Current { get; private set; }

    public event EventHandler? Changed;

    private void OnColorValuesChanged(object? sender, PlatformColorValues e)
    {
        var color = Read();
        if (color != Current)
        {
            Current = color;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private Rgb Read()
    {
        try
        {
            if (_platform?.GetColorValues() is { } values)
            {
                var c = values.AccentColor1;
                if (c.A > 0)
                {
                    return new Rgb(c.R, c.G, c.B);
                }
            }
        }
#pragma warning disable CA1031 // See above
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Warn(ex);
        }

        return ThemeColors.Fallback;
    }

    private void Warn(Exception ex)
    {
        if (!_warned)
        {
            _warned = true;
            _log.Warn("Windows accent colour unavailable; using the fallback theme colour.", ex);
        }
    }
}

/// <summary>
/// The theme colour chosen in Settings > Appearance (spec/25): the Windows accent colour (followed live) or the custom colour.
/// Raises <see cref="Changed"/> only when the resulting colour really changes.
/// </summary>
public sealed class SettingsThemeColorSource : IThemeColorSource
{
    private readonly SettingsService _settings;
    private readonly IThemeColorSource _accent;

    public SettingsThemeColorSource(SettingsService settings, IThemeColorSource accent)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _accent = accent ?? throw new ArgumentNullException(nameof(accent));
        Current = Resolve();
        _settings.Changed += (_, _) => Refresh();
        _accent.Changed += (_, _) => Refresh();
    }

    public Rgb Current { get; private set; }

    public event EventHandler? Changed;

    private Rgb Resolve()
    {
        var theme = _settings.Current.Ui.Theme;
        return theme.Mode == ThemeColorMode.Custom ? theme.GetCustomColor() : _accent.Current;
    }

    private void Refresh()
    {
        var color = Resolve();
        if (color != Current)
        {
            Current = color;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>A fixed colour (tests, screenshot baselines).</summary>
public sealed class FixedThemeColorSource(Rgb color) : IThemeColorSource
{
    public Rgb Current { get; private set; } = color;

    public event EventHandler? Changed;

    public void Set(Rgb color)
    {
        Current = color;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
