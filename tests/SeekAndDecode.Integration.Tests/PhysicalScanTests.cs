using System.ComponentModel;
using System.Diagnostics;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Integration.Tests;

/// <summary>The real lister and scanner on generated trees: accents, emoji, long paths, junction loop, attributes, admin share by IP.</summary>
public class PhysicalScanTests
{
    private static readonly MediaTypeClassifier Classifier = new(new ImportSettings());

    private static (ImportSummary Summary, List<FoundFile> Files) Scan(params string[] inputs)
    {
        var files = new List<FoundFile>();
        var summary = new MediaScanner(new PhysicalDirectoryLister()).Scan(inputs, Classifier, b => files.AddRange(b.Files), CancellationToken.None);
        return (summary, files);
    }

    private static void Write(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    [Fact]
    public void Tree_with_accents_emoji_nfd_and_long_paths_is_scanned_with_exact_sizes()
    {
        using var temp = new TempFolder();
        var longDir = temp.Combine([.. Enumerable.Repeat("a_folder_with_a_rather_long_name", 10)]);
        Write(temp.Combine("caf\u00E9", "clip \U0001F3AC.mp4"), 1234);
        Write(temp.Combine("cafe\u0301.mov"), 10);
        Write(temp.Combine("\u89C6\u9891", "a&b (1).wav"), 77);
        Write(Path.Combine(longDir, "deep clip.mp4"), 5);
        Write(temp.Combine("readme.txt"), 1);

        var (summary, files) = Scan(temp.Path);

        Assert.True(Path.Combine(longDir, "deep clip.mp4").Length > 260);
        Assert.Equal(4, files.Count);
        Assert.Equal(1234 + 10 + 77 + 5, files.Sum(f => f.Size));
        Assert.Contains(files, f => f.Path.EndsWith("cafe\u0301.mov", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Path.EndsWith(Path.Combine("caf\u00E9", "clip \U0001F3AC.mp4"), StringComparison.Ordinal));
        Assert.Equal(SkipReason.Unsupported, Assert.Single(summary.Skipped).Reason);

        var list = new MediaList();
        list.Add(temp.Path, files);
        Assert.Equal(4, list.AlertFileCount);
        Assert.Equal(1326, list.TotalBytes);
    }

    [Fact]
    public void Junction_loop_is_detected_on_a_real_disk()
    {
        using var temp = new TempFolder();
        Write(temp.Combine("Root", "Sub", "b.mp4"), 3);
        var link = temp.Combine("Root", "Sub", "LoopToRoot");
        CreateJunction(link, temp.Combine("Root"));

        var (summary, files) = Scan(temp.Combine("Root"));

        Assert.Single(files);
        var skipped = Assert.Single(summary.Skipped);
        Assert.Equal((link, SkipReason.Loop), (skipped.Path, skipped.Reason));
    }

    [Fact]
    public void Junction_to_an_outside_folder_is_followed_once()
    {
        using var temp = new TempFolder();
        Write(temp.Combine("Outside", "o.mp4"), 3);
        Directory.CreateDirectory(temp.Combine("Root"));
        CreateJunction(temp.Combine("Root", "Link"), temp.Combine("Outside"));

        var (summary, files) = Scan(temp.Combine("Root"));

        Assert.Equal(temp.Combine("Root", "Link", "o.mp4"), Assert.Single(files).Path);
        Assert.Empty(summary.Skipped);
    }

    [Fact]
    public void Hidden_files_are_imported_and_hidden_system_files_skipped()
    {
        using var temp = new TempFolder();
        var hidden = temp.Combine("hidden.mp4");
        var system = temp.Combine("system.mp4");
        Write(hidden, 1);
        Write(system, 1);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetAttributes(system, FileAttributes.Hidden | FileAttributes.System);

        try
        {
            var (summary, files) = Scan(temp.Path);

            Assert.Equal(hidden, Assert.Single(files).Path);
            Assert.Equal(SkipReason.SystemItem, Assert.Single(summary.Skipped).Reason);
        }
        finally
        {
            File.SetAttributes(system, FileAttributes.Normal);
            File.SetAttributes(hidden, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Missing_path_is_reported()
    {
        using var temp = new TempFolder();

        var (summary, files) = Scan(temp.Combine("does-not-exist"));

        Assert.Empty(files);
        Assert.Equal(SkipReason.NotFound, Assert.Single(summary.Skipped).Reason);
    }

    [Fact]
    public void Folder_reached_through_an_ip_unc_path_is_scanned()
    {
        using var temp = new TempFolder();
        Write(temp.Combine("Net", "clip.mp4"), 4321);
        var full = Path.GetFullPath(temp.Combine("Net"));
        var unc = $@"\\127.0.0.1\{full[0]}$\{full[3..]}";
        var (entry, failure) = new PhysicalDirectoryLister().GetEntry(unc);
        if (entry is null)
        {
            Assert.Skip($"Admin share not available on this machine ({failure?.Message}); the fake-lister tests cover the logic.");
        }

        var (summary, files) = Scan(unc);

        var file = Assert.Single(files);
        Assert.Equal(unc + @"\clip.mp4", file.Path);
        Assert.Equal(4321, file.Size);
        Assert.Empty(summary.Skipped);
    }

    [Fact]
    public void Missing_share_on_a_reachable_server_is_a_clear_failure()
    {
        var (entry, failure) = new PhysicalDirectoryLister().GetEntry(@"\\127.0.0.1\sad-no-such-share-" + Guid.NewGuid().ToString("N")[..8]);

        Assert.Null(entry);
        Assert.NotNull(failure);
        Assert.Contains(failure.Reason, new[] { SkipReason.NotFound, SkipReason.NetworkUnavailable, SkipReason.AccessDenied });
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    [Theory]
    [InlineData(1326, SkipReason.LoginRequired)]
    [InlineData(1219, SkipReason.LoginRequired)]
    [InlineData(86, SkipReason.LoginRequired)]
    [InlineData(1272, SkipReason.GuestAccessBlocked)]
    [InlineData(53, SkipReason.NetworkUnavailable)]
    [InlineData(67, SkipReason.NetworkUnavailable)]
    [InlineData(64, SkipReason.NetworkUnavailable)]
    [InlineData(1231, SkipReason.NetworkUnavailable)]
    [InlineData(5, SkipReason.AccessDenied)]
    [InlineData(3, SkipReason.NotFound)]
    [InlineData(9999, SkipReason.Unreadable)]
    public void Windows_error_codes_are_classified(int code, SkipReason expected)
    {
        Assert.Equal(expected, IoErrorClassifier.Classify(new Win32Exception(code)).Reason);
        Assert.Equal(expected, IoErrorClassifier.Classify(new IOException("x", unchecked((int)0x80070000) | code)).Reason);
    }

    [Fact]
    public void Exception_types_without_a_code_are_classified()
    {
        Assert.Equal(SkipReason.AccessDenied, IoErrorClassifier.Classify(new UnauthorizedAccessException()).Reason);
        Assert.Equal(SkipReason.NotFound, IoErrorClassifier.Classify(new DirectoryNotFoundException()).Reason);
    }

    private static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(Directory.Exists(link), "mklink /J failed");
    }
}
