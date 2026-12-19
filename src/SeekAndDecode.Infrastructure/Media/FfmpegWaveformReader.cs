using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Media;

/// <summary>Makes the waveform of the Cutter's timeline (spec/59). Never throws for a file problem: null with the reason logged.</summary>
public interface IWaveformReader
{
    /// <summary>The peaks of <paramref name="track"/> across <paramref name="durationSeconds"/>; null when the sound cannot be read. Cancellation ends ffmpeg.</summary>
    Task<Waveform?> ReadAsync(string path, int track, double durationSeconds, CancellationToken cancellationToken);
}

/// <summary>ffmpeg decodes the track to low-rate mono samples on stdout; Core turns them into peaks as they come.</summary>
public sealed class FfmpegWaveformReader : IWaveformReader
{
    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IAppLog _log;

    public FfmpegWaveformReader(Func<CancellationToken, Task<ToolPaths?>> tools, IAppLog log)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public async Task<Waveform?> ReadAsync(string path, int track, double durationSeconds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        var tools = await _tools(cancellationToken).ConfigureAwait(false);
        if (tools is null)
        {
            _log.Warn($"Waveform of {path}: ffmpeg is not available");
            return null;
        }

        var errors = new List<string>();
        using var process = StreamingProcess.TryStart(tools.Ffmpeg, WaveformCommand.Arguments(path, track), line =>
        {
            lock (errors)
            {
                errors.Add(line);
            }
        }, out var startError);
        if (process is null)
        {
            _log.Warn($"Waveform of {path}: ffmpeg could not start: {startError}");
            return null;
        }

        try
        {
            var builder = new WaveformBuilder(durationSeconds, WaveformCommand.ColumnsFor(durationSeconds));
            var buffer = new byte[64 * 1024];
            var any = false;
            int read;
            while ((read = await process.Output.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                builder.Add(buffer.AsSpan(0, read));
                any = true;
            }

            var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            if (!any || exit is not 0)
            {
                string last;
                lock (errors)
                {
                    last = errors.Count > 0 ? errors[^1] : "no sound";
                }

                _log.Warn($"Waveform of {path} failed (exit {exit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}): {last}");
                return null;
            }

            return builder.Build();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _log.Warn($"Waveform of {path} failed: {ex.Message}");
            return null;
        }
    }
}
