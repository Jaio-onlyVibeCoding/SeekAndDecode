using System.Globalization;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Frames;

/// <summary>
/// Export frame as PNG (spec/50). ffmpeg writes a hidden temporary file in the chosen folder with <c>-n</c>; it is then moved to the first free name,
/// never replacing a file. The source is only read.
/// </summary>
public sealed class FfmpegFrameExporter : IFrameExporter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private const int MoveAttempts = 20;

    private readonly IProcessRunner _runner;
    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IAppLog _log;

    public FfmpegFrameExporter(IProcessRunner runner, Func<CancellationToken, Task<ToolPaths?>> tools, IAppLog log)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public Task<bool> CanWriteAsync(string folder, CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                try
                {
                    if (!Directory.Exists(folder))
                    {
                        return false;
                    }

                    var probe = Path.Combine(folder, ".sad-write-check-" + Guid.NewGuid().ToString("N") + ".tmp");
                    using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                    {
                    }

                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return false;
                }
            },
            cancellationToken);

    public async Task<FrameExportResult> ExportAsync(FrameExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Kind != FrameExportKind.OneFile && request.B is null)
        {
            return new FrameExportResult(null, "File B is missing.");
        }

        var tools = await _tools(cancellationToken).ConfigureAwait(false);
        if (tools is null)
        {
            return new FrameExportResult(null, "ffmpeg is not available: see Help > Diagnostics.");
        }

        if (!await CanWriteAsync(request.Folder, cancellationToken).ConfigureAwait(false))
        {
            return new FrameExportResult(null, SeekAndDecode.Infrastructure.IO.ProtectedFolders.DeniedMessage(request.Folder, "This folder cannot be written to. Choose another folder."));
        }

        var temporary = Path.Combine(request.Folder, ".sad-export-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var (arguments, name) = Build(request, temporary);
            var result = await _runner.RunAsync(new ProcessRequest(tools.Ffmpeg, arguments, Timeout), cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded || !File.Exists(temporary) || new FileInfo(temporary).Length == 0)
            {
                _log.Warn($"Frame export failed ({(result.TimedOut ? "timed out" : $"exit {result.ExitCode}")}): {LastLines(result.StandardError)}");
                return new FrameExportResult(null, result.TimedOut ? "The export took too long and was stopped." : "ffmpeg could not write the frame: see the log.");
            }

            if (request.Kind == FrameExportKind.OneFile && !WroteFrameAt(result.StandardError, request.A))
            {
                _log.Warn($"Frame export: the frame written is not the one at {request.A.FrameTime:0.000000} s in {request.A.Path}.");
                return new FrameExportResult(null, "The exact frame could not be found again in the file.");
            }

            var final = await Task.Run(() => MoveToFreeName(temporary, request.Folder, name), cancellationToken).ConfigureAwait(false);
            _log.Info($"Frame export: {final}");
            return new FrameExportResult(final, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Frame export to {request.Folder} failed: {ex.Message}");
            return new FrameExportResult(null, "The file could not be written: " + ex.Message);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private static (IReadOnlyList<string> Arguments, string Name) Build(FrameExportRequest request, string output)
    {
        var a = request.A;
        if (request.Kind == FrameExportKind.OneFile)
        {
            var size = request.Size ?? a.Info.DisplaySize;
            var format = request.AlphaMask ? FrameExport.AlphaMaskFormat(a.Info.BitDepth) : FrameExport.PixelFormatFor(a.Info.BitDepth, a.Info.HasAlpha);
            var single = FrameExport.SingleName(a.Path, a.FrameNumber);
            return (FrameCommands.ExportArguments(a.Path, a.Seek, a.FrameTime, size, format, "file:" + output, request.AlphaMask),
                request.AlphaMask ? FrameExport.AlphaMaskName(single) : single);
        }

        var b = request.B!;
        var natural = request.Kind == FrameExportKind.Difference ? a.Info.DisplaySize : FrameExport.SideBySideSize(a.Info.DisplaySize, b.Info.DisplaySize);
        var arguments = FrameCommands.CompositeArguments(
            new FrameCommands.CompositeSide(a.Path, a.Seek, a.FrameTime, a.Info.DisplaySize),
            new FrameCommands.CompositeSide(b.Path, b.Seek, b.FrameTime, b.Info.DisplaySize),
            request.Kind,
            request.Size ?? natural,
            request.AlphaMask ? PngPixelFormat.Gray8 : FrameExport.CompositePixelFormat(a.Info.HasAlpha, b.Info.HasAlpha),
            "file:" + output,
            request.AlphaMask);
        var name = FrameExport.CompositeName(a.Path, b.Path, a.FrameNumber, b.FrameNumber, request.Kind);
        return (arguments, request.AlphaMask ? FrameExport.AlphaMaskName(name) : name);
    }

    /// <summary>The single showinfo frame line must be the frame asked for: never write a neighbour silently.</summary>
    private static bool WroteFrameAt(string stderr, FrameExportSide side)
    {
        long numerator = 0;
        long denominator = 0;
        foreach (var line in stderr.Split('\n'))
        {
            if (ShowInfoLine.TryParseTimeBase(line, out var n, out var d))
            {
                (numerator, denominator) = (n, d);
            }
            else if (ShowInfoLine.TryParseFrame(line, out var pts))
            {
                return pts is { } value && denominator > 0
                    && Math.Abs(side.Seek.FileTime((double)value * numerator / denominator) - side.FrameTime) <= FrameIndex.MatchTolerance;
            }
        }

        return false;
    }

    private static string MoveToFreeName(string temporary, string folder, string name)
    {
        for (var attempt = 0; ; attempt++)
        {
            var free = FrameExport.FreeName(name, candidate => File.Exists(Path.Combine(folder, candidate)) || Directory.Exists(Path.Combine(folder, candidate)));
            var target = Path.Combine(folder, free);
            try
            {
                File.Move(temporary, target, overwrite: false);
                return target;
            }
            catch (IOException) when (attempt < MoveAttempts && (File.Exists(target) || Directory.Exists(target)))
            {
                // Another program took the name in between: the next free one.
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover hidden temporary file is harmless.
        }
    }

    private static string LastLines(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.Contains("showinfo", StringComparison.Ordinal))
            .TakeLast(4);
        return string.Join(" | ", lines).ToString(CultureInfo.InvariantCulture);
    }
}
