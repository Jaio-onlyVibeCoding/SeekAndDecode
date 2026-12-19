using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The Frame viewer window (spec/50). Keys: Home, Left, Right, End step (not while typing in a field), F11 full screen, Esc closes a panel or
/// leaves full screen, Ctrl+E export. The timeline previews while dragged and lands on the exact frame when released or clicked.
/// </summary>
public partial class FrameViewerWindow : Window
{
    private readonly FrameViewerViewModel? _viewModel;

    /// <summary>Designer / XAML loader only.</summary>
    public FrameViewerWindow() => InitializeComponent();

    public FrameViewerWindow(FrameViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelChanged;
        Closed += (_, _) => viewModel.PropertyChanged -= OnViewModelChanged;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        WireTimeline(Timeline, viewModel.BeginScrub, viewModel.Scrub, viewModel.CommitTimeline);
        WireTimeline(TimelineA, () => viewModel.BeginScrubSide(viewModel.A), s => viewModel.ScrubSide(viewModel.A, s), s => viewModel.CommitSide(viewModel.A, s));
        WireTimeline(TimelineB, () => viewModel.BeginScrubSide(viewModel.B), s => viewModel.ScrubSide(viewModel.B, s), s => viewModel.CommitSide(viewModel.B, s));
    }

    /// <summary>Pressed: a drag begins with a quick look; moved while pressed: a quick look; released or capture lost: the exact frame.</summary>
    private static void WireTimeline(TimelineBar timeline, Action begin, Action<double> scrub, Action<double> commit)
    {
        timeline.DragStarted += (_, seconds) =>
        {
            begin();
            scrub(seconds);
        };
        timeline.Dragged += (_, seconds) => scrub(seconds);
        timeline.DragEnded += (_, seconds) => commit(seconds);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FrameViewerViewModel.IsFullScreen) && _viewModel is not null)
        {
            WindowState = _viewModel.IsFullScreen ? WindowState.FullScreen : WindowState.Normal;
        }
        else if (e.PropertyName == nameof(FrameViewerViewModel.IsPickingB) && _viewModel is { IsPickingB: true })
        {
            PickFilterBox.Focus();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } vm)
        {
            return;
        }

        var typing = e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox;
        switch (e.Key)
        {
            case Key.F11:
                vm.IsFullScreen = !vm.IsFullScreen;
                e.Handled = true;
                return;
            case Key.Escape:
                e.Handled = vm.Escape();
                return;
            case Key.E when e.KeyModifiers == KeyModifiers.Control:
                vm.OpenExportCommand.Execute(null);
                e.Handled = true;
                return;
        }

        if (typing || vm.IsPickingB || vm.IsExportOpen || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        FrameStep? step = e.Key switch
        {
            Key.Home => FrameStep.First,
            Key.Left => FrameStep.Previous,
            Key.Right => FrameStep.Next,
            Key.End => FrameStep.Last,
            _ => null,
        };
        if (step is { } s)
        {
            if (s != FrameStep.Last || vm.CanGoLast)
            {
                vm.Step(s);
            }

            e.Handled = true;
        }
    }
}
