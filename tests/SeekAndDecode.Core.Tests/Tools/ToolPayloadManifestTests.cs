using SeekAndDecode.Core.Tools;

namespace SeekAndDecode.Core.Tests.Tools;

public class ToolPayloadManifestTests
{
    private static readonly string _hashA = new('a', 64);
    private static readonly string _hashB = new('B', 64);

    private static string Json(string files) =>
        $$"""{ "version": "9.0.2", "build": "full-shared", "files": [ {{files}} ] }""";

    private static string File(string path, string hash, long size = 10) =>
        $$"""{ "path": "{{path.Replace("\\", "\\\\", StringComparison.Ordinal)}}", "size": {{size}}, "sha256": "{{hash}}" }""";

    private static string ValidFiles => $"{File("ffmpeg.exe", _hashA)}, {File("ffprobe.exe", _hashB)}";

    [Fact]
    public void Valid_manifest_parses()
    {
        var manifest = ToolPayloadManifest.TryParse(Json(ValidFiles), out var error);

        Assert.Null(error);
        Assert.NotNull(manifest);
        Assert.Equal(2, manifest.Files.Count);
        Assert.StartsWith("9.0.2-full-shared-", manifest.FolderName, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_name_changes_when_a_file_changes()
    {
        var one = ToolPayloadManifest.TryParse(Json(ValidFiles), out _)!;
        var two = ToolPayloadManifest.TryParse(Json($"{File("ffmpeg.exe", _hashB)}, {File("ffprobe.exe", _hashB)}"), out _)!;

        Assert.NotEqual(one.FolderName, two.FolderName);
    }

    [Fact]
    public void Folder_name_ignores_file_order_and_hash_case()
    {
        var one = ToolPayloadManifest.TryParse(Json(ValidFiles), out _)!;
        var two = ToolPayloadManifest.TryParse(Json($"{File("ffprobe.exe", _hashB.ToLowerInvariant())}, {File("ffmpeg.exe", _hashA)}"), out _)!;

        Assert.Equal(one.FolderName, two.FolderName);
    }

    [Fact]
    public void A_file_in_a_folder_of_the_package_is_accepted()
    {
        Assert.True(ToolPayloadManifest.IsSafeRelativePath("mediainfo/Plugin/Custom/Table by fields, short (HTML).csv"));
    }

    [Theory]
    [InlineData("..\\evil.exe")]
    [InlineData("../evil.exe")]
    [InlineData("sub/../evil.exe")]
    [InlineData("sub\\mpv.exe")]
    [InlineData("/evil.exe")]
    [InlineData("sub//mpv.exe")]
    [InlineData("sub/")]
    [InlineData("C:/evil.dll")]
    [InlineData("C:evil.dll")]
    [InlineData("..")]
    [InlineData(" spaced.dll")]
    [InlineData("dot.")]
    public void Unsafe_file_names_are_rejected(string path)
    {
        var manifest = ToolPayloadManifest.TryParse(Json($"{ValidFiles}, {File(path, _hashA)}"), out var error);

        Assert.Null(manifest);
        Assert.Contains("Unsafe", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{ "version": "9", "build": "x", "files": [] }""")]
    [InlineData("""{ "version": "", "build": "x", "files": [ { "path": "ffmpeg.exe", "size": 1, "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" } ] }""")]
    public void Broken_manifests_are_rejected(string json)
    {
        Assert.Null(ToolPayloadManifest.TryParse(json, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Missing_ffprobe_is_rejected()
    {
        Assert.Null(ToolPayloadManifest.TryParse(Json(File("ffmpeg.exe", _hashA)), out var error));
        Assert.Contains("ffprobe.exe", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Bad_hash_is_rejected()
    {
        Assert.Null(ToolPayloadManifest.TryParse(Json($"{ValidFiles}, {File("x.dll", "zz")}"), out var error));
        Assert.Contains("x.dll", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_files_are_rejected()
    {
        Assert.Null(ToolPayloadManifest.TryParse(Json($"{ValidFiles}, {File("FFMPEG.exe", _hashA)}"), out var error));
        Assert.Contains("twice", error, StringComparison.Ordinal);
    }
}
