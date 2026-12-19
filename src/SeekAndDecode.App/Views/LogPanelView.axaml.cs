using Avalonia.Controls;
using Avalonia.Threading;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

/// <summary>
/// Log panel view: follows new entries while the list is scrolled to the bottom; once the user scrolls up it stays where it is, so the
/// log can be read while the app keeps writing (spec/70 "Log panel").
/// </summary>
public partial class LogPanelView : UserControl
{
    private LogPanelViewModel? _viewModel;
    private ScrollViewer? _scroller;
    private bool _follow = true;

    public LogPanelView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as LogPanelViewModel);
        LogList.TemplateApplied += (_, _) =>
        {
            _scroller = LogList.Scroll as ScrollViewer;
            if (_scroller is not null)
            {
                _scroller.ScrollChanged += OnScrollChanged;
            }
        };
    }

    /// <summary>True while new entries scroll into view (the list is at the bottom).</summary>
    public bool IsFollowing => _follow;

    /// <summary>Shows the newest entries and follows again (the panel was just shown, docked or in its own window).</summary>
    public void FollowToEnd()
    {
        _follow = true;
        Dispatcher.UIThread.Post(() => (_scroller ?? LogList.Scroll as ScrollViewer)?.ScrollToEnd(), DispatcherPriority.Background);
    }

    private void Attach(LogPanelViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.EntriesAppended -= OnEntriesAppended;
        }

        _viewModel = viewModel;
        if (_viewModel is not null)
        {
            _viewModel.EntriesAppended += OnEntriesAppended;
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_scroller is null)
        {
            return;
        }

        // The list grew or was laid out again (new entries, panel shown, resized): while following, stay at the bottom
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
        {
            if (_follow)
            {
                _scroller.ScrollToEnd();
            }

            return;
        }

        // Only a move made by the user changes the mode
        if (e.OffsetDelta.Y == 0)
        {
            return;
        }

        _follow = _scroller.Offset.Y >= _scroller.Extent.Height - _scroller.Viewport.Height - 4;
    }

    private void OnEntriesAppended(object? sender, EventArgs e)
    {
        if (_follow)
        {
            Dispatcher.UIThread.Post(() => _scroller?.ScrollToEnd(), DispatcherPriority.Background);
        }
    }
}
