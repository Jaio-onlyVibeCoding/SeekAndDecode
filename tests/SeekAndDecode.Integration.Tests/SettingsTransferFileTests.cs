using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Settings.Transfer;
using SeekAndDecode.Infrastructure.Settings;

namespace SeekAndDecode.Integration.Tests;

/// <summary>File > Export / Import settings on a real disk (spec/10, decisions M6-1 .. M6-3).</summary>
public sealed class SettingsTransferFileTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly MemoryLog _log = new();
    private readonly FailingFileSystem _fileSystem = new();

    private SettingsTransferFile NewFile() => new(_fileSystem, _log);

    private static AppSettings Custom() => SettingsCodec.Normalize(AppSettings.Defaults with
    {
        Ui = new UiSettings { SidebarCollapsed = true, ConversionPanelHeight = 777 },
        Players = new PlayerSettings { MediaInfoPath = @"C:\Tools\MediaInfo.exe" },
    });

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void The_export_is_read_back_and_leaves_no_temporary_file()
    {
        var path = _temp.Combine("Pàth with ëmoji 🎬", SettingsTransfer.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        Assert.Null(NewFile().Export(path, Custom()));
        var (text, problem) = NewFile().ReadText(path);
        var reading = SettingsTransfer.Read(text, AppSettings.Defaults);

        Assert.Null(problem);
        Assert.Equal(SettingsTransfer.ForExport(Custom()), reading.Imported);
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void An_existing_file_is_replaced_by_the_export()
    {
        var path = _temp.Combine(SettingsTransfer.FileName);
        File.WriteAllText(path, "old");

        Assert.Null(NewFile().Export(path, Custom()));

        Assert.Contains("\"sidebarCollapsed\": true", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_export_says_why_and_keeps_the_old_file_and_no_temporary_file()
    {
        var path = _temp.Combine(SettingsTransfer.FileName);
        File.WriteAllText(path, "old");
        _fileSystem.OnMove = _ => new IOException("The disk is full.");

        var problem = NewFile().Export(path, Custom());

        Assert.Equal("The settings could not be saved: The disk is full.", problem);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_temp.Path));
    }

    [Fact]
    public void An_export_into_a_missing_folder_is_a_message_not_a_crash()
    {
        var problem = NewFile().Export(_temp.Combine("gone", SettingsTransfer.FileName), Custom());

        Assert.StartsWith("The settings could not be saved:", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_or_huge_file_is_refused_with_a_message()
    {
        var path = _temp.Combine("big.json");
        File.WriteAllText(path, "{}");
        _fileSystem.SizeOverride = p => p == path ? SettingsTransferFile.MaxFileSize + 1 : null;

        Assert.Equal("The file does not exist any more.", NewFile().ReadText(_temp.Combine("none.json")).Problem);
        Assert.Equal("This file is too large to be a Seek and Decode settings file.", NewFile().ReadText(path).Problem);
    }

    [Fact]
    public async Task Missing_programs_files_and_folders_are_listed_and_existing_ones_are_not()
    {
        var program = _temp.Combine("player.exe");
        File.WriteAllText(program, "");
        var paths = new SettingsPath[]
        {
            new("Default player", program, SettingsPathKind.Program),
            new("MediaInfo", _temp.Combine("MediaInfo.exe"), SettingsPathKind.Program),
            new("Player for .mov", "vlc.exe", SettingsPathKind.Program),
            new("Success sound", _temp.Combine("done.wav"), SettingsPathKind.File),
            new("Watch folder", _temp.Path, SettingsPathKind.Folder),
            new("Slideshow output folder", _temp.Combine("out"), SettingsPathKind.Folder),
        };

        var problems = await new SettingsPathChecker(_fileSystem).CheckAsync(paths, CancellationToken.None);

        Assert.Equal(["MediaInfo", "Success sound", "Slideshow output folder"], problems.Select(p => p.Path.Label));
        Assert.All(problems, p => Assert.Equal(SettingsPathState.Missing, p.State));
        Assert.EndsWith("(program not found)", problems[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_that_does_not_answer_is_not_reachable_now_without_waiting_for_it()
    {
        using var release = new ManualResetEventSlim();
        _fileSystem.BeforeDirectoryExists = _ => release.Wait(TimeSpan.FromSeconds(30));
        var started = DateTime.UtcNow;

        var problems = await new SettingsPathChecker(_fileSystem, TimeSpan.FromMilliseconds(200))
            .CheckAsync([new SettingsPath("Watch folder", @"\\server-that-is-off\share", SettingsPathKind.Folder)], CancellationToken.None);
        release.Set();

        Assert.Equal(SettingsPathState.NotReachable, Assert.Single(problems).State);
        Assert.Equal(@"Watch folder: \\server-that-is-off\share (not reachable now)", problems[0].Text);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task An_offline_share_is_asked_once_and_every_path_under_it_is_not_reachable_now()
    {
        using var release = new ManualResetEventSlim();
        var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
        _fileSystem.BeforeDirectoryExists = p =>
        {
            asked.Add(p);
            release.Wait(TimeSpan.FromSeconds(30));
        };
        var paths = new SettingsPath[]
        {
            new("Watch folder", @"\\server-that-is-off\share\Drops", SettingsPathKind.Folder),
            new("Render Queue output folder", @"\\server-that-is-off\share\Out", SettingsPathKind.Folder),
            new("Success sound", @"\\SERVER-THAT-IS-OFF\Share\done.wav", SettingsPathKind.File),
        };

        var problems = await new SettingsPathChecker(_fileSystem, TimeSpan.FromMilliseconds(200)).CheckAsync(paths, CancellationToken.None);
        release.Set();

        Assert.Equal(3, problems.Count);
        Assert.All(problems, p => Assert.Equal(SettingsPathState.NotReachable, p.State));
        Assert.Equal([@"\\server-that-is-off\share"], asked);
    }
}
