using Avalonia.Controls;
using Avalonia.Input;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

/// <summary>
/// Tells the game the size of the panel in device pixels and shows its picture 1:1 (decision M6-10), turns clicks into device pixels and
/// keeps the keys while it has the focus, so the shortcuts of the app do not fire; Esc gives the focus back (spec/90).
/// </summary>
public partial class MinigamePanelView : UserControl
{
    private MinigamePanelViewModel? _viewModel;

    public MinigamePanelView()
    {
        InitializeComponent();
        MinigameSurface.SizeChanged += (_, _) => Fit();
        MinigameImage.PointerPressed += OnPointerPressed;
        MinigameSurface.AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>Esc in the panel: where the focus goes back to (the file list).</summary>
    public event EventHandler? FocusReturned;

    /// <summary>Device pixels per layout unit (the Windows display scaling).</summary>
    public double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.FrameChanged -= OnFrameChanged;
        }

        _viewModel = DataContext as MinigamePanelViewModel;
        if (_viewModel is not null)
        {
            _viewModel.FrameChanged += OnFrameChanged;
            Fit();
        }
    }

    private void OnFrameChanged(object? sender, EventArgs e)
    {
        ShowOneToOne();
        MinigameImage.InvalidateVisual();
    }

    private void Fit()
    {
        var size = MinigameSurface.Bounds.Size;
        if (size.Width > 0 && size.Height > 0)
        {
            _viewModel?.Resize((int)Math.Floor(size.Width * Scale), (int)Math.Floor((size.Height - MinigameImage.Margin.Top) * Scale));
        }

        ShowOneToOne();
    }

    /// <summary>One pixel of the picture on one pixel of the screen: no blur, whatever the display scaling.</summary>
    private void ShowOneToOne()
    {
        if (_viewModel?.Frame is { } frame)
        {
            MinigameImage.Width = frame.PixelSize.Width / Scale;
            MinigameImage.Height = frame.PixelSize.Height / Scale;
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        MinigameSurface.Focus();
        if (!e.GetCurrentPoint(MinigameImage).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(MinigameImage);
        _viewModel?.Click((int)(point.X * Scale), (int)(point.Y * Scale));
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            FocusReturned?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Key != Key.Tab)
        {
            _viewModel?.Key(e.Key.ToString());
        }
        else
        {
            return;
        }

        e.Handled = true;
    }
}
