using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

public sealed class ToolProvisionerTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly AppDataLocation _location;
    private readonly MemoryLog _log = new();

    public ToolProvisionerTests() => _location = new AppDataLocation(_temp.Combine("data"));

    private readonly List<ToolProvisioner> _created = [];

    public void Dispose()
    {
        _created.ForEach(p => p.Dispose());
        _temp.Dispose();
    }

    private static readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal)
    {
        ["ffmpeg.exe"] = Encoding.UTF8.GetBytes("fake ffmpeg"),
        ["ffprobe.exe"] = Encoding.UTF8.GetBytes("fake ffprobe"),
        ["avcodec-63.dll"] = Encoding.UTF8.GetBytes(new string('c', 300_000)),
    };

    private ToolProvisioner NewProvisioner(IToolPayloadSource? payload, string? devFolder = null, IFileSystem? fileSystem = null)
    {
        var provisioner = new ToolProvisioner(_location, fileSystem ?? new PhysicalFileSystem(), _log, payload, devFolder);
        _created.Add(provisioner);
        return provisioner;
    }

    [Fact]
    public void Extracts_verified_files_to_a_versioned_folder()
    {
        var payload = FakePayload.Create(_files);

        var result = NewProvisioner(payload).Prepare(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(ToolOrigin.ExtractedNow, result.Origin);
        Assert.Equal(Path.Combine(_location.BinFolder, payload.Manifest!.FolderName), result.Paths!.Folder);
        foreach (var (name, bytes) in _files)
        {
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(result.Paths.Folder, name)));
        }

        Assert.Single(Directory.GetDirectories(_location.BinFolder));
    }

    [Fact]
    public void Files_in_a_folder_of_the_package_go_in_that_folder()
    {
        var files = new Dictionary<string, byte[]>(_files) { ["mediainfo/Plugin/Language/en.csv"] = [1, 2, 3] };

        var first = NewProvisioner(FakePayload.Create(files)).Prepare(TestContext.Current.CancellationToken);
        var second = NewProvisioner(FakePayload.Create(files)).Prepare(TestContext.Current.CancellationToken);

        Assert.True(first.Succeeded, first.Error);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(first.Paths!.Folder, "mediainfo", "Plugin", "Language", "en.csv")));
        Assert.Equal(ToolOrigin.AlreadyExtracted, second.Origin);
    }

    [Fact]
    public void Second_start_reuses_the_folder()
    {
        var payload = FakePayload.Create(_files);
        NewProvisioner(payload).Prepare(TestContext.Current.CancellationToken);

        var result = NewProvisioner(payload).Prepare(TestContext.Current.CancellationToken);

        Assert.Equal(ToolOrigin.AlreadyExtracted, result.Origin);
        Assert.Equal(1, payload.OpenCount);
    }

    [Fact]
    public void Missing_or_changed_file_triggers_re_extraction()
    {
        var payload = FakePayload.Create(_files);
        using var provisioner = NewProvisioner(payload);
        var first = provisioner.Prepare(TestContext.Current.CancellationToken);
        File.Delete(first.Paths!.Ffprobe);

        // Same instance refreshing (Diagnostics > Run self-check again): its own folder lock must not block the repair.
        var second = provisioner.Prepare(TestContext.Current.CancellationToken);

        Assert.Equal(ToolOrigin.ExtractedNow, second.Origin);
        Assert.True(File.Exists(second.Paths!.Ffprobe));
    }

    [Fact]
    public void New_package_version_goes_to_a_new_folder_and_old_one_is_removed()
    {
        ToolPreparation oldResult;
        using (var oldInstance = NewProvisioner(FakePayload.Create(_files)))
        {
            oldResult = oldInstance.Prepare(TestContext.Current.CancellationToken);
        }

        var changed = new Dictionary<string, byte[]>(_files, StringComparer.Ordinal) { ["ffmpeg.exe"] = Encoding.UTF8.GetBytes("newer ffmpeg") };

        var newResult = NewProvisioner(FakePayload.Create(changed)).Prepare(TestContext.Current.CancellationToken);

        Assert.NotEqual(oldResult.Paths!.Folder, newResult.Paths!.Folder);
        Assert.False(Directory.Exists(oldResult.Paths.Folder));
        Assert.Single(Directory.GetDirectories(_location.BinFolder));
    }

    [Fact]
    public void Old_folder_used_by_a_running_instance_is_left_alone()
    {
        // An older app version is still running (idle): its provisioner keeps the folder locked.
        using var oldInstance = NewProvisioner(FakePayload.Create(_files));
        var oldResult = oldInstance.Prepare(TestContext.Current.CancellationToken);
        var changed = new Dictionary<string, byte[]>(_files, StringComparer.Ordinal) { ["ffmpeg.exe"] = Encoding.UTF8.GetBytes("newer ffmpeg") };

        using var newInstance = NewProvisioner(FakePayload.Create(changed));
        var newResult = newInstance.Prepare(TestContext.Current.CancellationToken);

        Assert.True(newResult.Succeeded, newResult.Error);
        Assert.Equal(_files.Count + 1, Directory.GetFiles(oldResult.Paths!.Folder).Length);
    }

    [Fact]
    public void Damaged_folder_in_use_by_another_instance_is_never_half_deleted()
    {
        var payload = FakePayload.Create(_files);
        using var running = NewProvisioner(payload);
        var first = running.Prepare(TestContext.Current.CancellationToken);
        File.Delete(first.Paths!.Ffprobe); // e.g. quarantined by antivirus

        using var starting = NewProvisioner(payload);
        var result = starting.Prepare(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("still in use", result.Error, StringComparison.Ordinal);
        Assert.True(File.Exists(first.Paths.Ffmpeg));
        Assert.True(File.Exists(Path.Combine(first.Paths.Folder, "avcodec-63.dll")));
    }

    [Fact]
    public void Cancellation_while_waiting_for_the_lock_returns_promptly()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = NewProvisioner(FakePayload.Create(_files)).Prepare(cts.Token);

        Assert.False(result.Succeeded);
        Assert.Contains("cancelled", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Leftover_temp_folders_are_cleaned_up()
    {
        var leftover = Path.Combine(_location.BinFolder, "9.0.2-x-deadbeef.tmp-123");
        Directory.CreateDirectory(leftover);
        File.WriteAllText(Path.Combine(leftover, "half.dll"), "x");

        NewProvisioner(FakePayload.Create(_files)).Prepare(TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(leftover));
    }

    [Fact]
    public void Damaged_file_fails_with_a_clear_message_and_leaves_nothing()
    {
        var payload = FakePayload.Create(_files, corrupt: "ffprobe.exe");

        var result = NewProvisioner(payload).Prepare(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("ffprobe.exe", result.Error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_location.BinFolder));
    }

    [Fact]
    public void Unexpected_entry_is_rejected()
    {
        var payload = FakePayload.Create(_files, extraEntry: "evil.exe");

        var result = NewProvisioner(payload).Prepare(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("evil.exe", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Blocked_write_reports_the_folder_and_antivirus_hint()
    {
        var fileSystem = new FailingFileSystem { OnCreate = _ => new UnauthorizedAccessException("Access is denied.") };

        var result = NewProvisioner(FakePayload.Create(_files), fileSystem: fileSystem).Prepare(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains(_location.BinFolder, result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Windows Security or another antivirus may be blocking it", result.Error, StringComparison.Ordinal);
        Assert.Contains("Protection history", result.Error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_location.BinFolder));
    }

    [Fact]
    public async Task Two_instances_starting_together_extract_once_and_both_succeed()
    {
        var payload = FakePayload.Create(_files);
        var a = NewProvisioner(payload);
        var b = NewProvisioner(payload);

        var results = await Task.WhenAll(
            Task.Run(() => a.Prepare(CancellationToken.None), TestContext.Current.CancellationToken),
            Task.Run(() => b.Prepare(CancellationToken.None), TestContext.Current.CancellationToken));

        Assert.All(results, r => Assert.True(r.Succeeded, r.Error));
        Assert.Single(results, r => r.Origin == ToolOrigin.ExtractedNow);
        Assert.Single(Directory.GetDirectories(_location.BinFolder));
    }

    [Fact]
    public void Without_payload_the_development_folder_is_used()
    {
        var result = NewProvisioner(null, TestEnvironment.FfmpegDir).Prepare(TestContext.Current.CancellationToken);

        Assert.Equal(ToolOrigin.DevelopmentFolder, result.Origin);
    }

    [Fact]
    public void Without_payload_or_development_folder_it_fails_cleanly()
    {
        var result = NewProvisioner(null, _temp.Combine("nothing-here")).Prepare(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("not embedded", result.Error, StringComparison.Ordinal);
    }

    private sealed class FakePayload : IToolPayloadSource
    {
        private byte[] _zip = [];

        public ToolPayloadManifest? Manifest { get; private set; }

        public string? ManifestError => null;

        public int OpenCount { get; private set; }

        public Stream OpenArchive()
        {
            OpenCount++;
            return new MemoryStream(_zip, writable: false);
        }

        public static FakePayload Create(IReadOnlyDictionary<string, byte[]> files, string? corrupt = null, string? extraEntry = null)
        {
            var payload = new FakePayload
            {
                Manifest = new ToolPayloadManifest
                {
                    Version = "9.0.2",
                    Build = "test",
                    Files = files.Select(f => new ToolPayloadFile(f.Key, f.Value.Length, Convert.ToHexString(SHA256.HashData(f.Value)))).ToList(),
                },
            };
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, bytes) in files)
                {
                    using var entry = zip.CreateEntry(name).Open();
                    var content = name == corrupt ? bytes.Reverse().ToArray() : bytes;
                    entry.Write(content);
                }

                if (extraEntry is not null)
                {
                    using var entry = zip.CreateEntry(extraEntry).Open();
                    entry.Write("x"u8);
                }
            }

            payload._zip = buffer.ToArray();
            return payload;
        }
    }
}
