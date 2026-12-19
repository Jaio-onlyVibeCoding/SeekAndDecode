using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Tests.Paths;

public class PathKeyTests
{
    [Theory]
    [InlineData(@"C:\Media\clip.mp4", @"c:\media\CLIP.MP4")]
    [InlineData(@"C:\Media\clip.mp4", @"C:/Media//clip.mp4")]
    [InlineData(@"C:\Media", @"C:\Media\")]
    [InlineData(@"C:\Media\clip.mp4", @"\\?\C:\Media\clip.mp4")]
    [InlineData(@"\\10.0.10.100\share\a.mov", @"\\?\UNC\10.0.10.100\SHARE\a.mov")]
    [InlineData(@"\\Server\Share\a", @"\\server\share\a\")]
    [InlineData(@"D:\", @"d:")]
    public void Same_path_in_different_forms_is_equal(string a, string b)
    {
        Assert.True(PathKey.AreEqual(a, b));
    }

    [Theory]
    [InlineData(@"C:\Media\clip.mp4", @"C:\Media\clip.mp4.part")]
    [InlineData(@"Z:\clip.mp4", @"\\server\share\clip.mp4")]
    [InlineData(@"C:\cafe" + "\u0301", @"C:\caf" + "\u00E9")]
    public void Different_paths_are_not_equal(string a, string b)
    {
        Assert.False(PathKey.AreEqual(a, b));
    }

    [Fact]
    public void Drive_root_keeps_its_separator()
    {
        Assert.Equal(@"D:\", PathKey.Normalize(@"D:"));
        Assert.Equal(@"\\s\x", PathKey.Normalize(@"\\s\x\\"));
    }

    [Theory]
    [InlineData(@"\\nas\private\Delivery\Day 1", @"\\nas\private")]
    [InlineData(@"\\nas\private", @"\\nas\private")]
    [InlineData(@"\\10.0.10.100\Projects\", @"\\10.0.10.100\Projects")]
    [InlineData(@"\\nas", null)]
    [InlineData(@"D:\Delivery", null)]
    public void Share_root_of_a_path(string path, string? expected) => Assert.Equal(expected, PathKey.ShareRoot(path));
}
