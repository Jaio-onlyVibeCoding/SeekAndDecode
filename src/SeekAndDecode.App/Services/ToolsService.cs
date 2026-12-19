using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.App.Services;

public enum ToolsPhase
{
    Preparing,
    Ready,
    Problem,
}

public sealed record ToolsState(ToolsPhase Phase, ToolPreparation? Preparation, SelfCheckReport? Report)
{
    public static ToolsState Preparing { get; } = new(ToolsPhase.Preparing, null, null);

    public ToolPaths? Paths => Preparation?.Paths;
}

/// <summary>ffmpeg availability for the whole app (extraction + self-check), shown in the status bar and in Diagnostics.</summary>
public interface IToolsService
{
    ToolsState State { get; }

    /// <summary>May be raised on a background thread; UI subscribers marshal to the UI thread.</summary>
    event EventHandler? StateChanged;

    Task<ToolsState> RefreshAsync(CancellationToken cancellationToken);
}

public static class ToolsServiceExtensions
{
    /// <summary>Waits until the preparation of the tools is over; null when they are not available.</summary>
    public static async Task<ToolPaths?> WaitForPathsAsync(this IToolsService tools, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tools);
        while (tools.State.Phase == ToolsPhase.Preparing)
        {
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged(object? sender, EventArgs e) => changed.TrySetResult();
            tools.StateChanged += OnChanged;
            try
            {
                if (tools.State.Phase == ToolsPhase.Preparing)
                {
                    await changed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                tools.StateChanged -= OnChanged;
            }
        }

        return tools.State.Paths;
    }
}

public sealed class ToolsService : IToolsService, IDisposable
{
    private readonly ToolProvisioner _provisioner;
    private readonly ToolSelfCheck _selfCheck;
    private readonly IAppLog _log;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public ToolsService(ToolProvisioner provisioner, ToolSelfCheck selfCheck, IAppLog log)
    {
        _provisioner = provisioner ?? throw new ArgumentNullException(nameof(provisioner));
        _selfCheck = selfCheck ?? throw new ArgumentNullException(nameof(selfCheck));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public ToolsState State { get; private set; } = ToolsState.Preparing;

    public event EventHandler? StateChanged;

    public async Task<ToolsState> RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Publish(ToolsState.Preparing);
            var preparation = await Task.Run(() => _provisioner.Prepare(cancellationToken), cancellationToken).ConfigureAwait(false);
            if (!preparation.Succeeded)
            {
                _log.Error($"ffmpeg is not available: {preparation.Error}");
                return Publish(new ToolsState(ToolsPhase.Problem, preparation, null));
            }

            var report = await _selfCheck.RunAsync(preparation.Paths!, cancellationToken).ConfigureAwait(false);
            if (report.Passed)
            {
                _log.Info($"Self-check passed: ffmpeg {report.FfmpegVersion}, ffprobe {report.FfprobeVersion}, hap + snappy available ({preparation.Origin}, {preparation.Paths!.Folder}), {watch.ElapsedMilliseconds} ms.");
            }
            else
            {
                _log.Warn($"Self-check problems: {string.Join(" ", report.Problems)}");
            }

            return Publish(new ToolsState(report.Passed ? ToolsPhase.Ready : ToolsPhase.Problem, preparation, report));
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public void Dispose() => _refreshLock.Dispose();

    private ToolsState Publish(ToolsState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return state;
    }
}
