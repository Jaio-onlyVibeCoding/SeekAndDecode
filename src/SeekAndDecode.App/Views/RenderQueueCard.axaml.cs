using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The queue card of the Render Queue panel (spec/60 "Queue ordering"), on the Files and Timecoder pages: multi-selection kept by the view
/// model, drag and drop with an insertion line.
/// </summary>
public partial class RenderQueueCard : UserControl
{
    private const double JobDragThreshold = 6;
    private Point? _jobDragStart;
    private bool _jobDragging;
    private RenderQueueViewModel? _queueVm;

    /// <summary>The text of an empty queue: what to do on this page (decision M5d-6).</summary>
    public static readonly StyledProperty<string> EmptyTextProperty =
        AvaloniaProperty.Register<RenderQueueCard, string>(nameof(EmptyText), "No jobs. Add files with Convert, choose the options, press Add to queue, then Start.");

    public RenderQueueCard()
    {
        InitializeComponent();
        InitJobList();
    }

    public string EmptyText
    {
        get => GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    private void InitJobList()
    {
        JobList.AddHandler(PointerPressedEvent, OnJobPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        JobList.AddHandler(PointerMovedEvent, OnJobMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        JobList.AddHandler(PointerReleasedEvent, OnJobReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        JobList.AddHandler(PointerCaptureLostEvent, (_, _) => EndJobDrag());
        QueueCard.AddHandler(PointerPressedEvent, OnQueueCardPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        DataContextChanged += (_, _) => FollowQueueViewModel();
        FollowQueueViewModel();
    }

    /// <summary>A click on an empty part of the Queue card (not a job, a button or a scroll bar) clears the selection (decision M5-11).</summary>
    private void OnQueueCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(QueueCard).Properties.IsLeftButtonPressed || e.Source is not Visual source
            || source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null
            || source.FindAncestorOfType<Button>(includeSelf: true) is not null
            || source.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) is not null
            || JobList.SelectedItems is not { Count: > 0 } selected)
        {
            return;
        }

        selected.Clear();
    }

    private void FollowQueueViewModel()
    {
        if (_queueVm is not null)
        {
            _queueVm.JobsSynced -= OnJobsSynced;
        }

        _queueVm = DataContext as RenderQueueViewModel;
        if (_queueVm is not null)
        {
            _queueVm.JobsSynced += OnJobsSynced;
        }
    }

    private void OnJobSelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        _queueVm?.SetSelectedJobs(JobList.SelectedItems?.OfType<QueueItemViewModel>() ?? []);

    /// <summary>After a move the list control lost the selection of the moved jobs: select them again.</summary>
    private void OnJobsSynced()
    {
        if (_queueVm is not { } vm || JobList.SelectedItems is not { } shown)
        {
            return;
        }

        var wanted = vm.SelectedJobs.ToList();
        if (shown.Count == wanted.Count && wanted.All(shown.Contains))
        {
            return;
        }

        shown.Clear();
        foreach (var job in wanted)
        {
            shown.Add(job);
        }
    }

    private void OnJobPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(JobList);
        var item = JobItemAt(e);
        _jobDragStart = point.Properties.IsLeftButtonPressed && e.Source is not Button && item?.DataContext is QueueItemViewModel { IsLocked: false }
            ? point.Position
            : null;
        _jobDragging = false;
    }

    private void OnJobMoved(object? sender, PointerEventArgs e)
    {
        if (_jobDragStart is not { } start || !e.GetCurrentPoint(JobList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = e.GetPosition(JobList);
        if (!_jobDragging && Math.Abs(position.Y - start.Y) < JobDragThreshold)
        {
            return;
        }

        _jobDragging = true;
        ShowJobDropMarker(InsertIndexAt(e));
    }

    private void OnJobReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_jobDragging && _queueVm is { } vm)
        {
            var index = InsertIndexAt(e);
            EndJobDrag();
            if (index >= 0)
            {
                vm.MoveSelectedTo(index);
            }

            e.Handled = true;
            return;
        }

        EndJobDrag();
    }

    private void EndJobDrag()
    {
        _jobDragStart = null;
        _jobDragging = false;
        JobDropMarker.IsVisible = false;
    }

    private ListBoxItem? JobItemAt(PointerEventArgs e)
    {
        var hit = JobList.InputHitTest(e.GetPosition(JobList)) as Visual;
        return hit as ListBoxItem ?? hit?.FindAncestorOfType<ListBoxItem>();
    }

    /// <summary>The job the dragged ones go before: the row under the pointer, or the next one when the pointer is in its lower half.</summary>
    private int InsertIndexAt(PointerEventArgs e)
    {
        if (JobItemAt(e) is not { } item)
        {
            return e.GetPosition(JobList).Y > 0 ? JobList.ItemCount : -1;
        }

        var index = JobList.IndexFromContainer(item);
        var inItem = e.GetPosition(item);
        return inItem.Y > item.Bounds.Height / 2 ? index + 1 : index;
    }

    private void ShowJobDropMarker(int index)
    {
        if (index < 0)
        {
            JobDropMarker.IsVisible = false;
            return;
        }

        var after = index >= JobList.ItemCount;
        var container = JobList.ContainerFromIndex(after ? JobList.ItemCount - 1 : index);
        var top = container?.TranslatePoint(new Point(0, after ? container.Bounds.Height : 0), JobDropLayer)?.Y;
        if (top is not { } y)
        {
            JobDropMarker.IsVisible = false;
            return;
        }

        Canvas.SetTop(JobDropMarker, Math.Max(0, y - 1));
        JobDropMarker.Width = JobList.Bounds.Width;
        JobDropMarker.IsVisible = true;
    }
}
