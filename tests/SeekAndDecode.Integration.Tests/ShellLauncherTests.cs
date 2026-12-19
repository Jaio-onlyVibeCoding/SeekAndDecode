using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.Integration.Tests;

/// <summary>The ping host goes on a cmd.exe command line: only plain names and IPv4 addresses are let through (spec/30).</summary>
public class ShellLauncherTests
{
    [Theory]
    [InlineData(@"C:\Browser\chrome.exe", true)]
    [InlineData(@"C:\Browser\CHROME.EXE", true)]
    [InlineData(@"C:\Windows\System32\OpenWith.exe", false)] // Windows' answer when no browser is set
    [InlineData(@"C:\Browser\launcher.cmd", false)]
    [InlineData(@"chrome.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_full_path_to_a_real_program_counts_as_the_browser(string? path, bool expected) =>
        Assert.Equal(expected, DefaultBrowser.IsUsable(path, _ => true));

    [Fact]
    public void A_browser_path_that_no_longer_exists_is_not_used() =>
        Assert.False(DefaultBrowser.IsUsable(@"C:\Browser\chrome.exe", _ => false));

    [Fact]
    public void The_real_lookup_answers_an_existing_program_or_nothing()
    {
        var browser = DefaultBrowser.FindExecutable();

        Assert.True(browser is null || File.Exists(browser));
    }

    [Theory]
    [InlineData("10.0.10.100")]
    [InlineData("OFFICE-PC")]
    [InlineData("nas.local")]
    [InlineData("my_nas")]
    public void Plain_host_names_and_addresses_can_be_pinged(string host) => Assert.True(ShellLauncher.IsSafePingHost(host));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nas & calc")]
    [InlineData("nas&calc")]
    [InlineData("nas|calc")]
    [InlineData("%PATH%")]
    [InlineData("nas^")]
    [InlineData("nas$")]
    [InlineData("user@nas")]
    [InlineData("-n")]
    [InlineData("\"nas\"")]
    public void Anything_cmd_could_interpret_is_refused(string? host) => Assert.False(ShellLauncher.IsSafePingHost(host));

    [Fact]
    public void An_unsafe_host_never_starts_a_process()
    {
        var log = new ListLog();
        Assert.False(new ShellLauncher(log).OpenPingWindow("nas & calc"));
        Assert.Contains(log.Messages, m => m.Contains("Ping not started", StringComparison.Ordinal));
    }

    [Fact]
    public void The_linkedin_profile_can_be_opened() => Assert.True(ShellLauncher.IsSafeLink(SeekAndDecode.Core.Help.AppCredits.LinkedInUrl));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://example.com")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData("calc")]
    [InlineData("https://example.com/a b")]
    [InlineData("https://example.com/\"&calc")]
    [InlineData("mailto:a@b.c?subject=x\ny")]
    [InlineData("ms-settings:")]
    [InlineData("mailto:jacopotavianucci@gmail.com")]
    public void Only_https_links_reach_the_shell(string? link) => Assert.False(ShellLauncher.IsSafeLink(link));

    [Fact]
    public void An_unsafe_link_never_starts_a_process()
    {
        var log = new ListLog();
        Assert.False(new ShellLauncher(log).OpenLink("file:///C:/Windows/System32/calc.exe"));
        Assert.Contains(log.Messages, m => m.Contains("Link not opened", StringComparison.Ordinal));
    }

    private sealed class ListLog : SeekAndDecode.Infrastructure.Logging.IAppLog
    {
        public List<string> Messages { get; } = [];

        public void Write(SeekAndDecode.Infrastructure.Logging.LogLevel level, string message, Exception? exception = null) => Messages.Add(message);
    }
}
