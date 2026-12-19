using System.Diagnostics;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Opening files in other programs (spec/30, spec/50), with real processes and no window on the screen.</summary>
public class ExternalToolsTests
{
    private const string AwkwardFolder = "a, b è (1) & 100%";

    private sealed class ListLog : IAppLog
    {
        public List<string> Messages { get; } = [];

        public void Write(LogLevel level, string message, Exception? exception = null) => Messages.Add(message);
    }

    [Fact]
    public void The_arguments_travel_one_by_one_without_a_shell_or_a_console()
    {
        var start = ShellLauncher.BuildProgramStart(@"C:\Program Files\P\player.exe", ["--x", @"D:\a, b\c d.mov"]);

        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
        Assert.Equal(@"C:\Program Files\P", start.WorkingDirectory);
        Assert.Equal(["--x", @"D:\a, b\c d.mov"], start.ArgumentList);
    }

    /// <summary>A program that writes the arguments it received shows what reaches it. PowerShell is on every Windows.</summary>
    [Theory]
    [InlineData("clip.mp4")]
    [InlineData("my clip, final.mp4")]
    [InlineData("è ü ñ 日本語 🎬.mp4")]
    [InlineData("100% (1) & co;'x'.mp4")]
    public void An_awkward_path_reaches_the_program_unchanged(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-tools-" + Guid.NewGuid().ToString("N"), AwkwardFolder);
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, name);
            File.WriteAllBytes(file, [1, 2, 3]);
            var script = Path.Combine(folder, "echo.ps1");
            var output = Path.Combine(folder, "args.txt");
            File.WriteAllText(script, "param($Out, $In)\n[IO.File]::WriteAllText($Out, $In, [Text.Encoding]::Unicode)\n");
            var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

            var start = ShellLauncher.BuildProgramStart(powershell, ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Out", output, "-In", file]);
            using var process = Process.Start(start)!;

            Assert.True(process.WaitForExit(30_000));
            Assert.Equal(file, File.ReadAllText(output));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    /// <summary>The real options of the bundled player, without a window or sound. With <c>--frames</c> it ends after decoding: code 0 only if the file was opened and decoded, 2 if not.</summary>
    [Theory]
    [InlineData("h264_aac.mp4", "my clip, è 日本語.mp4")]
    [InlineData("hap.mov", "a, b & 100%.mov")]
    [InlineData("hap_alpha.mov", "-dash.mov")]
    [InlineData("hap_q.mov", "${filename}.mov")]
    [InlineData("prores_4444_alpha.mov", "f.mov")]
    [InlineData("image.png", "f%03d.png")]
    [InlineData("image.jpg", "f%03d.jpg")]
    [InlineData("audio_only.wav", "a b.wav")]
    public void The_player_really_decodes_a_file_with_an_awkward_name(string asset, string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-tools-" + Guid.NewGuid().ToString("N"), AwkwardFolder);
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, name);
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, asset), file);

            using var playing = StartWithoutWindow(file);
            Assert.True(playing.WaitForExit(30_000), "mpv kept running");
            Assert.Equal(0, playing.ExitCode);

            using var missing = StartWithoutWindow(Path.Combine(folder, "gone.mp4"));
            Assert.True(missing.WaitForExit(30_000), "mpv kept running on a missing file");
            Assert.NotEqual(0, missing.ExitCode);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    /// <summary>A real process that ends by itself: counted while it runs, and only when started as a player.</summary>
    [Fact]
    public async Task A_player_counts_while_it_runs_and_another_program_does_not()
    {
        var ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        var shell = new ShellLauncher(new ListLog());

        Assert.Equal(LaunchResult.Opened, shell.OpenFileInProgram(ping, ["-n", "2", "127.0.0.1"], ping));
        Assert.Equal(0, shell.OpenPlayerWindows);

        Assert.Equal(LaunchResult.Opened, shell.OpenFileInPlayer(ping, ["-n", "2", "127.0.0.1"], ping));
        Assert.Equal(1, shell.OpenPlayerWindows);

        for (var i = 0; i < 100 && shell.OpenPlayerWindows > 0; i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, shell.OpenPlayerWindows);
    }

    /// <summary>The line between a real mpv and the list: the message of a button goes out, the file of the answer plays in the same process. Awkward names on purpose.</summary>
    [Fact]
    public async Task A_real_player_asks_for_the_next_file_and_plays_it()
    {
        var folder = Directory.CreateTempSubdirectory("sad-link-").FullName;
        var mpv = Path.Combine(TestEnvironment.FfmpegDir, "mpv.exe");
        Process? player = null;
        try
        {
            var first = Path.Combine(folder, "one, a b.mp4");
            var second = Path.Combine(folder, "due Ã¨ %20 [x].mp4");
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "h264_aac.mp4"), first);
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "h264_aac.mp4"), second);
            var broken = Path.Combine(folder, "broken.mp4");
            await File.WriteAllBytesAsync(broken, new byte[200], TestContext.Current.CancellationToken);
            string[] shown = [first, broken, second];
            var pipeName = "SeekAndDecode.Test." + Guid.NewGuid().ToString("N");
            var arguments = new SeekAndDecode.Core.Tools.PlayerCommand(mpv, "mpv", true, default).ArgumentsFor(first).ToList();
            arguments.InsertRange(arguments.IndexOf("--"), ["--force-window=no", "--vo=null", "--ao=null", "--pause=yes"]);
            player = Process.Start(ShellLauncher.BuildProgramStart(mpv, SeekAndDecode.Core.Tools.PlayerList.WithPipe(arguments, pipeName)))!;

            var asked = new List<(string Current, bool Forward)>();
            var link = new ShellLauncher(new ListLog()).WatchPlayerAsync(pipeName, first, (current, forward) =>
            {
                lock (asked)
                {
                    asked.Add((current, forward));
                }

                return Task.FromResult(SeekAndDecode.Core.Tools.PlayerList.Step(shown, current, forward));
            });

            await using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            await client.ConnectAsync(15000, TestContext.Current.CancellationToken);
            using var reader = new StreamReader(client, leaveOpen: true);
            await using var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

            await WaitForPathAsync(writer, reader, first);
            await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new { command = new[] { "script-message", "seekanddecode", "next", first } }));
            await WaitForPathAsync(writer, reader, second);
            lock (asked)
            {
                // The file that cannot be read is passed over, with no empty window
                Assert.Equal([(first, true), (broken, true)], asked);
            }

            // Also backwards; and with no path from mpv, from the last file sent
            await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new { command = new[] { "script-message", "seekanddecode", "previous", second } }));
            await WaitForPathAsync(writer, reader, first);
            await writer.WriteLineAsync("""{"command":["stop"]}""");
            await writer.WriteLineAsync("""{"command":["script-message","seekanddecode","next",""]}""");
            await WaitForPathAsync(writer, reader, second);

            await writer.WriteLineAsync("""{"command":["quit"]}""");
            Assert.True(player.WaitForExit(10000));
            await link.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            if (player is { HasExited: false })
            {
                player.Kill();
                player.WaitForExit(5000);
            }

            player?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The last file of the list cannot be read: the window goes back to what played, never to an empty window with no bar.</summary>
    [Fact]
    public async Task A_file_that_cannot_be_read_at_the_end_of_the_list_leaves_the_last_one_playing()
    {
        var folder = Directory.CreateTempSubdirectory("sad-link-").FullName;
        var mpv = Path.Combine(TestEnvironment.FfmpegDir, "mpv.exe");
        Process? player = null;
        try
        {
            var good = Path.Combine(folder, "good.mp4");
            var broken = Path.Combine(folder, "broken.mp4");
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "h264_aac.mp4"), good);
            await File.WriteAllBytesAsync(broken, new byte[200], TestContext.Current.CancellationToken);
            string[] shown = [good, broken];
            var pipeName = "SeekAndDecode.Test." + Guid.NewGuid().ToString("N");
            var arguments = new SeekAndDecode.Core.Tools.PlayerCommand(mpv, "mpv", true, default).ArgumentsFor(good).ToList();
            arguments.InsertRange(arguments.IndexOf("--"), ["--force-window=no", "--vo=null", "--ao=null", "--pause=yes"]);
            player = Process.Start(ShellLauncher.BuildProgramStart(mpv, SeekAndDecode.Core.Tools.PlayerList.WithPipe(arguments, pipeName)))!;
            _ = new ShellLauncher(new ListLog()).WatchPlayerAsync(pipeName, good, (current, forward) => Task.FromResult(SeekAndDecode.Core.Tools.PlayerList.Step(shown, current, forward)));

            await using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            await client.ConnectAsync(15000, TestContext.Current.CancellationToken);
            using var reader = new StreamReader(client, leaveOpen: true);
            await using var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

            await WaitForPathAsync(writer, reader, good);
            await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new { command = new[] { "script-message", "seekanddecode", "next", good } }));
            await Task.Delay(1500, TestContext.Current.CancellationToken);
            await WaitForPathAsync(writer, reader, good);

            await writer.WriteLineAsync("""{"command":["quit"]}""");
            Assert.True(player.WaitForExit(10000));
        }
        finally
        {
            if (player is { HasExited: false })
            {
                player.Kill();
                player.WaitForExit(5000);
            }

            player?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Going back to the audio file that played, after the last file could not be read, gives it its picture again.</summary>
    [Fact]
    public async Task Going_back_to_an_audio_file_after_a_file_that_cannot_be_read_keeps_its_picture()
    {
        var folder = Directory.CreateTempSubdirectory("sad-picture-").FullName;
        var mpv = Path.Combine(TestEnvironment.FfmpegDir, "mpv.exe");
        Process? player = null;
        try
        {
            var picture = PlayerArtwork.Ensure(Path.Combine(folder, "player"), new ListLog())!;
            var song = Path.Combine(folder, "song.wav");
            var broken = Path.Combine(folder, "broken.mp3");
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "audio_only.wav"), song);
            await File.WriteAllBytesAsync(broken, new byte[200], TestContext.Current.CancellationToken);
            string[] shown = [song, broken];
            var command = new PlayerCommand(mpv, "mpv", true, default) { AudioPicture = picture };
            var pipeName = "SeekAndDecode.Test." + Guid.NewGuid().ToString("N");
            var arguments = command.ArgumentsFor(song, MediaKind.Audio).ToList();
            arguments.InsertRange(arguments.IndexOf("--{"), ["--force-window=no", "--vo=null", "--ao=null", "--pause=yes"]);
            player = Process.Start(ShellLauncher.BuildProgramStart(mpv, PlayerList.WithPipe(arguments, pipeName)))!;
            _ = new ShellLauncher(new ListLog()).WatchPlayerAsync(pipeName, song, (current, forward) =>
            {
                var step = PlayerList.Step(shown, current, forward);
                return Task.FromResult(step.File is null ? step : step with { AudioPicture = picture });
            }, picture);

            await using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            await client.ConnectAsync(15000, TestContext.Current.CancellationToken);
            using var reader = new StreamReader(client, leaveOpen: true);
            await using var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

            await WaitForPathAsync(writer, reader, song);
            await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new { command = new[] { "script-message", "seekanddecode", "next", song } }));
            await Task.Delay(1500, TestContext.Current.CancellationToken);
            await WaitForPathAsync(writer, reader, song);
            Assert.Equal((true, Path.GetFileName(picture)), await SelectedVideoAsync(writer, reader));

            await writer.WriteLineAsync("""{"command":["quit"]}""");
            Assert.True(player.WaitForExit(10000));
        }
        finally
        {
            if (player is { HasExited: false })
            {
                player.Kill();
                player.WaitForExit(5000);
            }

            player?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// The picture for audio files with a real mpv (spec/50, user 2026-12-07), awkward folder and file names on purpose: the first file gets it from its arguments,
    /// a file of the list from its loadfile; an image loaded after it does not keep it, a picture inside the file comes first, a video keeps its own track.
    /// </summary>
    [Fact]
    public async Task A_real_player_shows_the_picture_for_audio_files_only_where_there_is_no_picture()
    {
        var folder = Directory.CreateTempSubdirectory("sad-picture-").FullName;
        var mpv = Path.Combine(TestEnvironment.FfmpegDir, "mpv.exe");
        Process? player = null;
        try
        {
            var picture = PlayerArtwork.Ensure(Path.Combine(folder, "pic, a=b;è [1]"), new ListLog());
            Assert.NotNull(picture);
            var song = Path.Combine(folder, "song, one;è.mp3");
            var image = Path.Combine(folder, "still.png");
            var wav = Path.Combine(folder, "two %20.wav");
            var cover = Path.Combine(folder, "cover.mp3");
            var video = Path.Combine(folder, "clip.mp4");
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "audio_only.mp3"), song);
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "image.png"), image);
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "audio_only.wav"), wav);
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "audio_cover_art.mp3"), cover);
            File.Copy(Path.Combine(TestEnvironment.AssetsDir, "h264_aac.mp4"), video);
            var kinds = new Dictionary<string, MediaKind>
            {
                [song] = MediaKind.Audio, [image] = MediaKind.Image, [wav] = MediaKind.Audio, [cover] = MediaKind.Audio, [video] = MediaKind.Video,
            };
            string[] shown = [song, image, wav, cover, video];
            var command = new PlayerCommand(mpv, "mpv", true, default) { AudioPicture = picture };
            var pipeName = "SeekAndDecode.Test." + Guid.NewGuid().ToString("N");
            var arguments = command.ArgumentsFor(song, MediaKind.Audio).ToList();
            arguments.InsertRange(arguments.IndexOf("--{"), ["--force-window=no", "--vo=null", "--ao=null", "--pause=yes"]);
            player = Process.Start(ShellLauncher.BuildProgramStart(mpv, PlayerList.WithPipe(arguments, pipeName)))!;
            _ = new ShellLauncher(new ListLog()).WatchPlayerAsync(pipeName, song, (current, forward) =>
            {
                var step = PlayerList.Step(shown, current, forward);
                return Task.FromResult(step.File is { } file ? step with { AudioPicture = command.AudioPictureFor(kinds[file]) } : step);
            }, command.AudioPictureFor(MediaKind.Audio));

            await using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            await client.ConnectAsync(15000, TestContext.Current.CancellationToken);
            using var reader = new StreamReader(client, leaveOpen: true);
            await using var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

            async Task NextAsync(string from, string to)
            {
                await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new { command = new[] { "script-message", "seekanddecode", "next", from } }));
                await WaitForPathAsync(writer, reader, to);
            }

            await WaitForPathAsync(writer, reader, song);
            Assert.Equal((true, Path.GetFileName(picture)), await SelectedVideoAsync(writer, reader));
            await NextAsync(song, image);
            Assert.Equal((false, ""), await SelectedVideoAsync(writer, reader));
            await NextAsync(image, wav);
            Assert.Equal((true, Path.GetFileName(picture)), await SelectedVideoAsync(writer, reader));
            await NextAsync(wav, cover);
            Assert.False((await SelectedVideoAsync(writer, reader)).External);
            await NextAsync(cover, video);
            Assert.False((await SelectedVideoAsync(writer, reader)).External);

            await writer.WriteLineAsync("""{"command":["quit"]}""");
            Assert.True(player.WaitForExit(10000));
        }
        finally
        {
            if (player is { HasExited: false })
            {
                player.Kill();
                player.WaitForExit(5000);
            }

            player?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The video track mpv chose: from a file of its own (the picture) or not, and its title. Waits until the tracks of the new file are there.</summary>
    private static async Task<(bool External, string Title)> SelectedVideoAsync(StreamWriter writer, StreamReader reader)
    {
        for (var i = 0; i < 100; i++)
        {
            await writer.WriteLineAsync("""{"command":["get_property","track-list"],"request_id":8}""");
            while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
            {
                if (!line.Contains("\"request_id\":8", StringComparison.Ordinal))
                {
                    continue;
                }

                using var answer = System.Text.Json.JsonDocument.Parse(line);
                if (answer.RootElement.TryGetProperty("data", out var tracks))
                {
                    foreach (var track in tracks.EnumerateArray())
                    {
                        if (track.GetProperty("type").GetString() == "video" && track.GetProperty("selected").GetBoolean())
                        {
                            return (track.GetProperty("external").GetBoolean(), track.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "");
                        }
                    }
                }

                break;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Fail("mpv never chose a video track");
        return default;
    }

    [Fact]
    public void The_picture_for_audio_files_is_written_once_as_an_opaque_png()
    {
        var folder = Path.Combine(Directory.CreateTempSubdirectory("sad-artwork-").FullName, "player");
        try
        {
            var path = PlayerArtwork.Ensure(folder, new ListLog());

            Assert.Equal(Path.Combine(folder, PlayerArtwork.FileName), path);
            var bytes = File.ReadAllBytes(path!);
            Assert.Equal(PlayerArtwork.Picture(), bytes);
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], bytes[..4]);
            // IHDR: 640 x 360, colour type 2 (RGB, no alpha: mpv would show a checkerboard behind transparent parts)
            Assert.Equal(640, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)));
            Assert.Equal(360, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)));
            Assert.Equal(2, bytes[25]);

            var written = File.GetLastWriteTimeUtc(path!);
            File.SetLastWriteTimeUtc(path!, written.AddHours(-1));
            Assert.Equal(path, PlayerArtwork.Ensure(folder, new ListLog()));
            Assert.Equal(written.AddHours(-1), File.GetLastWriteTimeUtc(path!));

            // Changed on disk: written again
            File.WriteAllBytes(path!, [1, 2, 3]);
            Assert.Equal(path, PlayerArtwork.Ensure(folder, new ListLog()));
            Assert.Equal(PlayerArtwork.Picture(), File.ReadAllBytes(path!));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    [Fact]
    public void A_picture_that_cannot_be_written_leaves_the_player_without_one()
    {
        var file = Path.GetTempFileName();
        try
        {
            var log = new ListLog();

            // A file where the folder should be
            Assert.Null(PlayerArtwork.Ensure(file, log));
            Assert.Contains(log.Messages, m => m.StartsWith("The picture of the player for audio files could not be written", StringComparison.Ordinal));
            Assert.Null(new ExternalToolDetector().PlayerAudioPicture());
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static async Task WaitForPathAsync(StreamWriter writer, StreamReader reader, string expected)
    {
        for (var i = 0; i < 100; i++)
        {
            await writer.WriteLineAsync("""{"command":["get_property","path"],"request_id":7}""");
            while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
            {
                if (!line.Contains("\"request_id\":7", StringComparison.Ordinal))
                {
                    continue;
                }

                using var answer = System.Text.Json.JsonDocument.Parse(line);
                if (answer.RootElement.TryGetProperty("data", out var data) && data.GetString() == expected)
                {
                    return;
                }

                break;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Fail($"mpv never played {expected}");
    }

    private static Process StartWithoutWindow(string file)
    {
        var mpv = Path.Combine(TestEnvironment.FfmpegDir, "mpv.exe");
        var arguments = new SeekAndDecode.Core.Tools.PlayerCommand(mpv, "mpv", true, default).ArgumentsFor(file).ToList();
        arguments.InsertRange(arguments.IndexOf("--"), ["--force-window=no", "--keep-open=no", "--loop-playlist=no", "--idle=no", "--vo=null", "--ao=null", "--frames=1", "--image-display-duration=0", "--end=1"]);
        return Process.Start(ShellLauncher.BuildProgramStart(mpv, arguments))!;
    }

    /// <summary>
    /// Opt-in: it opens real Explorer windows on the screen (SAD_REAL_EXPLORER=1). Explorer itself says which folder it shows and which item is selected, and the
    /// window is closed. A comma with no space is the case that a command line for explorer.exe gets wrong.
    /// </summary>
    [Theory]
    [InlineData("plain", "clip.mp4")]
    [InlineData("two words", "my clip.mp4")]
    [InlineData("a,b", "c,d.mp4")]
    [InlineData("a, b è (1) & 100%", "Vidéo d'été, final (1).mp4")]
    [InlineData("日本語 🎬", "clip 🎬 take 2.mp4")]
    public void Explorer_really_shows_the_file_selected_and_the_folder_itself(string folderName, string fileName)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("SAD_REAL_EXPLORER") == "1", "Opens Explorer windows: set SAD_REAL_EXPLORER=1");
        var root = Path.Combine(Path.GetTempPath(), "sad-explorer-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, folderName);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, fileName);
        File.WriteAllBytes(file, [1, 2, 3]);
        var shell = new ShellLauncher(new ListLog());
        try
        {
            Assert.Equal(LaunchResult.Opened, shell.ShowFileInExplorer(file));
            var selected = WaitForExplorer(folder);
            Assert.Equal([folder + "|" + file], selected);
            CloseExplorer(folder);

            Assert.Equal(LaunchResult.Opened, shell.ShowFolderInExplorer(folder));
            var shown = WaitForExplorer(folder, needSelection: false);
            Assert.Contains(shown, line => line.StartsWith(folder + "|", StringComparison.Ordinal));
            CloseExplorer(folder);
        }
        finally
        {
            CloseExplorer(folder);
            Thread.Sleep(300);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Opt-in like the test above: a name of more than 240 characters, which makes the path longer than 260.</summary>
    [Fact]
    public void Explorer_opens_the_folder_of_a_path_over_260_characters()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("SAD_REAL_EXPLORER") == "1", "Opens Explorer windows: set SAD_REAL_EXPLORER=1");
        var root = Path.Combine(Path.GetTempPath(), "sad-explorer-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, new string('n', 240) + ".mp4");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(file, [1, 2, 3]);
        try
        {
            var result = new ShellLauncher(new ListLog()).ShowFileInExplorer(file);

            Assert.Equal(LaunchResult.Opened, result);
            Assert.NotEmpty(WaitForExplorer(root, needSelection: false));
        }
        finally
        {
            CloseExplorer(root);
            Thread.Sleep(300);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The lines "folder|selected item" of the Explorer windows on this folder. The selection arrives a moment after the window.</summary>
    private static List<string> WaitForExplorer(string folder, bool needSelection = true)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        List<string> lines = [];
        while (DateTime.UtcNow < deadline)
        {
            lines = [.. RunExplorerScript(folder, close: false)];
            if (lines.Count > 0 && (!needSelection || lines.All(l => !l.EndsWith('|'))))
            {
                return lines;
            }

            Thread.Sleep(200);
        }

        return lines;
    }

    private static void CloseExplorer(string folder) => RunExplorerScript(folder, close: true);

    private static string[] RunExplorerScript(string folder, bool close)
    {
        var work = Path.Combine(Path.GetTempPath(), "sad-explorer-script-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var script = Path.Combine(work, "windows.ps1");
            var output = Path.Combine(work, "out.txt");
            var input = Path.Combine(work, "folder.txt");
            File.WriteAllText(input, folder, System.Text.Encoding.Unicode);
            File.WriteAllText(script, $$"""
                $folder = [IO.File]::ReadAllText('{{input}}', [Text.Encoding]::Unicode)
                $lines = @()
                foreach ($w in (New-Object -ComObject Shell.Application).Windows()) {
                    try {
                        $path = $w.Document.Folder.Self.Path
                        if ($path -ne $folder) { continue }
                        if ({{(close ? "$true" : "$false")}}) { $w.Quit(); continue }
                        $items = @($w.Document.SelectedItems() | ForEach-Object { $_.Path })
                        $lines += $path + '|' + ($items -join ';')
                    } catch { }
                }
                [IO.File]::WriteAllLines('{{output}}', [string[]]$lines, [Text.Encoding]::Unicode)
                """, System.Text.Encoding.Unicode);
            var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            using var process = Process.Start(ShellLauncher.BuildProgramStart(powershell, ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script]))!;
            Assert.True(process.WaitForExit(30_000));
            return File.Exists(output) ? File.ReadAllLines(output) : [];
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void A_missing_file_starts_nothing()
    {
        var log = new ListLog();
        var shell = new ShellLauncher(log);
        var gone = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "gone.mov");

        Assert.Equal(LaunchResult.NotFound, shell.OpenFileInProgram(@"C:\never\started.exe", [], gone));
        Assert.Equal(LaunchResult.NotFound, shell.ShowFileInExplorer(gone));
    }

    [Fact]
    public void A_missing_folder_is_not_created()
    {
        var gone = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.Equal(LaunchResult.NotFound, new ShellLauncher(new ListLog()).ShowFolderInExplorer(gone));
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public void A_program_that_cannot_start_is_reported_not_thrown()
    {
        var file = Path.GetTempFileName();
        try
        {
            var log = new ListLog();

            Assert.Equal(LaunchResult.Failed, new ShellLauncher(log).OpenFileInProgram(@"C:\never\started.exe", [file], file));
            Assert.Contains(log.Messages, m => m.Contains("Could not open", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData(@"C:\P\vlc.exe", true)]
    [InlineData(@"C:\P\VLC.EXE", true)]
    [InlineData(@"\\nas\tools\vlc.exe", true)]
    [InlineData(@"C:\P\run.cmd", false)]
    [InlineData(@"C:\P\run.bat", false)]
    [InlineData("vlc.exe", false)]
    [InlineData(@"P\vlc.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_full_path_to_an_exe_counts_as_a_program(string? path, bool expected) =>
        Assert.Equal(expected, ExternalToolDetector.IsProgram(path, _ => true));

    [Fact]
    public void A_program_that_is_not_there_does_not_count() =>
        Assert.False(ExternalToolDetector.IsProgram(@"C:\P\vlc.exe", _ => false));

    [Fact]
    public void MediaInfo_is_looked_for_where_Windows_says_then_in_the_usual_folders()
    {
        var candidates = ExternalToolDetector.Candidates(@"""C:\U\MediaInfo.exe""", @"C:\M\MediaInfo.exe", @"C:\PF", @"C:\PF86", @"C:\Local");

        Assert.Equal(
            [@"C:\U\MediaInfo.exe", @"C:\M\MediaInfo.exe", @"C:\PF\MediaInfo\MediaInfo.exe", @"C:\PF86\MediaInfo\MediaInfo.exe", @"C:\Local\Programs\MediaInfo\MediaInfo.exe"],
            candidates);
        Assert.Equal(@"C:\PF86\MediaInfo\MediaInfo.exe", ExternalToolDetector.FirstExisting(candidates, p => p.StartsWith(@"C:\PF86", StringComparison.Ordinal)));
        Assert.Null(ExternalToolDetector.FirstExisting(candidates, _ => false));
    }

    [Fact]
    public void Missing_install_folders_give_no_candidates() =>
        Assert.Empty(ExternalToolDetector.Candidates(null, " ", null, "", null));
}
