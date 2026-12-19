using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Watch folders (spec/30, decision R1-7b): readings, Windows change events, files still being written; the Controlled folder access message (spec/70).</summary>
public class WatchFolderIoTests
{
    private static readonly MediaTypeClassifier Classifier = new(new ImportSettings());

    private static FolderReadResult Read(FakeDirectoryLister fake, string folder, bool subfolders = true) =>
        new WatchedFolderReader(new MediaScanner(fake)).Read(folder, subfolders, Classifier, CancellationToken.None);

    [Fact]
    public void A_reading_finds_the_media_files_with_or_without_subfolders()
    {
        var fake = new FakeDirectoryLister()
            .File(@"\\nas\in\a.mov")
            .File(@"\\nas\in\notes.txt")
            .File(@"\\nas\in\Sub\b.wav");

        var all = Read(fake, @"\\nas\in");
        fake.Listed.Clear();
        var top = Read(fake, @"\\nas\in", subfolders: false);

        Assert.True(all.Reachable);
        Assert.Equal([@"\\nas\in\a.mov", @"\\nas\in\Sub\b.wav"], all.Files.Select(f => f.Path).Order());
        Assert.Equal([@"\\nas\in\a.mov"], top.Files.Select(f => f.Path));
        Assert.DoesNotContain(@"\\nas\in\Sub", fake.Listed, StringComparer.OrdinalIgnoreCase);
        Assert.False(all.KeepMissing(@"\\nas\in\gone.mov"));
    }

    [Fact]
    public void A_folder_that_cannot_be_reached_is_reported_and_nothing_of_it_counts()
    {
        var fake = new FakeDirectoryLister().Missing(@"\\nas\in", SkipReason.NetworkUnavailable);

        var result = Read(fake, @"\\nas\in");

        Assert.False(result.Reachable);
        Assert.Contains("network", result.Problem, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(result.Files);
        Assert.True(result.KeepMissing(@"\\nas\in\a.mov"));
    }

    [Fact]
    public void Files_of_a_subfolder_that_failed_this_time_are_kept()
    {
        var fake = new FakeDirectoryLister()
            .File(@"D:\In\a.mov")
            .File(@"D:\In\Sub\b.mov")
            .Fail(@"D:\In\Sub", SkipReason.AccessDenied);

        var result = Read(fake, @"D:\In");

        Assert.True(result.Reachable);
        Assert.Equal([@"D:\In\a.mov"], result.Files.Select(f => f.Path));
        Assert.True(result.KeepMissing(@"D:\In\Sub\b.mov"));
        Assert.False(result.KeepMissing(@"D:\In\c.mov"));
    }

    [Fact]
    public void Real_files_get_their_dates_and_a_file_open_for_writing_does_not_open_for_reading()
    {
        using var temp = new TempFolder();
        var path = temp.Combine("clip.mov");
        File.WriteAllBytes(path, new byte[10]);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        File.SetCreationTimeUtc(path, new DateTime(2025, 6, 7, 8, 9, 10, DateTimeKind.Utc));

        var listed = new PhysicalDirectoryLister().List(temp.Path, CancellationToken.None).Entries.Single();
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), listed.LastWriteUtc);
        Assert.Equal(new DateTime(2025, 6, 7, 8, 9, 10, DateTimeKind.Utc), listed.CreatedUtc);
        Assert.Equal(listed.CreatedUtc, new PhysicalDirectoryLister().GetEntry(path).Entry!.CreatedUtc);

        var reader = new PhysicalFileStateReader();
        var (stamp, opens) = reader.Read(path);
        Assert.Equal(new FileStamp(10, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)), stamp);
        Assert.True(opens);

        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            Assert.False(reader.Read(path).OpensForReading);
        }

        Assert.Null(reader.Read(temp.Combine("missing.mov")).Stamp);
    }

    [Fact]
    public void The_history_of_the_watched_folders_is_saved_and_read_back_and_a_damaged_file_gives_none()
    {
        using var temp = new TempFolder();
        var log = new MemoryLog();
        var path = temp.Combine("data", "watch-log.json");
        var store = new WatchLogStore(path, log);
        Assert.Empty(store.Load());

        var history = new WatchLog();
        var time = new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Local);
        history.Record(3, @"\\nas\in", [@"\\nas\in\a.mov"], [@"\\nas\in\b.mov"], [], time);
        store.Save(history.Snapshot());
        store.Save(history.Snapshot());

        var back = new WatchLog();
        back.Load(store.Load(), [(3, @"\\nas\in")]);
        Assert.Equal([WatchLogKind.Added, WatchLogKind.Gone], back.Entries(3).Select(e => e.Kind));
        Assert.False(File.Exists(path + ".tmp"));

        File.WriteAllText(path, "{ damaged");
        Assert.Empty(store.Load());

        // A file that cannot be written: logged, never thrown
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Save(history.Snapshot());
        }

        Assert.True(log.Contains(SeekAndDecode.Infrastructure.Logging.LogLevel.Warning, "could not be saved"));
    }

    [Fact]
    public void Windows_reports_a_new_file_and_a_missing_folder_cannot_be_watched()
    {
        using var temp = new TempFolder();
        using var changed = new ManualResetEventSlim();
        var watcher = new FileSystemFolderWatcher();

        using var handle = watcher.Watch(temp.Path, subfolders: true, changed.Set, () => { }, out var problem);
        Assert.NotNull(handle);
        Assert.Null(problem);
        Directory.CreateDirectory(temp.Combine("Sub"));
        changed.Reset();
        File.WriteAllBytes(temp.Combine("Sub", "new.mov"), [1, 2, 3]);
        Assert.True(changed.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Null(watcher.Watch(temp.Combine("not-there"), subfolders: false, () => { }, () => { }, out var missing));
        Assert.False(string.IsNullOrEmpty(missing));
    }

    [Theory]
    [InlineData(@"C:\Users\x\Documents", true)]
    [InlineData(@"C:\Users\x\Documents\Out\a.png", true)]
    [InlineData(@"c:\users\x\pictures\", true)]
    [InlineData(@"C:\Users\x\Documents2\a.png", false)]
    [InlineData(@"C:\Dropbox\a.png", false)]
    [InlineData("", false)]
    public void Writes_under_the_protected_folders_get_the_Controlled_folder_access_message(string path, bool isProtected)
    {
        Assert.Equal(isProtected, ProtectedFolders.IsUnder(path, [@"C:\Users\x\Documents", @"C:\Users\x\Pictures\"]));
    }

    [Fact]
    public void The_real_Documents_folder_is_protected_and_the_message_says_how_to_allow_the_app()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Assert.Equal(ProtectedFolders.Hint, ProtectedFolders.DeniedMessage(Path.Combine(documents, "x.png"), "Access denied."));
        Assert.Equal("Access denied.", ProtectedFolders.DeniedMessage(@"Z:\nowhere\x.png", "Access denied."));
        Assert.Contains("Controlled folder access", ProtectedFolders.Hint, StringComparison.Ordinal);
    }
}
