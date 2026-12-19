using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Tests.Paths;

public class ImportPathParserTests
{
    [Theory]
    [InlineData(@"\\10.0.10.100\share", @"\\10.0.10.100\share")]
    [InlineData(@"10.0.10.100\share", @"\\10.0.10.100\share")]
    [InlineData(@"\10.0.10.100\share", @"\\10.0.10.100\share")]
    [InlineData(@"//10.0.10.100/share/Video 2024/", @"\\10.0.10.100\share\Video 2024")]
    [InlineData(@"10.0.10.100/share", @"\\10.0.10.100\share")]
    [InlineData(@"smb://10.0.10.100/share/My%20Clips", @"\\10.0.10.100\share\My Clips")]
    [InlineData(@"file://10.0.10.100/share/a", @"\\10.0.10.100\share\a")]
    [InlineData(@"\\nas-01\Media\Clips", @"\\nas-01\Media\Clips")]
    [InlineData(@"nas.local\Media", @"\\nas.local\Media")]
    [InlineData(@"\\server\c$\Temp", @"\\server\c$\Temp")]
    [InlineData(@"\\?\UNC\10.0.10.100\share\x", @"\\10.0.10.100\share\x")]
    [InlineData(@"  ""\\10.0.10.100\share\a b""  ", @"\\10.0.10.100\share\a b")]
    [InlineData(@"\\10.0.10.100\\share\\\a\.\b\..\c", @"\\10.0.10.100\share\a\c")]
    public void Network_paths_are_normalised(string input, string expected)
    {
        var parsed = ImportPathParser.Parse(input);

        Assert.True(parsed.IsValid, parsed.Error);
        Assert.Equal(expected, parsed.Path);
        Assert.True(parsed.IsUnc);
    }

    [Fact]
    public void Server_of_an_ip_path_is_the_ip()
    {
        Assert.Equal("10.0.10.100", ImportPathParser.Parse(@"10.0.10.100\share\x").Server);
        Assert.Null(ImportPathParser.Parse(@"D:\x").Server);
    }

    [Theory]
    [InlineData(@"D:\Media\Clips", @"D:\Media\Clips")]
    [InlineData(@"d:\Media\Clips\", @"D:\Media\Clips")]
    [InlineData(@"D:", @"D:\")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"D:/Media//Clips", @"D:\Media\Clips")]
    [InlineData(@"'C:\Users\Me\Video caf" + "\u00E9" + "'", @"C:\Users\Me\Video caf" + "\u00E9")]
    [InlineData(@"\\?\C:\very\long", @"C:\very\long")]
    [InlineData(@"file:///C:/Media/a%20b", @"C:\Media\a b")]
    [InlineData(@"C:\a\..\..\b", @"C:\b")]
    public void Drive_paths_are_normalised(string input, string expected)
    {
        var parsed = ImportPathParser.Parse(input);

        Assert.True(parsed.IsValid, parsed.Error);
        Assert.Equal(expected, parsed.Path);
        Assert.False(parsed.IsUnc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    [InlineData(@"10.0.10.100")]
    [InlineData(@"\\10.0.10.100")]
    [InlineData(@"\\10.0.10.100\")]
    [InlineData(@"10.0.10\share")]
    [InlineData(@"\\bad server\share")]
    [InlineData(@"D:Media")]
    [InlineData(@"D:\Me<dia")]
    [InlineData(@"\\server\share\a|b")]
    [InlineData(@"\\server\share\a:b")]
    [InlineData("https://example.com/video.mp4")]
    [InlineData(@"\\server\share\..")]
    public void Invalid_input_gives_a_message_never_an_exception(string? input)
    {
        var parsed = ImportPathParser.Parse(input);

        Assert.False(parsed.IsValid);
        Assert.Null(parsed.Path);
        Assert.False(string.IsNullOrWhiteSpace(parsed.Error));
    }

    [Fact]
    public void Missing_share_name_suggests_the_form_to_type()
    {
        Assert.Equal(@"Add the shared folder name, e.g. \\10.0.10.100\share.", ImportPathParser.Parse("10.0.10.100").Error);
    }
}

public class ParseServerTests
{
    [Theory]
    [InlineData("10.0.10.100", "10.0.10.100")]
    [InlineData(@"\\10.0.10.100", "10.0.10.100")]
    [InlineData(@"\\10.0.10.100\share\folder", "10.0.10.100")]
    [InlineData(@"10.0.10.100\share", "10.0.10.100")]
    [InlineData("//nas.local/media", "nas.local")]
    [InlineData("smb://nas/media", "nas")]
    [InlineData("  NAS-01  ", "NAS-01")]
    public void Extracts_the_server(string input, string expected)
    {
        Assert.Equal(expected, ImportPathParser.ParseServer(input, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"\\")]
    [InlineData("10.0.10")]
    [InlineData("bad server")]
    public void Rejects_invalid_servers(string? input)
    {
        Assert.Null(ImportPathParser.ParseServer(input, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
