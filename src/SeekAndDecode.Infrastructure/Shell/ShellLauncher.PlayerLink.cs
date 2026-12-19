using System.IO.Pipes;
using System.Text;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>The line between a window of mpv and the list: its next and previous buttons ask here which file to load (spec/50).</summary>
public sealed partial class ShellLauncher
{
    private static readonly TimeSpan PlayerConnectTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Ends with the window or with the app; a window that outlives the app keeps playing and its two buttons do nothing. Never throws.
    /// <paramref name="firstPicture"/>: the picture for audio files the first file was opened with, given again when the window goes back to it.
    /// </summary>
    public async Task WatchPlayerAsync(string pipeName, string firstFile, PlayerListQuestion list, string? firstPicture = null)
    {
        try
        {
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await using (client.ConfigureAwait(false))
            {
                await client.ConnectAsync((int)PlayerConnectTimeout.TotalMilliseconds).ConfigureAwait(false);
                var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                using var reader = new StreamReader(client, utf8, leaveOpen: true);
                var writer = new StreamWriter(client, utf8, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                await using (writer.ConfigureAwait(false))
                {
                    var last = new PlayerListStep(firstFile, null, firstPicture);
                    var playing = last;
                    var loading = false;
                    var direction = true;
                    while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                    {
                        string from;
                        var skipped = false;
                        if (PlayerList.TryReadRequest(line, out var forward, out var current))
                        {
                            // mpv has no path after a file it could not load: go on from the last one sent
                            from = current.Length > 0 ? current : last.File!;
                            direction = forward;
                        }
                        else if (loading && PlayerList.IsLoadFailure(line))
                        {
                            // Never an empty window with no buttons: on in the same direction, and the end of the list ends this
                            from = last.File!;
                            skipped = true;
                        }
                        else
                        {
                            if (PlayerList.IsFileLoaded(line))
                            {
                                loading = false;
                                playing = last;
                            }

                            continue;
                        }

                        var step = await list(from, direction).ConfigureAwait(false);
                        if (skipped)
                        {
                            await writer.WriteLineAsync(PlayerList.CommandFor(new PlayerListStep(null, PlayerList.SkippedMessage(from)))).ConfigureAwait(false);
                            if (step.File is null)
                            {
                                // Nothing further on: back to what played. Not watched again, so that a file that stopped being readable cannot loop
                                step = playing;
                                loading = false;
                                last = playing;
                                await writer.WriteLineAsync(PlayerList.CommandFor(step)).ConfigureAwait(false);
                                continue;
                            }
                        }

                        // A message does not cancel a file on its way: its failure must still be seen
                        loading = step.File is not null || (loading && !skipped);
                        last = step.File is null ? last : step;
                        await writer.WriteLineAsync(PlayerList.CommandFor(step)).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"The player of {firstFile} lost its link to the list: {ex.Message}");
        }
    }
}
