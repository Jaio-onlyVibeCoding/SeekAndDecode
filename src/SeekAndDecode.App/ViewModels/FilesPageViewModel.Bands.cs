using System.ComponentModel;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The rows that open under the top bar of the Files window (requests 9): Toolbar, Name alerts, Watch folders, Filter, in this order.
/// A theme-coloured line runs under the last open row (or under the top bar when none is open); between two open rows the line is dashed.
/// </summary>
public partial class FilesPageViewModel
{
    private static readonly HashSet<string> BandNames = new(StringComparer.Ordinal)
    {
        nameof(ShowFunctionsToolbar), nameof(AlertsEnabled), nameof(ShowWatchPanel), nameof(ShowFilterBar),
    };

    /// <summary>The Name alerts row belongs to the Toolbar row: it closes with it (requests 9), the alerts stay on.</summary>
    public bool ShowAlertsRow => AlertsEnabled && ShowFunctionsToolbar;

    /// <summary>The dashed line above the Name alerts row: the Toolbar row is always open above it.</summary>
    public bool DashBeforeAlerts => ShowAlertsRow;

    /// <summary>The dashed line above the Watch folders panel: a row is open above it.</summary>
    public bool DashBeforeWatch => ShowWatchPanel && ShowFunctionsToolbar;

    /// <summary>The dashed line above the Filter row: a row is open above it.</summary>
    public bool DashBeforeFilter => ShowFilterBar && (ShowFunctionsToolbar || ShowWatchPanel);

    /// <summary>At least one row is open: a grey line under the top bar; the theme-coloured line is always under the last row.</summary>
    public bool AnyBandOpen => ShowFunctionsToolbar || ShowWatchPanel || ShowFilterBar;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && BandNames.Contains(name))
        {
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(ShowAlertsRow)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(DashBeforeAlerts)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(DashBeforeWatch)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(DashBeforeFilter)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(AnyBandOpen)));
        }
    }
}
