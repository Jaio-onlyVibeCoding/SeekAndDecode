using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Real copies and moves in a temporary folder (spec/35 "Copy and Move"): content and date kept, no half file, never overwrite unless asked.</summary>
public class FileTransferTests
{
    private static readonly DateTime Date = new(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    private static string Write(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[size];
        new Random(7).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, Date);
        return path;
    }

    private static string[] Leftovers(string folder) =>
        [.. Directory.GetFiles(folder).Select(Path.GetFileName).Where(n => n!.StartsWith(FileTransfer.TemporaryPrefix, StringComparison.Ordinal))!];

    [Fact]
    public void Copy_keeps_the_original_the_content_and_the_date_and_reports_bytes()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 3 * 1024 * 1024 + 5);
        var target = temp.Combine("out", "clip.mov");
        Directory.CreateDirectory(temp.Combine("out"));
        var log = new MemoryLog();
        var reported = new List<long>();

        var outcome = new FileTransfer(new PhysicalFileSystem(), log).Transfer(new TransferItem(source, target, false, false), new SyncProgress(reported), CancellationToken.None);

        Assert.True(outcome.Done);
        Assert.Null(outcome.Error);
        Assert.True(File.Exists(source));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(target));
        Assert.Equal(Date, File.GetLastWriteTimeUtc(target));
        Assert.Equal(3 * 1024 * 1024 + 5, reported[^1]);
        Assert.Empty(Leftovers(temp.Combine("out")));
        Assert.True(log.Contains(Infrastructure.Logging.LogLevel.Info, "Copied: "));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Move_on_the_same_disk_or_across_disks_leaves_only_the_target(bool sameDisk)
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 1000);
        var bytes = File.ReadAllBytes(source);
        var target = temp.Combine("out", "clip.mov");
        Directory.CreateDirectory(temp.Combine("out"));

        var outcome = new FileTransfer(new PhysicalFileSystem(), new MemoryLog(), (_, _) => sameDisk)
            .Transfer(new TransferItem(source, target, true, false), null, CancellationToken.None);

        Assert.True(outcome.Done);
        Assert.False(File.Exists(source));
        Assert.Equal(bytes, File.ReadAllBytes(target));
        Assert.Equal(Date, File.GetLastWriteTimeUtc(target));
    }

    [Fact]
    public void An_existing_file_is_never_replaced_unless_asked_and_then_it_is()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 10);
        var target = Write(temp.Combine("out", "clip.mov"), 99);
        var transfer = new FileTransfer(new PhysicalFileSystem(), new MemoryLog());

        var refused = transfer.Transfer(new TransferItem(source, target, false, false), null, CancellationToken.None);
        Assert.False(refused.Done);
        Assert.Contains("never overwritten", refused.Error, StringComparison.Ordinal);
        Assert.Equal(99, new FileInfo(target).Length);

        var replaced = transfer.Transfer(new TransferItem(source, target, false, true), null, CancellationToken.None);
        Assert.True(replaced.Done);
        Assert.Equal(10, new FileInfo(target).Length);
    }

    [Fact]
    public void A_cancelled_copy_leaves_nothing_behind()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "big.mov"), 4 * 1024 * 1024);
        var target = temp.Combine("out", "big.mov");
        Directory.CreateDirectory(temp.Combine("out"));
        using var cts = new CancellationTokenSource();

        // A Move across disks copies first: cancelled during the copy, the original stays
        var outcome = new FileTransfer(new PhysicalFileSystem(), new MemoryLog(), (_, _) => false)
            .Transfer(new TransferItem(source, target, true, false), new SyncProgress(_ => cts.Cancel()), cts.Token);

        Assert.True(outcome.Cancelled);
        Assert.False(outcome.Done);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(target));
        Assert.Empty(Leftovers(temp.Combine("out")));
    }

    [Fact]
    public void A_missing_source_or_folder_is_a_reason_not_an_exception()
    {
        using var temp = new TempFolder();
        var transfer = new FileTransfer(new PhysicalFileSystem(), new MemoryLog());

        var gone = transfer.Transfer(new TransferItem(temp.Combine("none.mov"), temp.Combine("x.mov"), false, false), null, CancellationToken.None);
        Assert.Equal("The file is no longer there", gone.Error);

        var source = Write(temp.Combine("a.mov"), 5);
        var noFolder = transfer.Transfer(new TransferItem(source, temp.Combine("missing", "a.mov"), false, false), null, CancellationToken.None);
        Assert.Equal("The target folder is not there", noFolder.Error);
        Assert.False(transfer.FolderExists(temp.Combine("missing")));
        Assert.True(transfer.Exists(source));
    }

    [Fact]
    public void A_file_open_in_a_program_is_not_moved_and_the_reason_says_so()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 10);
        Directory.CreateDirectory(temp.Combine("out"));
        using var open = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);

        var outcome = new FileTransfer(new PhysicalFileSystem(), new MemoryLog())
            .Transfer(new TransferItem(source, temp.Combine("out", "clip.mov"), true, false), null, CancellationToken.None);

        Assert.False(outcome.Done);
        Assert.StartsWith("Open in ", outcome.Error, StringComparison.Ordinal);
        Assert.Empty(Leftovers(temp.Combine("out")));
    }

    [Fact]
    public void The_same_file_under_another_path_is_never_replaced_nor_deleted()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 1000);
        var bytes = File.ReadAllBytes(source);
        Directory.CreateDirectory(temp.Combine("out"));
        var alias = temp.Combine("out", "clip.mov");
        Assert.True(CreateHardLink(alias, source), "hard link"); // like a mapped drive: one file, two paths
        var files = new PhysicalFileSystem();
        Assert.True(files.IsSameFile(source, alias));
        Assert.False(files.IsSameFile(source, Write(temp.Combine("out", "other.mov"), 1000)));

        foreach (var move in new[] { true, false })
        {
            var outcome = new FileTransfer(files, new MemoryLog(), (_, _) => false)
                .Transfer(new TransferItem(source, alias, move, Replace: true), null, CancellationToken.None);

            Assert.False(outcome.Done);
            Assert.Contains("same file", outcome.Error, StringComparison.Ordinal);
            Assert.Equal(bytes, File.ReadAllBytes(source));
            Assert.Empty(Leftovers(temp.Combine("out")));
        }
    }

    [Fact]
    public void A_move_across_disks_whose_original_cannot_be_deleted_keeps_both_and_says_why()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 1000);
        var target = temp.Combine("out", "clip.mov");
        Directory.CreateDirectory(temp.Combine("out"));
        var files = new FailingFileSystem { OnDelete = p => p == source ? new UnauthorizedAccessException("denied") : null };

        var outcome = new FileTransfer(files, new MemoryLog(), (_, _) => false)
            .Transfer(new TransferItem(source, target, true, false), null, CancellationToken.None);

        Assert.True(outcome.Done);
        Assert.True(outcome.SourceKept);
        Assert.Contains("could not be deleted", outcome.Error, StringComparison.Ordinal);
        Assert.True(File.Exists(source));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(target));
    }

    [Fact]
    public void A_copy_of_the_wrong_size_or_an_unexpected_error_leaves_no_file_and_never_throws()
    {
        using var temp = new TempFolder();
        var source = Write(temp.Combine("in", "clip.mov"), 1000);
        var target = temp.Combine("out", "clip.mov");
        Directory.CreateDirectory(temp.Combine("out"));
        var prefix = FileTransfer.TemporaryPrefix;
        var wrongSize = new FailingFileSystem { SizeOverride = p => Path.GetFileName(p).StartsWith(prefix, StringComparison.Ordinal) ? 1 : null };
        var unexpected = new FailingFileSystem { OnSetDate = _ => new InvalidOperationException("boom") };

        foreach (var files in new[] { wrongSize, unexpected })
        {
            var outcome = new FileTransfer(files, new MemoryLog(), (_, _) => false)
                .Transfer(new TransferItem(source, target, true, false), null, CancellationToken.None);

            Assert.False(outcome.Done);
            Assert.NotNull(outcome.Error);
            Assert.True(File.Exists(source));
            Assert.False(File.Exists(target));
            Assert.Empty(Leftovers(temp.Combine("out")));
        }
    }


    /// <summary>mklink /H needs no administrator rights on NTFS.</summary>
    private static bool CreateHardLink(string link, string existing)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/H", link, existing },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 && File.Exists(link);
    }

    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public SyncProgress(List<long> values)
            : this(values.Add)
        {
        }

        public void Report(long value) => report(value);
    }
}
