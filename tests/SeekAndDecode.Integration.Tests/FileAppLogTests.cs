using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Integration.Tests;

public sealed class FileAppLogTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 11, 2, 10, 30, 0, TimeSpan.FromHours(1)));

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Writes_timestamp_level_message_and_exception()
    {
        using var log = new FileAppLog(_temp.Combine("logs"), _clock);

        log.Info("hello");
        log.Error("it broke", new InvalidOperationException("boom"));

        var text = File.ReadAllText(log.CurrentFile);
        Assert.Contains("2026-11-02 10:30:00.000 +01:00 [INFO ]", text, StringComparison.Ordinal);
        Assert.Contains("hello", text, StringComparison.Ordinal);
        Assert.Contains("[ERROR]", text, StringComparison.Ordinal);
        Assert.Contains("    System.InvalidOperationException: boom", text, StringComparison.Ordinal);
        Assert.Null(log.LastError);
    }

    [Fact]
    public void Rotates_by_size_and_keeps_a_bounded_number_of_files()
    {
        using var log = new FileAppLog(_temp.Combine("logs"), _clock, maxFileBytes: 2048, archiveCount: 3);
        var line = new string('x', 500);

        for (var i = 0; i < 100; i++)
        {
            log.Info($"{i:000} {line}");
        }

        var files = Directory.GetFiles(log.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["SeekAndDecode.1.log", "SeekAndDecode.2.log", "SeekAndDecode.3.log", "SeekAndDecode.log"], files);
        Assert.All(Directory.GetFiles(log.Folder), f => Assert.True(new FileInfo(f).Length < 2048 + 1024));
        Assert.Contains("099 ", File.ReadAllText(log.CurrentFile), StringComparison.Ordinal);
    }

    [Fact]
    public void Unwritable_folder_never_throws()
    {
        var blocker = _temp.Combine("not-a-folder");
        File.WriteAllText(blocker, "a file where the logs folder should be");
        using var log = new FileAppLog(blocker, _clock);

        log.Info("goes nowhere");

        Assert.NotNull(log.LastError);
    }

    [Fact]
    public void Failed_rotation_keeps_logging()
    {
        using var log = new FileAppLog(_temp.Combine("logs"), _clock, maxFileBytes: 2048, archiveCount: 3);
        log.Info(new string('x', 3000));

        // A viewer that opened the log without delete sharing blocks the rename.
        using (new FileStream(log.CurrentFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            log.Info("still logged while rotation is blocked");
            Assert.Contains("rotation failed", log.LastError, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("still logged while rotation is blocked", File.ReadAllText(log.CurrentFile), StringComparison.Ordinal);
        log.Info("rotates again once the viewer is closed");
        Assert.Null(log.LastError);
        Assert.True(File.Exists(log.ArchiveFile(1)));
    }

    [Fact]
    public void Writing_after_dispose_is_ignored_not_thrown()
    {
        var log = new FileAppLog(_temp.Combine("logs"), _clock);
        log.Info("before");
        log.Dispose();

        log.Info("after");
        log.Dispose();

        Assert.DoesNotContain("after", File.ReadAllText(log.CurrentFile), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_instances_on_the_same_folder_do_not_lose_lines()
    {
        var folder = _temp.Combine("logs");
        using var a = new FileAppLog(folder, _clock);
        using var b = new FileAppLog(folder, _clock);

        await Task.WhenAll(
            Task.Run(() => { for (var i = 0; i < 200; i++) { a.Info($"A{i}"); } }, TestContext.Current.CancellationToken),
            Task.Run(() => { for (var i = 0; i < 200; i++) { b.Info($"B{i}"); } }, TestContext.Current.CancellationToken));

        var lines = File.ReadAllLines(a.CurrentFile);
        Assert.Equal(400, lines.Length);
    }

    [Fact]
    public void Follow_gives_the_tail_then_every_new_entry_in_order_and_stops_when_disposed()
    {
        using var log = new FileAppLog(_temp.Combine("logs"), _clock);
        log.Info("before 1");
        log.Info("before 2");
        var seen = new List<string>();

        var follow = log.Follow(1024 * 1024, seen.Add);
        log.Error("live", new InvalidOperationException("boom"));
        follow.Dispose();
        log.Info("after");

        var entries = seen.SelectMany(t => SeekAndDecode.Core.Logs.LogParser.Parse(t)).ToList();
        Assert.Equal(["before 1", "before 2", "live\nSystem.InvalidOperationException: boom"], entries.Select(e => e.Message));
        Assert.Equal(SeekAndDecode.Core.Logs.LogSeverity.Error, entries[2].Severity);
        Assert.Equal("2026-11-02 10:30:00.000", entries[0].Time);
    }

    [Fact]
    public void Follow_with_a_small_tail_keeps_only_whole_entries_and_works_without_a_file()
    {
        using var empty = new FileAppLog(_temp.Combine("none"), _clock);
        var none = new List<string>();
        using (empty.Follow(1000, none.Add))
        {
            Assert.Equal([""], none);
        }

        using var log = new FileAppLog(_temp.Combine("logs"), _clock);
        for (var i = 0; i < 50; i++)
        {
            log.Info($"entry {i}");
        }

        var seen = new List<string>();
        using (log.Follow(200, seen.Add))
        {
            var entries = SeekAndDecode.Core.Logs.LogParser.Parse(seen[0]);
            Assert.InRange(entries.Count, 1, 4);
            Assert.Equal("entry 49", entries[^1].Message);
        }
    }

    [Fact]
    public void A_failing_follower_never_breaks_logging()
    {
        using var log = new FileAppLog(_temp.Combine("logs"), _clock);
        using var follow = log.Follow(0, _ => throw new InvalidOperationException("viewer bug"));

        log.Info("still written");

        Assert.Contains("still written", File.ReadAllText(log.CurrentFile), StringComparison.Ordinal);
    }
}
