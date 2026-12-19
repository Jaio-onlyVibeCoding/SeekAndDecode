using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The zoom of the Cutter's bar (decision M5f-10): - / + around the cursor, Fit for the whole file, Ctrl+wheel around the pointer, a scroll bar
/// when zoomed in, and the view follows the cursor when it leaves it.
/// </summary>
public sealed partial class CutterPageViewModel
{
    private CutView _view;

    /// <summary>The first second the bar shows.</summary>
    public double ViewStart
    {
        get => _view.Start;
        set => SetView(_view with { Start = value });
    }

    /// <summary>Seconds the bar shows (the whole file when not zoomed).</summary>
    public double ViewLength => _view.Length;

    public bool IsZoomed => CutZoom.IsZoomed(_view, Duration);

    /// <summary>The scroll bar's end: the last first second.</summary>
    public double ScrollMaximum => Math.Max(0, Duration - _view.Length);

    /// <summary>"00:01:00:00 to 00:01:10:00" while zoomed in, for the zoom row.</summary>
    public string ViewText => IsZoomed && Source is { } source ? $"{CutterPage.Time(_view.Start, source)} to {CutterPage.Time(_view.End, source)}" : "";

    /// <summary>Ctrl+wheel on the bar: zooms keeping <paramref name="anchor"/> under the pointer.</summary>
    public void ZoomAround(double anchor, double factor) => SetView(CutZoom.ZoomAt(_view, Duration, anchor, factor));

    [RelayCommand(CanExecute = nameof(CanZoomIn))]
    private void ZoomIn() => ZoomAround(Position, CutZoom.ButtonFactor);

    private bool CanZoomIn() => Duration > CutZoom.MinLength && _view.Length > CutZoom.MinLength + 1e-9;

    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ZoomOut() => ZoomAround(Position, 1 / CutZoom.ButtonFactor);

    private bool CanZoomOut() => IsZoomed;

    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ZoomFit() => SetView(CutZoom.Fit(Duration));

    /// <summary>
    /// A new file: the whole of it. A video whose frame index finds it a little longer keeps a zoomed view (the bar showing the whole file goes on
    /// showing the whole file).
    /// </summary>
    partial void OnDurationChanged(double oldValue, double newValue) =>
        SetView(oldValue > 0 && CutZoom.IsZoomed(_view, oldValue) ? CutZoom.Clamp(_view, newValue) : CutZoom.Fit(newValue));

    /// <summary>The cursor left the view (keys, the sound, Go to): the view turns a page.</summary>
    partial void OnPositionChanged(double value)
    {
        if (IsZoomed)
        {
            SetView(CutZoom.Follow(_view, Duration, value));
        }
    }

    private void SetView(CutView view)
    {
        view = CutZoom.Clamp(view, Duration);
        if (view == _view)
        {
            return;
        }

        _view = view;
        OnPropertyChanged(nameof(ViewStart));
        OnPropertyChanged(nameof(ViewLength));
        OnPropertyChanged(nameof(IsZoomed));
        OnPropertyChanged(nameof(ScrollMaximum));
        OnPropertyChanged(nameof(ViewText));
        ZoomInCommand.NotifyCanExecuteChanged();
        ZoomOutCommand.NotifyCanExecuteChanged();
        ZoomFitCommand.NotifyCanExecuteChanged();
    }
}
